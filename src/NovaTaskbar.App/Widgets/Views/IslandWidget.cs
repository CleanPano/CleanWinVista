using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using NovaTaskbar.Core.Localization;
using NovaTaskbar.Core.Magnification;
using NovaTaskbar.Core.Tools;
using NovaTaskbar.App.Services.PixelPerch;
using NovaTaskbar.Core.Widgets;
using NovaTaskbar.Windows.SystemInfo;

namespace NovaTaskbar.App.Widgets;

/// <summary>
/// Ilha dinâmica: uma pílula que mostra a hora e troca sozinha para o que está acontecendo
/// (timer &gt; foco &gt; música &gt; hora). Ideia inspirada na "pílula" do Oriel (tryoriel.app); desenho e código próprios,
/// no visual monocromático do Dock. Troca de estado: o conteúdo antigo sobe e some, o novo entra de baixo
/// (ease-out ≤ 300 ms) e a ilha dá um leve "respiro" de mola.
/// </summary>
internal sealed class IslandWidget : WidgetView
{
    private readonly WidgetSettings _cfg;
    private readonly FocusTimer _focus;
    private readonly MediaWatcher _media;
    private readonly WidgetContext _ctx;
    private readonly bool _reduceMotion;

    // Camadas (uma por modo; só a do modo atual fica visível).
    private readonly Grid _clockLayer, _mediaLayer, _countLayer, _osdLayer;
    // Avisos rápidos (ideia do PixelPerch): volume, brilho, microfone, Caps Lock, Bluetooth, lembretes.
    private readonly FontIcon _osdGlyph;
    private readonly TextBlock _osdText;
    private readonly Border _osdFill;
    private readonly Grid _osdTrack;
    private readonly double _osdBar;
    private DateTime _osdUntil = DateTime.MinValue;
    private readonly Func<OsdEvent, bool> _osdHandler;
    private readonly RollingText _time;
    private readonly TextBlock _date;
    private readonly Border _art;
    private readonly Image _artImage;
    private readonly TextBlock _title, _artist;
    private readonly List<Rectangle> _bars = new();
    private readonly FontIcon _countGlyph;
    private readonly TextBlock _countLabel, _countTime;
    private readonly Border _progressFill;
    private readonly double _progressWidth;

    private IslandMode _mode = IslandMode.Clock;
    private bool _first = true;
    private bool _eqRunning;
    private MediaState _state = MediaState.None;
    private DateTime _now;
    private Spring _pulse = new(0, 0.5, 0.35, 0.002);

    // "Terminou" fica na ilha por alguns segundos (detectado pela transição, não pelo Tick, que o widget Foco também consome).
    private bool _timerWasDone, _focusWasDone;
    private DateTime? _timerDoneAt, _focusDoneAt;

