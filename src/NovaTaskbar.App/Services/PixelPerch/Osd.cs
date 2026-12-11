using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using NovaTaskbar.App.Widgets;
using NovaTaskbar.Core.Localization;
using NovaTaskbar.Core.Tools;
using NovaTaskbar.Windows.SystemInfo;

namespace NovaTaskbar.App.Services.PixelPerch;

/// <summary>
/// Avisos rápidos (volume, brilho, microfone, Caps Lock, Bluetooth, lembretes). Ideia dos "popups" do PixelPerch
/// (github.com/Rover1218/PixelPerch, MIT); código próprio. Se a Ilha dinâmica está no Dock (ou no topo), o aviso aparece
/// nela; senão, um vidro pequeno igual aos painéis do Dock surge acima dele e some sozinho. Nunca rouba o foco.
/// </summary>
internal static class OsdPopup
{
    /// <summary>Elemento do Dock onde o aviso se ancora (definido pelo DockWindow).</summary>
    public static FrameworkElement? Anchor { get; set; }

    /// <summary>Ilhas abertas (no Dock e/ou no topo): cada uma diz se mostrou o aviso.</summary>
    public static readonly List<Func<OsdEvent, bool>> Islands = new();

    private static Flyout? s_flyout;
    private static DispatcherQueueTimer? s_timer;
    private static FontIcon? s_icon;
    private static TextBlock? s_text;
    private static Border? s_fill;
    private static Grid? s_track;
    private const double BarWidth = 150;

    public static string GlyphOf(OsdKind k, double? level) => k switch
    {
        OsdKind.Volume => level is null or <= 0 ? Glyphs.VolumeMute : level < 0.34 ? Glyphs.Volume1 : level < 0.67 ? Glyphs.Volume2 : Glyphs.Volume3,
        OsdKind.Mute => Glyphs.VolumeMute,
        OsdKind.Brightness => "",
        OsdKind.Mic => Glyphs.Mic,
        OsdKind.CapsLock => Glyphs.Keyboard,
        OsdKind.Bluetooth => Glyphs.Bluetooth,
        OsdKind.Reminder => Glyphs.Calendar,
        _ => "",
    };

    public static void Show(OsdEvent e)
    {
        bool shown = false;
        foreach (var island in Islands.ToList())
            try { shown |= island(e); } catch (Exception) { }
        if (shown || Anchor?.XamlRoot is null) return;

        if (s_flyout is null)
        {
            s_icon = Glyphs.Create(GlyphOf(e.Kind, e.Level), 18);
            s_text = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis };
            s_fill = new Border { Height = 4, Width = 0, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Background = Palette.Brush(Palette.Ink) };
            s_track = new Grid { Width = BarWidth, Height = 4, VerticalAlignment = VerticalAlignment.Center };
            s_track.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Palette.Brush(Palette.Track(Palette.Ink)) });
            s_track.Children.Add(s_fill);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Padding = new Thickness(6, 2, 6, 2) };
            row.Children.Add(s_icon);
            row.Children.Add(s_text);
            row.Children.Add(s_track);
            s_flyout = new Flyout
            {
                Content = row, ShouldConstrainToRootBounds = false, Placement = WidgetActions.PanelPlacement,
                ShowMode = FlyoutShowMode.Transient, AllowFocusOnInteraction = false, LightDismissOverlayMode = LightDismissOverlayMode.Off,
            };
            PanelStyle.Apply(s_flyout);
            s_timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            s_timer.IsRepeating = false;
            s_timer.Tick += (_, _) => s_flyout?.Hide();
        }
        Glyphs.Set(s_icon!, GlyphOf(e.Kind, e.Level));
        s_text!.Text = e.Text;
        s_track!.Visibility = e.Level is null ? Visibility.Collapsed : Visibility.Visible;
        s_fill!.Width = Math.Clamp(e.Level ?? 0, 0, 1) * BarWidth;
        if (!s_flyout.IsOpen)
        {
            PanelStyle.Apply(s_flyout); // segue o tema/material atual
            try { s_flyout.ShowAt(Anchor, new FlyoutShowOptions { Placement = WidgetActions.PanelPlacement, ShowMode = FlyoutShowMode.Transient }); }
            catch (Exception) { return; }
        }
        s_timer!.Interval = OsdRules.HoldFor(e.Kind);
        s_timer.Stop();
        s_timer.Start();
    }
}

