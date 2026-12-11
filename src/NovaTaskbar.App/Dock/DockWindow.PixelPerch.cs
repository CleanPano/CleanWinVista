using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NovaTaskbar.App.Services;
using NovaTaskbar.App.Services.PixelPerch;
using NovaTaskbar.App.Widgets;
using NovaTaskbar.Core.Configuration;
using NovaTaskbar.Windows.Interop;
using NovaTaskbar.Windows.SystemInfo;

namespace NovaTaskbar.App.Dock;

/// <summary>
/// Ideias do PixelPerch (github.com/Rover1218/PixelPerch, MIT; implementação própria): avisos rápidos (volume, brilho,
/// Caps Lock, Bluetooth) na Ilha, histórico do clipboard, tempo de tela, prévia com Espaço, papel de parede do dia,
/// atualização assinada, Ilha no topo e a opção de esconder a barra do Windows com vigia que sempre a devolve.
/// </summary>
public sealed partial class DockWindow
{
    private OsdCenter? _osd;
    private ClipboardHistory? _clipboard;
    private ScreenTimeTracker? _screenTime;
    private KeyboardHook? _keys;
    private Updater? _updater;
    private TopIsland? _topIsland;
    private DispatcherQueueTimer? _ppTimer;
    private IntPtr _brightnessNotify;
    private uint _taskbarCreatedMsg;
    private bool _watchdogStarted;
    private DateTime _ppStarted = DateTime.Now, _lastWallpaperTry = DateTime.MinValue;
    private readonly AppPaths _ppPaths = new();

