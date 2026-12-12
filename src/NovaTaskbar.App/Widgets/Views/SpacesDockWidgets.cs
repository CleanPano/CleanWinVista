using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Rectangle = Microsoft.UI.Xaml.Shapes.Rectangle;
using NovaTaskbar.Core.Localization;
using NovaTaskbar.Core.Widgets;
using NovaTaskbar.Windows.SystemInfo;
using Windows.UI;

namespace NovaTaskbar.App.Widgets;

// Widgets inspirados no Spaces Dock (github.com/baranskyi/omarchy-spaces-dock, MIT). Implementação própria em WinUI,
// no padrão "clássico minimalista" do CleanWinVista: tudo na tinta do Dock; amarelo/vermelho só como alarme.

/// <summary>Anéis de sistema (CPU, GPU, RAM, disco) com o nome no meio; clique abre o painel do sistema.</summary>
internal sealed class StatsWidget : WidgetView
{
    private readonly WidgetSettings _cfg;
    private readonly List<(string Name, Ring Ring)> _rings = new();
    private WidgetData _last = new();

    public StatsWidget(double iconSize, double width, WidgetSettings cfg) : base(WidgetKind.Stats, iconSize, width)
    {
        _cfg = cfg;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = iconSize * 0.13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        void Add(bool on, string name)
        {
            if (!on) return;
            double diameter = iconSize * 0.82, thickness = Math.Max(2.5, iconSize * 0.09);
            var ring = new Ring(diameter, thickness);
            // O nome cabe no furo do anel: fonte proporcional ao diâmetro interno (sem o mínimo de 9 px)
            // e um Viewbox que só encolhe, para nunca encostar no arco animado.
            double hole = diameter - 2 * thickness;
            var label = Text(Math.Max(6, hole * 0.34), true, 0.9);
            label.Text = name;
            var fit = new Viewbox
            {
                Width = hole * 0.72,
                Height = hole * 0.5,
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Child = label,
            };
            var g = new Grid { VerticalAlignment = VerticalAlignment.Center };
            g.Children.Add(ring.Element);
            g.Children.Add(fit);
            row.Children.Add(g);
            _rings.Add((name, ring));
        }
        Add(cfg.StatCpu, "CPU");
        Add(cfg.StatGpu, "GPU");
        Add(cfg.StatRam, "RAM");
        Add(cfg.StatDisk, "SSD");
        if (_rings.Count == 0) Add(true, "CPU");
        Root.Children.Add(row);
    }

    private double? Value(string name, WidgetData d) => name switch
    {
        "CPU" => d.Cpu,
        "GPU" => d.Gpu,
        "RAM" => d.Memory?.UsedPercent,
        "SSD" => d.Disk?.UsedPercent,
        _ => null,
    };

    // Uma linha curta: o detalhe (GB, núcleos, histórico) fica no painel do clique.
    public override string Tooltip =>
        string.Join(" · ", _rings.Select(r => $"{(r.Name == "SSD" ? L.T("Disk") : r.Name)} {(Value(r.Name, _last) is { } v ? $"{v:0}%" : "—")}" +
            (r.Name == "RAM" && _last.Memory is { } m ? $" ({(m.TotalBytes - m.AvailableBytes) / 1073741824.0:0.0}/{m.TotalBytes / 1073741824.0:0} GB)" : "")));

    public override void Update(WidgetData d)
    {
        _last = d;
        foreach (var (name, ring) in _rings)
        {
            double? v = Value(name, d);
            int level = _cfg.AlarmColors ? StatAlarm.Level(StatAlarm.Metric.Load, v) : 0;
            ring.Set(v / 100, Palette.Alarm(level));
        }
    }

    public override bool Step(double dt)
    {
        bool moving = false;
        foreach (var (_, ring) in _rings) moving |= ring.Step(dt);
        return moving;
    }

    public override void OnClick(FrameworkElement anchor, global::Windows.Foundation.Point at) =>
        WidgetActions.ShowFlyout(SystemPanel.Build(_last), anchor, at);

    public override void AddMenuItems(MenuFlyout menu)
    {
        menu.Items.Add(Item(L.T("Task Manager"), "", () => WidgetActions.Open(Path.Combine(Environment.SystemDirectory, "Taskmgr.exe"))));
    }
}