/// <summary>Liga as fontes dos avisos e as manda para <see cref="OsdPopup"/> no UI thread.</summary>
internal sealed class OsdCenter : IDisposable
{
    private readonly SettingsService _settings;
    private readonly ILogger _log;
    private readonly DispatcherQueue _ui;
    private readonly VolumeWatcher _volume;
    private readonly BluetoothWatcher _bluetooth;
    private double? _lastVolume, _lastMic;
    private bool? _lastMuted, _lastMicMuted;
    private DateTime _quietUntil = DateTime.UtcNow.AddSeconds(4); // nada de avisos enquanto o app abre

    public OsdCenter(SettingsService settings, ILogger log)
    {
        _settings = settings;
        _log = log;
        _ui = DispatcherQueue.GetForCurrentThread();
        _volume = new VolumeWatcher(log);
        _bluetooth = new BluetoothWatcher(log);
        _volume.Changed += (_, c) => _ui.TryEnqueue(() => OnVolume(c));
        _bluetooth.Connected += (_, name) => _ui.TryEnqueue(() => Show(new OsdEvent(OsdKind.Bluetooth, L.F("{0} connected", name), null, DateTime.Now)));
    }

    private bool On => _settings.Current.Widgets.Popups;

    public void Start()
    {
        _volume.Rebind();
        _bluetooth.Start();
    }

    /// <summary>Chamado a cada poucos segundos: segue a troca de fone/caixa (dispositivo padrão).</summary>
    public void Poll() => _volume.Rebind();

    public void Show(OsdEvent e)
    {
        if (!On || DateTime.UtcNow < _quietUntil) return;
        OsdPopup.Show(e);
        if (_settings.Current.Widgets.HideWindowsOsd && e.Kind is OsdKind.Volume or OsdKind.Mute or OsdKind.Brightness)
        {
            // O aviso do Windows aparece um instante depois da tecla: tenta de novo por meio segundo.
            for (int i = 1; i <= 5; i++)
            {
                var t = _ui.CreateTimer();
                t.Interval = TimeSpan.FromMilliseconds(100 * i);
                t.IsRepeating = false;
                t.Tick += (_, _) => WindowsOsd.HideIfShown();
                t.Start();
            }
        }
    }

    private void OnVolume(VolumeWatcher.Change c)
    {
        if (c.Capture)
        {
            bool changedMute = _lastMicMuted is { } m && m != c.Muted;
            _lastMicMuted = c.Muted;
            _lastMic = c.Level;
            if (changedMute) Show(new OsdEvent(OsdKind.Mic, c.Muted ? L.T("Microphone off") : L.T("Microphone on"), null, DateTime.Now));
            return;
        }
        bool muteChanged = _lastMuted is { } was && was != c.Muted;
        bool levelChanged = OsdRules.IsChange(_lastVolume, c.Level);
        bool first = _lastVolume is null;
        _lastMuted = c.Muted;
        _lastVolume = c.Level;
        if (first && !muteChanged) return;
        if (muteChanged && c.Muted) Show(new OsdEvent(OsdKind.Mute, L.T("Muted"), 0, DateTime.Now));
        else if (muteChanged || levelChanged) Show(new OsdEvent(OsdKind.Volume, L.F("Volume {0}%", (int)Math.Round(c.Level * 100)), c.Level, DateTime.Now));
    }

    public void OnCapsLock(bool on) => Show(new OsdEvent(OsdKind.CapsLock, on ? L.T("Caps Lock on") : L.T("Caps Lock off"), null, DateTime.Now));

    public void OnBrightness(int percent) =>
        Show(new OsdEvent(OsdKind.Brightness, L.F("Brightness {0}%", percent), percent / 100.0, DateTime.Now));

    public void Dispose()
    {
        _volume.Dispose();
        _bluetooth.Dispose();
    }
}
