using Microsoft.Extensions.Logging;
using NovaTaskbar.Core.Apps;
using NovaTaskbar.Core.Configuration;
using NovaTaskbar.Core.Layout;
using NovaTaskbar.Windows.Interop;

namespace NovaTaskbar.App.Dock;

/// <summary>
/// Lotes D, E e G (ideias do Dash to Dock; implementação própria): atalhos de teclado, Dock fixo (AppBar),
/// escolha de monitor, isolar janelas por monitor, esconder só quando uma janela encosta, atraso na borda,
/// opacidade dinâmica.
/// </summary>
public sealed partial class DockWindow
{
    private const int HotkeyShowDock = 0xB00;      // Alt+Shift+Espaço
    private const int HotkeyAppBase = 0xB01;       // Alt+Shift+1…0 → 0xB01…0xB0A
    private const uint AppBarCallback = 0x8000 + 0x4D; // WM_APP + 'M'
    private bool _hotkeyShowOn, _hotkeyAppsOn;
    private bool _appBarOn;
    private NativeMethods.RECT _appBarRect;
    private IntPtr _monitor;
    private DateTime _edgeSinceUtc = DateTime.MaxValue;
    private bool _solidBoost;
    private int _isolateTicks;
    private string _isolateSig = "";

    // ------------------------------------------------------------------ atalhos

    private void ApplyHotkeys(DockSettings s)
    {
        if (s.Behavior.ShowHotkey != _hotkeyShowOn)
        {
            if (s.Behavior.ShowHotkey)
            {
                _hotkeyShowOn = NativeMethods.RegisterHotKey(Hwnd, HotkeyShowDock, NativeMethods.MOD_ALT | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT, 0x20);
                if (!_hotkeyShowOn) _log.LogWarning("Atalho Alt+Shift+Espaço já está em uso por outro programa");
            }
            else { NativeMethods.UnregisterHotKey(Hwnd, HotkeyShowDock); _hotkeyShowOn = false; }
        }
        if (s.Behavior.AppHotkeys != _hotkeyAppsOn)
        {
            for (int i = 0; i < 10; i++)
            {
                uint vk = (uint)(i == 9 ? '0' : '1' + i);
                if (s.Behavior.AppHotkeys)
                {
                    if (!NativeMethods.RegisterHotKey(Hwnd, HotkeyAppBase + i, NativeMethods.MOD_ALT | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT, vk))
                        _log.LogWarning("Atalho Alt+Shift+{Key} já está em uso", (char)vk);
                }
                else NativeMethods.UnregisterHotKey(Hwnd, HotkeyAppBase + i);
            }
            _hotkeyAppsOn = s.Behavior.AppHotkeys;
        }
    }

    private void UnregisterHotkeys()
    {
        NativeMethods.UnregisterHotKey(Hwnd, HotkeyShowDock);
        for (int i = 0; i < 10; i++) NativeMethods.UnregisterHotKey(Hwnd, HotkeyAppBase + i);
        _hotkeyShowOn = _hotkeyAppsOn = false;
    }

    private void OnHotkey(int id)
    {
        if (_closing) return;
        if (id == HotkeyShowDock) { RevealFor(TimeSpan.FromSeconds(4)); return; }
        int n = id - HotkeyAppBase;
        if (n is < 0 or > 9) return;
        var apps = _items.Where(v => v.Entry != null && !v.Removing).ToList();
        if (n >= apps.Count) return;
        RevealFor(TimeSpan.FromSeconds(1.5));
        Activate(apps[n], AppClickAction.Smart);
    }

    /// <summary>Mostra o Dock por um tempo, mesmo nos modos que o escondem.</summary>
    private void RevealFor(TimeSpan t)
    {
        var until = DateTime.UtcNow + t;
        if (until > _urgentUntilUtc) _urgentUntilUtc = until;
        SetHidden(false);
        EnsureRendering();
    }

    // ------------------------------------------------------------------ monitores

    private static IntPtr PickMonitor(int index)
    {
        if (index >= 0)
        {
            var all = NativeMethods.MonitorsLeftToRight();
            if (index < all.Count) return all[index];
        }
        return NativeMethods.MonitorFromPoint(new NativeMethods.POINT(), NativeMethods.MONITOR_DEFAULTTOPRIMARY);
    }

    /// <summary>Isolar por monitor: só janelas que estão (na maior parte) no monitor do Dock.</summary>
    private IReadOnlyList<WindowInfo> FilterWindows(IReadOnlyList<WindowInfo> windows)
    {
        if (!_settings.Current.Behavior.IsolateMonitor || _monitor == IntPtr.Zero) return windows;
        return windows.Where(w => NativeMethods.MonitorFromWindow(w.Handle, NativeMethods.MONITOR_DEFAULTTONEAREST) == _monitor).ToList();
    }

    /// <summary>Janelas mudam de monitor sem gerar evento do rastreador: confere a cada ~1 s.</summary>
    private void IsolateTick()
    {
        if (!_settings.Current.Behavior.IsolateMonitor || ++_isolateTicks % 10 != 0) return;
        string sig = string.Join(",", FilterWindows(_tracker.Windows).Select(w => (long)w.Handle));
        if (sig == _isolateSig) return;
        _isolateSig = sig;
        SyncItems(animate: true);
    }