/// <summary>Painel do sistema: gráfico de 2 minutos, núcleos, disco e modo de energia.</summary>
internal static class SystemPanel
{
    public static UIElement Build(WidgetData d)
    {
        var panel = new StackPanel { Spacing = 8, Padding = new Thickness(4), MinWidth = 320 };
        var title = Header(L.T("System"));
        panel.Children.Add(title);
        double w = 300, h = 46;

        void Metric(string name, double? value, History history, string extra = "")
        {
            var row = new Grid();
            var label = Line($"{name}  {(value is { } v ? $"{v:0}%" : "—")}{extra}");
            row.Children.Add(label);
            panel.Children.Add(row);
            var chart = new Chart(w, h, WidgetStyle.Line);
            chart.Draw([new Series(history, Palette.Ink)], 100);
            panel.Children.Add(chart.Element);
        }

        Metric("CPU", d.Cpu, d.CpuHistory);
        if (d.Gpu is not null) Metric("GPU", d.Gpu, d.GpuHistory);
        if (d.Memory is { } m)
            Metric("RAM", m.UsedPercent, d.RamHistory, "  ·  " + L.F("{0:0.0} of {1:0.0} GB", (m.TotalBytes - m.AvailableBytes) / 1073741824.0, m.TotalBytes / 1073741824.0));

        if (d.Cores.Count > 0)
        {
            panel.Children.Add(Line(L.F("{0} cores", d.Cores.Count)));
            var bars = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Height = 28 };
            double bw = Math.Clamp((w - 2 * (d.Cores.Count - 1)) / d.Cores.Count, 2, 14);
            foreach (var c in d.Cores)
            {
                var cell = new Grid { Width = bw, Height = 28, Background = Palette.Brush(Palette.Track(Palette.Ink)) };
                cell.Children.Add(new Rectangle { Height = Math.Max(1, 28 * c / 100), VerticalAlignment = VerticalAlignment.Bottom, Fill = Palette.Brush(Palette.Ink) });
                ToolTipService.SetToolTip(cell, $"{c:0}%");
                bars.Children.Add(cell);
            }
            panel.Children.Add(bars);
        }

        if (d.Disk is { } disk)
            panel.Children.Add(Line(L.F("Disk {0}: {1:0}% used · {2:0.0} GB free", disk.Name, disk.UsedPercent, disk.FreeBytes / 1073741824.0)));

        if (PowerModes.Current() is { } mode) panel.Children.Add(PowerModePicker.Build(mode));

        // Gerenciador de tarefas (ideia do PixelPerch): abre dentro do painel, só quando pedido.
        var tasks = new Expander { Header = L.T("Apps and processes"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        tasks.Expanding += (_, _) => { if (tasks.Content is null) tasks.Content = TaskList.Build(() => tasks.IsExpanded); };
        panel.Children.Add(tasks);
        return panel;
    }

    internal static TextBlock Header(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Opacity = 0.7 };
        return t;
    }

    internal static TextBlock Line(string text) => new() { Text = text, FontSize = 13, TextWrapping = TextWrapping.Wrap };
}

/// <summary>Modo de energia do Windows (eficiência / equilibrado / desempenho), como o seletor do Spaces Dock.</summary>
internal static class PowerModePicker
{
    public static UIElement Build(PowerModes.Mode current)
    {
        var box = new StackPanel { Spacing = 2 };
        box.Children.Add(SystemPanel.Header(L.T("Power mode")));
        foreach (var (mode, name) in new[]
        {
            (PowerModes.Mode.Performance, L.T("Best performance")),
            (PowerModes.Mode.Balanced, L.T("Balanced")),
            (PowerModes.Mode.Efficiency, L.T("Best power efficiency")),
        })
        {
            var option = new RadioButton { Content = name, GroupName = "power-mode", IsChecked = mode == current, MinWidth = 0 };
            var m = mode;
            option.Checked += (_, _) => PowerModes.Set(m);
            box.Children.Add(option);
        }
        return box;
    }
}

/// <summary>Brilho do monitor do Dock: anel + sol; rodinha ±5 %, clique abre o controle deslizante.</summary>
internal sealed class BrightnessWidget : WidgetView
{
    private readonly WidgetHost _host;
    private readonly Ring _ring;
    private int? _value;

    public BrightnessWidget(double iconSize, double width, WidgetHost host) : base(WidgetKind.Brightness, iconSize, width)
    {
        _host = host;
        _ring = new Ring(iconSize * 0.82, Math.Max(2.5, iconSize * 0.09));
        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        g.Children.Add(_ring.Element);
        g.Children.Add(Glyphs.Create("", iconSize * 0.34));
        Root.Children.Add(g);
    }

    public override string Tooltip => _value is { } v
        ? L.F("Brightness {0}%", v) + "\n" + L.T("Click: adjust · Scroll: ±5%")
        : L.T("This monitor does not allow brightness control (DDC/CI)");

    public override void Update(WidgetData d)
    {
        _value = d.Brightness;
        _ring.Set(_value / 100.0, Palette.Ink);
    }

    public override bool Step(double dt) => _ring.Step(dt);

    public override void OnWheel(int delta)
    {
        if (_value is not { } v) return;
        _ = _host.SetBrightnessAsync(v + Math.Sign(delta) * 5);
    }