    [DllImport("user32.dll")] private static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, int flags);
    [DllImport("user32.dll")] private static extern bool UnregisterPowerSettingNotification(IntPtr handle);

    /// <summary>GUID_VIDEO_CURRENT_MONITOR_BRIGHTNESS (winnt.h): brilho da tela embutida, em %.</summary>
    private static Guid s_brightnessGuid = new("8ffee2c6-2d01-46be-adb9-398addc5b4ff");
    private const int WM_POWERBROADCAST = 0x0218, PBT_POWERSETTINGCHANGE = 0x8013;

    private void StartPixelPerch()
    {
        // Barra do Windows escondida numa sessão que caiu: devolve já, antes de qualquer outra coisa.
        if (!_settings.Current.Behavior.HideWindowsTaskbar) TaskbarGuard.Restore(_ppPaths.TaskbarMarker);

        OsdPopup.Anchor = Root;
        QuickLook.Init(_log);
        try
        {
            _osd = new OsdCenter(_settings, _log);
            _osd.Start();
        }
        catch (Exception ex) { _log.LogWarning(ex, "Avisos rápidos indisponíveis"); }
        try
        {
            _clipboard = new ClipboardHistory(_ppPaths, _settings, _log);
            _clipboard.Start();
        }
        catch (Exception ex) { _log.LogWarning(ex, "Histórico do clipboard indisponível"); }
        try
        {
            _screenTime = new ScreenTimeTracker(_ppPaths, _settings, _tracker, _log);
            _screenTime.Start();
        }
        catch (Exception ex) { _log.LogWarning(ex, "Tempo de tela indisponível"); }

        _brightnessNotify = RegisterPowerSettingNotification(Hwnd, ref s_brightnessGuid, 0 /* DEVICE_NOTIFY_WINDOW_HANDLE */);
        _taskbarCreatedMsg = NativeMethods.RegisterWindowMessage("TaskbarCreated");
        _updater = new Updater(_widgets.Context.Net, _settings, _log);

        _ppTimer = DispatcherQueue.CreateTimer();
        _ppTimer.Interval = TimeSpan.FromSeconds(5);
        _ppTimer.Tick += (_, _) => PixelPerchTick();
        _ppTimer.Start();

        _settings.Changed += (_, _) => DispatcherQueue.TryEnqueue(ApplyPixelPerch);
        ApplyPixelPerch();
    }

    /// <summary>Liga/desliga as peças conforme as opções (chamado ao abrir e a cada mudança nas Configurações).</summary>
    private void ApplyPixelPerch()
    {
        if (_closing) return;
        var s = _settings.Current;

        // Teclado: Caps Lock (avisos) e Espaço (prévia). Só instala o gancho se algum dos dois estiver ligado.
        bool wantKeys = s.Widgets.Popups || s.Widgets.QuickLook;
        if (wantKeys && _keys is null)
        {
            _keys = new KeyboardHook();
            _keys.Start();
        }
        else if (!wantKeys && _keys is not null) { _keys.Dispose(); _keys = null; }
        if (_keys is not null)
        {
            _keys.CapsLockChanged = s.Widgets.Popups ? on => DispatcherQueue.TryEnqueue(() => _osd?.OnCapsLock(on)) : null;
            _keys.SpacePressed = s.Widgets.QuickLook ? fg => QuickLook.OnSpace(fg, DispatcherQueue) : null;
        }

        // Barra do Windows.
        if (s.Behavior.HideWindowsTaskbar) HideTaskbar();
        else TaskbarGuard.Restore(_ppPaths.TaskbarMarker);

        // Ilha no topo.
        if (s.Widgets.IslandOnTop && _topIsland is null)
        {
            try { _topIsland = new TopIsland(_widgets, s.Layout.IconSize, s.Layout.IconSpacing, _reduceMotion, _dark); }
            catch (Exception ex) { _log.LogWarning(ex, "Ilha no topo indisponível"); }
        }
        else if (!s.Widgets.IslandOnTop && _topIsland is not null) { _topIsland.Dispose(); _topIsland = null; }
        if (_topIsland is not null)
        {
            var c = _glassCfg;
            _topIsland.Glass.Backdrop.Configure(c.Material == GlassMaterial.Tint ? GlassMaterial.Acrylic : c.Material, c.Tint, Math.Max(c.TintOpacity, 0.5), c.Luminosity, _dark);
            _topIsland.Glass.SetBorder(c.Border, _dark);
            _topIsland.SetTheme(_dark);
            _topIsland.Place(_monitorRect, _scale);
        }
    }

    private void HideTaskbar()
    {
        try
        {
            TaskbarGuard.Hide(_ppPaths.TaskbarMarker, Environment.ProcessId);
            if (!_watchdogStarted && Environment.ProcessPath is { } exe)
            {
                _watchdogStarted = true;
                var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
                psi.ArgumentList.Add("--watchdog");
                psi.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Process.Start(psi)?.Dispose();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _log.LogWarning(ex, "Não deu para esconder a barra do Windows");
        }
    }

    private void PixelPerchTick()
    {
        if (_closing) return;
        var s = _settings.Current;
        _osd?.Poll(); // troca de fone/caixa: religa o aviso de volume no aparelho novo
        if (s.Behavior.HideWindowsTaskbar && TaskbarGuard.AnyVisible()) HideTaskbar(); // o Explorer às vezes a mostra de novo

        var now = DateTime.Now;
        if (s.Widgets.DailyWallpaper && now - _lastWallpaperTry > TimeSpan.FromHours(1))
        {
            _lastWallpaperTry = now;
            _ = WallpapersWidget.DailyAsync(_widgets.Context);
        }
        if (_updater is not null && now - _ppStarted > TimeSpan.FromMinutes(2)) _ = _updater.TickAsync(Root);
        _ = UpdateNotifyBadgesAsync();
    }

    private bool _readingNotifications;

    /// <summary>Selos com o número de avisos pendentes de cada app (opção beta). Lê fora do UI thread.</summary>
    private async Task UpdateNotifyBadgesAsync()
    {
        if (_readingNotifications) return;
        Dictionary<string, int> counts = new();
        if (_settings.Current.Widgets.NotificationBadges)
        {
            _readingNotifications = true;
            try { counts = NovaTaskbar.Core.Tools.NotificationBadgeRules.Counts(await Task.Run(() => NotificationDb.Read())); }
            finally { _readingNotifications = false; }
        }
        else if (!_items.Any(v => v.Notify != null)) return;
        if (_closing) return;
        foreach (var v in _items)
        {
            if (v.Entry is not { } e) continue;
            var aumids = e.Windows.Select(w => w.Aumid).ToList();
            if (NovaTaskbar.Core.Apps.AppIdentity.TryGetPackagedAumid(e.LaunchPath, out var pk)) aumids.Add(pk);
            string? exe = e.Windows.Select(w => w.ExePath).FirstOrDefault(x => !string.IsNullOrEmpty(x))
                          ?? (e.LaunchPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? e.LaunchPath : null);
            int n = counts.Where(kv => NovaTaskbar.Core.Tools.NotificationBadgeRules.Matches(kv.Key, aumids, exe)).Sum(kv => kv.Value);
            SetNotifyBadge(v, n);
        }
    }

    private void SetNotifyBadge(ItemView v, int n)
    {
        if (n <= 0) { if (v.Notify != null) v.Notify.Visibility = Visibility.Collapsed; return; }
        if (v.Notify is null)
        {
            double h = Math.Round(Math.Max(14, _p.BaseIconSize * 0.36));
            v.Notify = new Border
            {
                MinWidth = h, Height = h, CornerRadius = new CornerRadius(h / 2), Padding = new Thickness(h * 0.28, 0, h * 0.28, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -h * 0.25, -h * 0.25, 0), IsHitTestVisible = false,
                Background = Palette.Brush(Palette.Ink),
                Child = new TextBlock
                {
                    FontSize = h * 0.62, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Palette.Brush(Palette.Background),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            v.Root.Children.Add(v.Notify);
        }
        ((TextBlock)v.Notify.Child).Text = NovaTaskbar.Core.Tools.NotificationBadgeRules.Label(n);
        v.Notify.Visibility = Visibility.Visible;
    }

    /// <summary>Mensagens da janela usadas por estas ideias. true = tratada.</summary>
    private bool PixelPerchMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_POWERBROADCAST && wParam.ToInt64() == PBT_POWERSETTINGCHANGE && lParam != IntPtr.Zero)
        {
            var guid = Marshal.PtrToStructure<Guid>(lParam);
            int len = Marshal.ReadInt32(lParam, 16);
            if (guid == s_brightnessGuid && len >= 4)
            {
                int percent = Marshal.ReadInt32(lParam, 20);
                DispatcherQueue.TryEnqueue(() => _osd?.OnBrightness(Math.Clamp(percent, 0, 100)));
            }
            return false;
        }
        if (_taskbarCreatedMsg != 0 && msg == _taskbarCreatedMsg)
        {
            // Explorer reiniciou: a barra voltou; esconde de novo se for o caso.
            DispatcherQueue.TryEnqueue(() => { if (_settings.Current.Behavior.HideWindowsTaskbar) HideTaskbar(); });
            return false;
        }
        return false;
    }

    private void StopPixelPerch()
    {
        _ppTimer?.Stop();
        _keys?.Dispose();
        _keys = null;
        if (_brightnessNotify != IntPtr.Zero) UnregisterPowerSettingNotification(_brightnessNotify);
        _brightnessNotify = IntPtr.Zero;
        _osd?.Dispose();
        _screenTime?.Dispose();
        _topIsland?.Dispose();
        _topIsland = null;
        try { TaskbarGuard.Restore(_ppPaths.TaskbarMarker); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        OsdPopup.Anchor = null;
    }
}