    // ------------------------------------------------------------------ Dock fixo (AppBar)

    /// <summary>
    /// Registra/atualiza a faixa reservada e devolve a área onde o Dock deve ser posicionado.
    /// A faixa é calculada a partir do monitor (QUERYPOS desconta a barra do Windows e outras AppBars, mas não a nossa),
    /// então a mudança de área de trabalho que ela própria causa não cria um ciclo.
    /// </summary>
    private NativeMethods.RECT ApplyAppBar(DockSettings s, NativeMethods.MONITORINFO mi)
    {
        bool want = !IsSecondary && s.Behavior.ReserveSpace && s.Behavior.Visibility == DockVisibility.AlwaysVisible && _geo != null;
        if (!want) { RemoveAppBar(); return mi.rcWork; }

        var data = new NativeMethods.APPBARDATA { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.APPBARDATA>(), hWnd = Hwnd, uCallbackMessage = AppBarCallback };
        if (!_appBarOn)
        {
            if (NativeMethods.SHAppBarMessage(NativeMethods.ABM_NEW, ref data) == UIntPtr.Zero) { _log.LogWarning("Não foi possível reservar espaço (AppBar)"); return mi.rcWork; }
            _appBarOn = true;
        }
        var edge = s.Layout.Edge;
        data.uEdge = edge switch { DockEdge.Top => NativeMethods.ABE_TOP, DockEdge.Left => NativeMethods.ABE_LEFT, DockEdge.Right => NativeMethods.ABE_RIGHT, _ => NativeMethods.ABE_BOTTOM };
        data.rc = mi.rcMonitor;
        NativeMethods.SHAppBarMessage(NativeMethods.ABM_QUERYPOS, ref data); // desconta a barra do Windows
        int thickness = (int)Math.Ceiling((_geo!.PillHeight + s.Layout.ScreenMargin * 2) * _scale);
        var r = data.rc;
        var strip = DockVisibilityRules.ReservedStrip(edge, (r.Left, r.Top, r.Right, r.Bottom), thickness);
        var rect = new NativeMethods.RECT { Left = strip.L, Top = strip.T, Right = strip.R, Bottom = strip.B };
        if (rect.Left != _appBarRect.Left || rect.Top != _appBarRect.Top || rect.Right != _appBarRect.Right || rect.Bottom != _appBarRect.Bottom)
        {
            data.rc = rect;
            NativeMethods.SHAppBarMessage(NativeMethods.ABM_SETPOS, ref data);
            _appBarRect = data.rc;
        }
        // Área para posicionar = área de trabalho estendida até a borda de fora da faixa.
        var work = mi.rcWork;
        switch (edge)
        {
            case DockEdge.Top: work.Top = _appBarRect.Top; break;
            case DockEdge.Left: work.Left = _appBarRect.Left; break;
            case DockEdge.Right: work.Right = _appBarRect.Right; break;
            default: work.Bottom = _appBarRect.Bottom; break;
        }
        return work;
    }

    private void RemoveAppBar()
    {
        if (!_appBarOn) return;
        var data = new NativeMethods.APPBARDATA { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.APPBARDATA>(), hWnd = Hwnd };
        NativeMethods.SHAppBarMessage(NativeMethods.ABM_REMOVE, ref data);
        _appBarOn = false;
        _appBarRect = default;
    }

    // ------------------------------------------------------------------ visibilidade

    /// <summary>Atraso/"pressão" na borda: com o Dock escondido, o cursor precisa ficar na borda por um tempo.</summary>
    private bool RevealGate(bool near)
    {
        var delay = TimeSpan.FromMilliseconds(_settings.Current.Behavior.RevealDelayMs);
        if (!near) { _edgeSinceUtc = DateTime.MaxValue; return false; }
        if (_hide.Target < 0.5 || delay <= TimeSpan.Zero) return true; // já visível: sem atraso
        var now = DateTime.UtcNow;
        if (_edgeSinceUtc == DateTime.MaxValue) _edgeSinceUtc = now;
        return DockVisibilityRules.RevealAllowed(_edgeSinceUtc, now, delay);
    }

    /// <summary>A janela em primeiro plano encosta na área do Dock (posição de repouso, visível)?</summary>
    private bool ForegroundOverlapsDock()
    {
        var h = _foreground.Handle;
        if (h == IntPtr.Zero || !NativeMethods.GetWindowRect(h, out var wr)) return false;
        var pill = _lastPillWindow;
        int l = _window.Left + (int)(pill.X * _scale), t = _window.Top + (int)(pill.Y * _scale);
        int r = _window.Left + (int)(pill.Right * _scale), b = _window.Top + (int)(pill.Bottom * _scale);
        return DockVisibilityRules.Overlaps((wr.Left, wr.Top, wr.Right, wr.Bottom), (l, t, r, b));
    }

    /// <summary>Opacidade dinâmica: vidro mais opaco com janela maximizada ou encostada.</summary>
    private void DynamicOpacityTick(ForegroundApp fg)
    {
        bool want = _settings.Current.Appearance.DynamicOpacity && (fg.IsMaximized || (!fg.IsShell && !fg.IsOwn && ForegroundOverlapsDock()));
        if (want == _solidBoost) return;
        _solidBoost = want;
        ApplyMaterial(_settings.Current);
        ApplyTooltipStyle();
    }
}