    public override void OnClick(FrameworkElement anchor, global::Windows.Foundation.Point at)
    {
        if (_value is not { } v) return;
        var panel = new StackPanel { Spacing = 6, Padding = new Thickness(4), MinWidth = 260 };
        panel.Children.Add(SystemPanel.Header(L.T("Brightness")));
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = v, Width = 240, StepFrequency = 1 };
        // Aplica ao soltar/parar (DDC/CI é lento; não manda um comando por pixel).
        var debounce = anchor.DispatcherQueue.CreateTimer();
        debounce.Interval = TimeSpan.FromMilliseconds(180);
        debounce.IsRepeating = false;
        debounce.Tick += (_, _) => _ = _host.SetBrightnessAsync((int)Math.Round(slider.Value));
        slider.ValueChanged += (_, _) => { debounce.Stop(); debounce.Start(); };
        panel.Children.Add(slider);
        var link = new HyperlinkButton { Content = L.T("Display settings"), Padding = new Thickness(0) };
        link.Click += (_, _) => WidgetActions.OpenSettings("ms-settings:display");
        panel.Children.Add(link);
        WidgetActions.ShowFlyout(panel, anchor, at);
    }
}

/// <summary>Manter acordado: xícara (tela ligada) ou monitor apagado (tela pode apagar) num anel cheio; vazio = normal.</summary>
internal sealed class AwakeWidget : WidgetView
{
    private readonly WidgetHost _host;
    private readonly Ring _ring;
    private readonly FontIcon _icon;
    private AwakeMode _mode;
    private AwakeMode _last = AwakeMode.ScreensOn;

    public AwakeWidget(double iconSize, double width, WidgetHost host) : base(WidgetKind.Awake, iconSize, width)
    {
        _host = host;
        _ring = new Ring(iconSize * 0.82, Math.Max(2.5, iconSize * 0.09));
        _icon = Glyphs.Create(Glyphs.Cup, iconSize * 0.34);
        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        g.Children.Add(_ring.Element);
        g.Children.Add(_icon);
        Root.Children.Add(g);
    }

    private static string Name(AwakeMode m) => m switch
    {
        AwakeMode.ScreensOn => L.T("Screens on (no sleep, no lock)"),
        AwakeMode.ScreensOff => L.T("Screens off, PC stays awake"),
        _ => L.T("Normal (Windows sleeps and locks as usual)"),
    };

    public override string Tooltip => L.T("Stay awake") + ": " + Name(_mode) + "\n" + L.T("Click: choose mode · right-click: on/off");

    public override void Update(WidgetData d)
    {
        var cfg = _host.Context.Settings.Current.Widgets;
        _mode = cfg.AwakeMode;
        _last = cfg.AwakeLastMode;
        _ring.Set(_mode == AwakeMode.Off ? 0 : 1, Palette.Ink);
        Glyphs.Set(_icon, _mode == AwakeMode.ScreensOff ? "" : Glyphs.Cup);
        _icon.Opacity = _mode == AwakeMode.Off ? 0.55 : 1;
    }

    public override bool Step(double dt) => _ring.Step(dt);

    public override void OnClick(FrameworkElement anchor, global::Windows.Foundation.Point at)
    {
        var panel = new StackPanel { Spacing = 2, Padding = new Thickness(4), MinWidth = 280 };
        panel.Children.Add(SystemPanel.Header(L.T("Stay awake")));
        Flyout? flyout = null;
        foreach (var m in new[] { AwakeMode.ScreensOn, AwakeMode.ScreensOff, AwakeMode.Off })
        {
            var option = new RadioButton { Content = Name(m), GroupName = "awake", IsChecked = m == _mode, MinWidth = 0 };
            var mode = m;
            option.Checked += (_, _) => { _host.SetAwake(mode); _host.Refresh(); flyout?.Hide(); };
            panel.Children.Add(option);
        }
        flyout = WidgetActions.ShowFlyout(panel, anchor, at);
    }

    public override void AddMenuItems(MenuFlyout menu)
    {
        bool on = _mode != AwakeMode.Off;
        menu.Items.Add(Item(on ? L.T("Turn off Stay awake") : L.T("Turn on Stay awake"), on ? "" : "", () =>
        {
            _host.SetAwake(on ? AwakeMode.Off : _last);
            _host.Refresh();
        }));
    }
}

/// <summary>Limites de IA: por provedor, anel de fora = sessão de 5 h, anel de dentro = semana; letra no meio.</summary>
internal sealed class AiLimitsWidget : WidgetView
{
    private readonly WidgetSettings _cfg;
    private readonly WidgetHost _host;
    private readonly List<(AiProvider Provider, Ring Outer, Ring Inner, TextBlock Mark)> _rings = new();
    private IReadOnlyList<ProviderUsage> _usage = [];