    public IslandWidget(double iconSize, double width, WidgetSettings cfg, FocusTimer focus, MediaWatcher media, bool reduceMotion, WidgetContext ctx)
        : base(WidgetKind.Island, iconSize, width)
    {
        _cfg = cfg;
        _focus = focus;
        _media = media;
        _ctx = ctx;
        _reduceMotion = reduceMotion;
        _timerWasDone = TimerWidget.IsDone;
        _focusWasDone = focus.Current == FocusTimer.State.Finished;
        double pad = iconSize * 0.16;

        // ---- Hora: "14:32  qua 9 dez"
        _time = new RollingText(() => { var t = Text(F(0.42), true); t.FontFeatures(); return t; }, reduceMotion);
        _date = Text(F(0.27), false, 0.65);
        var clock = new StackPanel { Orientation = Orientation.Horizontal, Spacing = iconSize * 0.22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        clock.Children.Add(_time.Element);
        clock.Children.Add(_date);
        _clockLayer = Layer(clock);

        // ---- Música: capa · título/artista · equalizador
        double a = iconSize * 0.72;
        _artImage = new Image { Stretch = Stretch.UniformToFill };
        var artGrid = new Grid();
        artGrid.Children.Add(Glyphs.Create(Glyphs.Music, a * 0.45, 0.7));
        artGrid.Children.Add(_artImage);
        _art = new Border { Width = a, Height = a, CornerRadius = new CornerRadius(a * 0.22), Child = artGrid, Background = new SolidColorBrush(Palette.Mix(Palette.Foreground, 0.15)) };
        _title = Text(F(0.28), true);
        _artist = Text(F(0.24), false, 0.65);
        _title.HorizontalAlignment = _artist.HorizontalAlignment = HorizontalAlignment.Left;
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        texts.Children.Add(_title);
        texts.Children.Add(_artist);
        var eq = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Height = iconSize * 0.36 };
        for (int i = 0; i < 3; i++)
        {
            var r = new Rectangle { Width = 3, Height = iconSize * 0.36, RadiusX = 1.5, RadiusY = 1.5, VerticalAlignment = VerticalAlignment.Bottom, Fill = new SolidColorBrush(Palette.Ink) };
            _bars.Add(r);
            eq.Children.Add(r);
        }
        var media3 = new Grid { ColumnSpacing = iconSize * 0.2, Padding = new Thickness(pad * 0.6, 0, pad, 0) };
        media3.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        media3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        media3.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(texts, 1);
        Grid.SetColumn(eq, 2);
        media3.Children.Add(_art);
        media3.Children.Add(texts);
        media3.Children.Add(eq);
        _mediaLayer = Layer(media3);

        // ---- Contagem (timer ou foco): ícone · rótulo · tempo, com barra fina de progresso embaixo
        _countGlyph = Glyphs.Create(Glyphs.Timer, iconSize * 0.34);
        _countLabel = Text(F(0.25), false, 0.65);
        _countTime = Text(F(0.42), true);
        _countTime.FontFeatures();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = iconSize * 0.18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_countGlyph);
        row.Children.Add(_countLabel);
        row.Children.Add(_countTime);
        _progressWidth = Math.Max(10, width - pad * 4);
        double barH = Math.Max(2, iconSize * 0.05);
        _progressFill = new Border { Height = barH, Width = 0, CornerRadius = new CornerRadius(barH / 2), HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Palette.Ink) };
        var track = new Grid
        {
            Width = _progressWidth, Height = barH, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, iconSize * 0.06),
        };
        track.Children.Add(new Border { CornerRadius = new CornerRadius(barH / 2), Background = new SolidColorBrush(Palette.Track(Palette.Ink)) });
        track.Children.Add(_progressFill);
        var count = new Grid();
        count.Children.Add(row);
        count.Children.Add(track);
        _countLayer = Layer(count);

        // ---- Aviso rápido: ícone · texto · nível
        _osdGlyph = Glyphs.Create(Glyphs.Volume3, iconSize * 0.36);
        _osdText = Text(F(0.27), true);
        _osdBar = Math.Max(16, width * 0.36);
        _osdFill = new Border { Height = Math.Max(3, iconSize * 0.08), Width = 0, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Palette.Ink) };
        _osdTrack = new Grid { Width = _osdBar, Height = _osdFill.Height, VerticalAlignment = VerticalAlignment.Center };
        _osdTrack.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Palette.Track(Palette.Ink)) });
        _osdTrack.Children.Add(_osdFill);
        var osdRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = iconSize * 0.2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        osdRow.Children.Add(_osdGlyph);
        osdRow.Children.Add(_osdText);
        osdRow.Children.Add(_osdTrack);
        _osdLayer = Layer(osdRow);

        Root.Children.Add(_clockLayer);
        Root.Children.Add(_mediaLayer);
        Root.Children.Add(_countLayer);
        Root.Children.Add(_osdLayer);
        _osdHandler = TryShowOsd;
        Root.Loaded += (_, _) => { if (!OsdPopup.Islands.Contains(_osdHandler)) OsdPopup.Islands.Add(_osdHandler); };
        Root.Unloaded += (_, _) => OsdPopup.Islands.Remove(_osdHandler);
        Root.CenterPoint = new Vector3((float)(width / 2), (float)(iconSize / 2), 0);
        Show(IslandMode.Clock, animate: false);
    }

    private static Grid Layer(UIElement content)
    {
        var g = new Grid { Visibility = Visibility.Collapsed, RenderTransform = new TranslateTransform() };
        g.Children.Add(content);
        return g;
    }

    private Grid LayerOf(IslandMode m) => m switch
    {
        IslandMode.Media => _mediaLayer,
        IslandMode.Focus or IslandMode.Timer => _countLayer,
        IslandMode.Osd => _osdLayer,
        _ => _clockLayer,
    };

    public override string Tooltip => _mode switch
    {
        IslandMode.Timer => TimerWidget.IsDone
            ? L.T("Timer done!") + "\n" + L.T("Click: dismiss")
            : L.F("Timer: {0} left", IslandRules.Countdown(TimerWidget.Remaining)) + "\n" + L.T("Right-click: stop"),
        IslandMode.Focus => _focus.Current switch
        {
            FocusTimer.State.Running => L.F("Focus: {0} left", FocusTimer.Format(_focus.Remaining(_now))) + "\n" + L.T("Click: pause"),
            FocusTimer.State.Paused => L.F("Focus paused ({0})", FocusTimer.Format(_focus.Remaining(_now))) + "\n" + L.T("Click: resume"),
            _ => L.T("Focus done!") + "\n" + L.T("Click: dismiss"),
        },
        IslandMode.Osd => _osdText.Text,
        IslandMode.Media => $"{_state.Title}{(string.IsNullOrEmpty(_state.Artist) ? "" : " — " + _state.Artist)}\n"
            + L.T(_state.Playing ? "Click: pause" : "Click: play") + " · " + L.T("Right-click: previous/next track"),
        _ => _now.ToString("D", L.Culture) + "\n" + L.T("Click: calendar · Right-click: quick timer"),
    };

    public override void Update(WidgetData d)
    {
        _now = d.Now;
        TimerWidget.Poll(); // o aviso sonoro toca mesmo sem o widget Timer no Dock
        _focus.Tick(d.Now);

        bool timerDone = TimerWidget.IsDone;
        if (timerDone && !_timerWasDone) _timerDoneAt = d.Now;
        if (!TimerWidget.IsActive) _timerDoneAt = null;
        _timerWasDone = timerDone;

        bool focusDone = _focus.Current == FocusTimer.State.Finished;
        if (focusDone && !_focusWasDone) _focusDoneAt = d.Now;
        if (!focusDone) _focusDoneAt = null;
        _focusWasDone = focusDone;

        bool timerActive = TimerWidget.IsActive && IslandRules.CountdownActive(!timerDone, _timerDoneAt, d.Now);
        bool focusActive = IslandRules.CountdownActive(_focus.Current is FocusTimer.State.Running or FocusTimer.State.Paused, _focusDoneAt, d.Now);
        _state = d.Media;
        var mode = IslandRules.Pick(timerActive, focusActive, d.MediaActive);
        if (DateTime.Now < _osdUntil) mode = IslandMode.Osd; // aviso rápido passa na frente por 1–8 s

        // Conteúdo de cada camada (só a visível precisa estar em dia, mas é barato manter todas).
        _time.Set(DockCalendar.Time(d.Now, _cfg.Clock24h, _cfg.ClockSeconds));
        if (Root.XamlRoot != null) CalendarFlyout.CheckReminders(_ctx, Root); // lembretes da agenda (com ou sem o widget Relógio)
        _date.Text = L.Current.Code is "zh-Hans" or "ja" or "ko" ? d.Now.ToString("M/d ddd", L.Culture) : d.Now.ToString("ddd d MMM", L.Culture).Replace(".", "");

        if (_state.HasSession)
        {
            _title.Text = string.IsNullOrWhiteSpace(_state.Title) ? L.T("Untitled") : _state.Title;
            _artist.Text = _state.Artist;
            _artImage.Source = d.MediaArt;
        }
        SetEqualizer(mode == IslandMode.Media && _state.Playing);

        if (mode == IslandMode.Timer)
        {
            Glyphs.Set(_countGlyph, Glyphs.Timer);
            _countLabel.Text = L.T("Timer");
            _countTime.Text = timerDone ? L.T("Done") : IslandRules.Countdown(TimerWidget.Remaining);
            SetProgress(timerDone ? 1 : TimerWidget.Fraction);
        }
        else if (mode == IslandMode.Focus)
        {
            Glyphs.Set(_countGlyph, Glyphs.Stopwatch);
            _countLabel.Text = L.T(_focus.Current == FocusTimer.State.Paused ? "Paused" : "Focus");
            _countTime.Text = focusDone ? L.T("Done") : IslandRules.Countdown(_focus.Remaining(d.Now));
            _countTime.Opacity = _focus.Current == FocusTimer.State.Paused ? 0.55 : 1;
            SetProgress(focusDone ? 1 : _focus.Fraction(d.Now));
        }
        if (mode != IslandMode.Focus) _countTime.Opacity = 1;

        if (mode != _mode || _first)
        {
            bool countToCount = !_first && (_mode is IslandMode.Timer or IslandMode.Focus) && (mode is IslandMode.Timer or IslandMode.Focus);
            var old = _mode;
            _mode = mode;
            if (!countToCount) Show(mode, animate: !_first, from: old);
            if (!_first) { _pulse.Snap(0); _pulse.Velocity = 4; } // "respiro" ao trocar de estado
            _first = false;
        }
    }

    /// <summary>Mostra um aviso rápido na ilha (true = mostrou; a ilha precisa estar na tela).</summary>
    private bool TryShowOsd(OsdEvent e)
    {
        if (Root.XamlRoot is null || Root.ActualWidth <= 0) return false;
        Glyphs.Set(_osdGlyph, OsdPopup.GlyphOf(e.Kind, e.Level));
        _osdText.Text = e.Text;
        _osdTrack.Visibility = e.Level is null ? Visibility.Collapsed : Visibility.Visible;
        _osdText.MaxWidth = e.Level is null ? Width * 0.8 : Width * 0.42;
        _osdFill.Width = Math.Clamp(e.Level ?? 0, 0, 1) * _osdBar;
        _osdUntil = DateTime.Now + OsdRules.HoldFor(e.Kind);
        if (_mode != IslandMode.Osd)
        {
            var old = _mode;
            _mode = IslandMode.Osd;
            Show(IslandMode.Osd, animate: !_first, from: old);
            _pulse.Snap(0);
            _pulse.Velocity = 4;
            _first = false;
        }
        return true;
    }

    private void SetProgress(double fraction) =>
        _progressFill.Width = Math.Clamp(fraction, 0, 1) * _progressWidth;

    private void Show(IslandMode mode, bool animate, IslandMode? from = null)
    {
        var next = LayerOf(mode);
        var prev = from is { } f ? LayerOf(f) : null;
        foreach (var l in new[] { _clockLayer, _mediaLayer, _countLayer, _osdLayer })
            if (l != next && l != prev) l.Visibility = Visibility.Collapsed;
        next.Visibility = Visibility.Visible;
        if (!animate || _reduceMotion || prev is null || prev == next)
        {
            if (prev != null && prev != next) prev.Visibility = Visibility.Collapsed;
            next.Opacity = 1;
            ((TranslateTransform)next.RenderTransform).Y = 0;
            return;
        }
        Grid outgoing = prev;
        double h = Math.Max(10, IconSize * 0.6);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var sb = new Storyboard();
        Slide(sb, outgoing, 0, -h, 1, 0, ease);
        Slide(sb, next, h, 0, 0, 1, ease);
        sb.Completed += (_, _) => { if (LayerOf(_mode) != outgoing) outgoing.Visibility = Visibility.Collapsed; };
        sb.Begin();
    }

    private static void Slide(Storyboard sb, Grid el, double fromY, double toY, double fromO, double toO, EasingFunctionBase ease)
    {
        var y = new DoubleAnimation { From = fromY, To = toY, Duration = TimeSpan.FromMilliseconds(300), EasingFunction = ease };
        Storyboard.SetTarget(y, el.RenderTransform);
        Storyboard.SetTargetProperty(y, "Y");
        var o = new DoubleAnimation { From = fromO, To = toO, Duration = TimeSpan.FromMilliseconds(240), EasingFunction = ease };
        Storyboard.SetTarget(o, el);
        Storyboard.SetTargetProperty(o, "Opacity");
        sb.Children.Add(y);
        sb.Children.Add(o);
    }

    /// <summary>Equalizador no compositor (não acorda o UI thread a cada quadro).</summary>
    private void SetEqualizer(bool playing)
    {
        if (playing == _eqRunning) return;
        _eqRunning = playing;
        double[] periods = [0.62, 0.48, 0.71];
        for (int i = 0; i < _bars.Count; i++)
        {
            var v = ElementCompositionPreview.GetElementVisual(_bars[i]);
            v.CenterPoint = new Vector3(1.5f, (float)_bars[i].Height, 0);
            if (!playing || _reduceMotion)
            {
                v.StopAnimation("Scale.Y");
                v.Scale = new Vector3(1, playing ? 0.6f : 0.25f, 1);
                continue;
            }
            var comp = v.Compositor;
            var anim = comp.CreateScalarKeyFrameAnimation();
            var e = comp.CreateCubicBezierEasingFunction(new Vector2(0.45f, 0f), new Vector2(0.55f, 1f));
            anim.InsertKeyFrame(0f, 0.25f);
            anim.InsertKeyFrame(0.5f, 1f, e);
            anim.InsertKeyFrame(1f, 0.25f, e);
            anim.Duration = TimeSpan.FromSeconds(periods[i]);
            anim.IterationBehavior = AnimationIterationBehavior.Forever;
            anim.DelayTime = TimeSpan.FromSeconds(0.12 * i);
            v.StartAnimation("Scale.Y", anim);
        }
    }

    public override bool Step(double dt)
    {
        _pulse.Step(dt);
        float s = 1 + (float)(_pulse.Value * 0.06);
        Root.Scale = new Vector3(s, s, 1);
        return !_pulse.IsSettled;
    }

    public override void OnClick(FrameworkElement anchor, global::Windows.Foundation.Point at)
    {
        switch (_mode)
        {
            case IslandMode.Timer:
                if (TimerWidget.IsDone) TimerWidget.Stop(_ctx); // dispensa o aviso
                break;
            case IslandMode.Focus:
                if (_focus.Current == FocusTimer.State.Finished) _focus.Reset(); else _focus.Toggle(DateTime.Now);
                _ctx.Refresh();
                break;
            case IslandMode.Media:
                _ = _media.TogglePlayPauseAsync();
                break;
            case IslandMode.Osd:
                _osdUntil = DateTime.MinValue;
                _ctx.Refresh();
                break;
            default:
                CalendarFlyout.Show(_ctx, anchor, at, DateOnly.FromDateTime(_now));
                break;
        }
    }

    public override void AddMenuItems(MenuFlyout menu)
    {
        if (_state.HasSession)
        {
            if (_state.CanPrevious) menu.Items.Add(Item(L.T("Previous track"), "", () => _ = _media.PreviousAsync()));
            menu.Items.Add(Item(_state.Playing ? L.T("Pause") : L.T("Play"), _state.Playing ? "" : "", () => _ = _media.TogglePlayPauseAsync()));
            if (_state.CanNext) menu.Items.Add(Item(L.T("Next track"), "", () => _ = _media.NextAsync()));
            menu.Items.Add(new MenuFlyoutSeparator());
        }

        if (TimerWidget.IsActive)
            menu.Items.Add(Item(L.T("Stop timer"), "", () => TimerWidget.Stop(_ctx)));
        else
        {
            var sub = new MenuFlyoutSubItem { Text = L.T("Quick timer"), Icon = new FontIcon { Glyph = Glyphs.Timer } };
            foreach (int m in new[] { 1, 5, 10, 15, 25, 60 })
                sub.Items.Add(Item(L.F("{0} min", m), Glyphs.Timer, () => TimerWidget.Start(_ctx, m)));
            menu.Items.Add(sub);
        }

        bool focusOn = _focus.Current is FocusTimer.State.Running or FocusTimer.State.Paused;
        menu.Items.Add(Item(
            _focus.Current == FocusTimer.State.Running ? L.T("Pause focus") : focusOn ? L.T("Resume focus") : L.F("Start focus ({0} min)", _cfg.FocusMinutes),
            Glyphs.Stopwatch, () => { _focus.Toggle(DateTime.Now); _ctx.Refresh(); }));
        if (focusOn) menu.Items.Add(Item(L.T("Stop focus"), "", () => { _focus.Reset(); _ctx.Refresh(); }));
    }
}