    public AiLimitsWidget(double iconSize, double width, WidgetSettings cfg, WidgetHost host) : base(WidgetKind.AiLimits, iconSize, width)
    {
        _cfg = cfg;
        _host = host;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = iconSize * 0.13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        double d = iconSize * 0.84, t = Math.Max(2.2, iconSize * 0.075);
        void Add(bool on, AiProvider p, string mark)
        {
            if (!on) return;
            var outer = new Ring(d, t);
            var inner = new Ring(d - 2 * (t + 1.5), t);
            inner.Element.HorizontalAlignment = HorizontalAlignment.Center;
            inner.Element.VerticalAlignment = VerticalAlignment.Center;
            var label = Text(F(0.2), true, 0.9);
            label.Text = mark;
            var g = new Grid { Width = d, Height = d, VerticalAlignment = VerticalAlignment.Center };
            g.Children.Add(outer.Element);
            g.Children.Add(inner.Element);
            g.Children.Add(label);
            row.Children.Add(g);
            _rings.Add((p, outer, inner, label));
        }
        Add(cfg.AiClaude, AiProvider.Claude, "C");
        Add(cfg.AiCodex, AiProvider.Codex, "X");
        Add(cfg.AiCopilot, AiProvider.Copilot, "G");
        Add(cfg.AiGemini, AiProvider.Gemini, "P");
        if (_rings.Count == 0) Add(true, AiProvider.Claude, "C");
        Root.Children.Add(row);
    }

    private static string ProviderName(AiProvider p) => p switch
    {
        AiProvider.Claude => "Claude",
        AiProvider.Codex => "Codex",
        AiProvider.Copilot => "Copilot",
        _ => "Gemini",
    };

    private static string Describe(ProviderUsage u)
    {
        var now = DateTimeOffset.UtcNow;
        if (!u.Ok) return ProviderName(u.Provider) + " — " + L.T(u.Error ?? "unavailable");
        string Part(string name, UsageWindow? w) => w is { } x
            ? $"{name} {x.Percent:0}%" + (x.ResetsAt is not null ? " (" + L.F("resets in {0}", AiUsageParser.Until(x.ResetsAt, now)) + ")" : "")
            : "";
        return ProviderName(u.Provider) + " — " + string.Join(" · ", (u.Provider switch
        {
            AiProvider.Copilot => new[] { Part(L.T("premium requests (month)"), u.Session), Part(L.T("chat"), u.Week) },
            AiProvider.Gemini => new[] { Part("Pro", u.Session), Part("Flash", u.Week) },
            _ => new[] { Part(L.T("5-hour session"), u.Session), Part(L.T("week"), u.Week) },
        }).Where(s => s.Length > 0));
    }

    public override string Tooltip => (_usage.Count == 0 ? L.T("AI limits: loading…") : string.Join("\n", _usage.Select(Describe)))
        + "\n" + L.T("Click: details and refresh");

    public override void Update(WidgetData d)
    {
        _usage = d.Ai;
        foreach (var (p, outer, inner, mark) in _rings)
        {
            var u = d.Ai.FirstOrDefault(x => x.Provider == p);
            double? s = u?.Session?.Percent, w = u?.Week?.Percent;
            outer.Set(s / 100, Palette.Alarm(_cfg.AlarmColors ? StatAlarm.Level(StatAlarm.Metric.Load, s) : 0));
            inner.Set(w / 100, Palette.Alarm(_cfg.AlarmColors ? StatAlarm.Level(StatAlarm.Metric.Load, w) : 0));
            mark.Opacity = u is { Ok: true } ? 0.9 : 0.45;
        }
    }

    public override bool Step(double dt)
    {
        bool moving = false;
        foreach (var (_, outer, inner, _) in _rings) moving |= outer.Step(dt) | inner.Step(dt);
        return moving;
    }

    public override void OnClick(FrameworkElement anchor, global::Windows.Foundation.Point at)
    {
        _ = _host.RefreshAiAsync();
        var panel = new StackPanel { Spacing = 6, Padding = new Thickness(4), MinWidth = 300, MaxWidth = 380 };
        panel.Children.Add(SystemPanel.Header(L.T("AI limits")));
        foreach (var u in _usage) panel.Children.Add(SystemPanel.Line(Describe(u)));
        if (_usage.Count == 0) panel.Children.Add(SystemPanel.Line(L.T("Loading…")));
        var hint = SystemPanel.Line(L.T("Outer ring: 5-hour session (Copilot: premium requests, Gemini: Pro). Inner ring: week (Copilot: chat, Gemini: Flash). Reads only the sign-ins saved on this PC."));
        hint.Opacity = 0.6;
        hint.FontSize = 11.5;
        panel.Children.Add(hint);
        WidgetActions.ShowFlyout(panel, anchor, at);
    }
}
