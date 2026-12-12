using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NovaTaskbar.App.Services;
using NovaTaskbar.App.Widgets;
using NovaTaskbar.Core.Configuration;
using NovaTaskbar.Core.Magnification;
using NovaTaskbar.Core.Widgets;
using NovaTaskbar.Windows.SystemInfo;
using NovaTaskbar.Core.Localization;

namespace NovaTaskbar.App.Settings;

public sealed partial class WidgetItem : ObservableObject
{
    private readonly Action<WidgetKind, bool> _toggle;
    private readonly Action<WidgetKind, WidgetStyle> _setStyle;
    private readonly IReadOnlyList<WidgetStyle> _styles;
    private bool _enabled;
    private int _styleIndex;

    internal WidgetItem(WidgetConfig cfg, Action<WidgetKind, bool> toggle, Action<WidgetKind, WidgetStyle> setStyle)
    {
        Kind = cfg.Kind;
        IsLeft = cfg.Side == WidgetSide.Left;
        _enabled = cfg.Enabled;
        _toggle = toggle;
        _setStyle = setStyle;
        _styles = WidgetSettings.Styles(cfg.Kind);
        _styleIndex = Math.Max(0, _styles.ToList().IndexOf(cfg.Style));
        StyleNames = _styles.Select(WidgetLabels.Style).ToList();
    }

    public WidgetKind Kind { get; }
    public string Name => WidgetLabels.Name(Kind);
    public string Glyph => WidgetLabels.Glyph(Kind);
    public IReadOnlyList<string> StyleNames { get; }
    public bool HasStyles => _styles.Count > 1;
    /// <summary>Widget fica à esquerda dos apps (ilhas do Spaces Dock).</summary>
    public bool IsLeft { get; }
    public string SideGlyph => IsLeft ? "\uE76B" : "\uE76C";

    public bool Enabled
    {
        get => _enabled;
        set { if (SetProperty(ref _enabled, value)) _toggle(Kind, value); }
    }

    public int StyleIndex
    {
        get => _styleIndex;
        set { if (value >= 0 && value < _styles.Count && SetProperty(ref _styleIndex, value)) _setStyle(Kind, _styles[value]); }
    }
}

public sealed partial class PinnedAppItem : ObservableObject
{
    public PinnedAppItem(PinnedApp app) { App = app; }
    public PinnedApp App { get; }
    public string Name => App.DisplayName;
    public string Path => App.Folder is { } f ? NovaTaskbar.Core.Localization.L.F("Folder · {0} apps", f.Apps.Count) : App.Path;
}

/// <summary>
/// Configurações básicas de aparência/comportamento. Cada alteração vai direto para o SettingsService,
/// que valida, aplica no Dock imediatamente e grava com debounce.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _svc;
    private readonly Func<Task> _pickAndPin;
    private bool _syncing;

    internal SettingsViewModel(SettingsService svc, Func<Task> pickAndPin)
    {
        _svc = svc;
        _pickAndPin = pickAndPin;
        Swatches = ["", "#1C1C1E", "#F5F5F7", "#0A84FF", "#30D158", "#FF9F0A", "#FF375F", "#BF5AF2"];
        Reload();
        _svc.Changed += (_, _) => { if (!_syncing) Reload(); };
    }

    public ObservableCollection<PinnedAppItem> PinnedApps { get; } = new();
    /// <summary>Serviços do app (cartão "Perfis, cópias e assistentes" das Configurações).</summary>
    internal IServiceProvider? Services { get; set; }
    public ObservableCollection<WidgetItem> Widgets { get; } = new();
    public IReadOnlyList<string> Swatches { get; }

    private DockSettings S => _svc.Current;

    private void Set(Action<DockSettings> mutate, params string[] dependents)
    {
        if (_syncing) return;
        _syncing = true;
        try { _svc.Update(mutate); }
        finally { _syncing = false; }
        foreach (var d in dependents) OnPropertyChanged(d);
    }

    public void Reload()
    {
        _syncing = true;
        try
        {
            OnPropertyChanged(string.Empty); // todas as propriedades
            PinnedApps.Clear();
            foreach (var a in S.PinnedApps) PinnedApps.Add(new PinnedAppItem(a));
            Widgets.Clear();
            foreach (var w in S.Widgets.Items)
                Widgets.Add(new WidgetItem(w,
                    (k, on) => Set(s => s.Widgets.Items.First(i => i.Kind == k).Enabled = on),
                    (k, st) => Set(s => s.Widgets.Items.First(i => i.Kind == k).Style = st)));
        }
        finally { _syncing = false; }
    }

    // ---------------- Modo
    public int ModeIndex
    {
        get => (int)S.Mode;
        set
        {
            if (value < 0 || value == (int)S.Mode) return;
            Set(s => DockModePresets.Apply(s, (DockMode)value));
            Reload();
        }
    }

    // ---------------- Aparência
    public int MaterialIndex
    {
        get => (int)S.Appearance.Material;
        set
        {
            if (value < 0 || value == (int)S.Appearance.Material) return;
            Set(s =>
            {
                var m = (GlassMaterial)value;
                // Tint sem desfoque precisa de mais opacidade para ser legível.
                if (m == GlassMaterial.Tint && s.Appearance.TintOpacity < 0.4) s.Appearance.TintOpacity = 0.6;
                if (m != GlassMaterial.Tint && s.Appearance.TintOpacity > 0.6) s.Appearance.TintOpacity = 0.15;
                s.Appearance.Material = m;
            }, nameof(TintOpacity), nameof(MaterialNote), nameof(IsTint), nameof(IsDwmMaterial));
        }
    }

    public bool IsTint => S.Appearance.Material == GlassMaterial.Tint;
    public bool IsDwmMaterial => !IsTint;

    public string MaterialNote => S.Appearance.Material switch
    {
        GlassMaterial.Acrylic => L.T("Real blur of what is behind the Dock (Windows Desktop Acrylic). Corners rounded by Windows itself."),
        GlassMaterial.AcrylicThin => L.T("More transparent Acrylic (Thin variant)."),
        GlassMaterial.Mica => L.T("Mica tints with the wallpaper color; it does not blur windows behind the Dock."),
        _ => L.T("No blur: translucent glass drawn by the app, with any corner radius."),
    };

    public int ThemeIndex
    {
        get => (int)S.Appearance.Theme;
        set { if (value >= 0 && value != (int)S.Appearance.Theme) Set(s => s.Appearance.Theme = (ThemePreference)value); }
    }

    public string TintColor => S.Appearance.TintColor;

    [RelayCommand]
    private void SetTint(string? hex) => Set(s => s.Appearance.TintColor = hex ?? "", nameof(TintColor));

    public double TintOpacity
    {
        get => Math.Round(S.Appearance.TintOpacity * 100);
        set => Set(s => s.Appearance.TintOpacity = value / 100.0);
    }

    public double LuminosityOpacity
    {
        get => Math.Round(S.Appearance.LuminosityOpacity * 100);
        set => Set(s => s.Appearance.LuminosityOpacity = value / 100.0);
    }

    public double CornerRadius
    {
        get => S.Appearance.CornerRadius;
        set => Set(s => s.Appearance.CornerRadius = value);
    }

    public bool BorderVisible
    {
        get => S.Appearance.BorderVisible;
        set => Set(s => s.Appearance.BorderVisible = value);
    }

    // ---------------- Layout
    public double IconSize
    {
        get => S.Layout.IconSize;
        set => Set(s => s.Layout.IconSize = Math.Round(value));
    }

    public double IconSpacing
    {
        get => S.Layout.IconSpacing;
        set => Set(s => s.Layout.IconSpacing = Math.Round(value), nameof(DensityIndex));
    }

    public double DockPadding
    {
        get => S.Layout.Padding;
        set => Set(s => s.Layout.Padding = Math.Round(value), nameof(DensityIndex));
    }

    public double ScreenMargin
    {
        get => S.Layout.ScreenMargin;
        set => Set(s => s.Layout.ScreenMargin = Math.Round(value));
    }

    // ---------------- Magnificação
    public bool MagnificationEnabled
    {
        get => S.Magnification.Enabled;
        set => Set(s => s.Magnification.Enabled = value);
    }

    public double MaxScalePercent
    {
        get => Math.Round(S.Magnification.MaxScale * 100);
        set => Set(s => s.Magnification.MaxScale = value / 100.0);
    }

    public double MagnificationRadius
    {
        get => S.Magnification.Radius;
        set => Set(s => s.Magnification.Radius = Math.Round(value));
    }

    public double NeighborInfluence
    {
        get => Math.Round(S.Magnification.NeighborInfluence * 100);
        set => Set(s => s.Magnification.NeighborInfluence = value / 100.0);
    }

    public double AnimationDuration
    {
        get => S.Magnification.AnimationDurationMs;
        set => Set(s => s.Magnification.AnimationDurationMs = (int)Math.Round(value));
    }

    public double HoverSmoothing
    {
        get => S.Magnification.HoverSmoothingMs;
        set => Set(s => s.Magnification.HoverSmoothingMs = (int)Math.Round(value));
    }

    public int EasingIndex
    {
        get => (int)S.Magnification.Easing;
        set { if (value >= 0 && value != (int)S.Magnification.Easing) Set(s => s.Magnification.Easing = (EasingCurve)value); }
    }

    // ---------------- Idioma
    public IReadOnlyList<string> LanguageNames { get; } =
        L.Languages.Select(l => l.Code == "en" ? l.NativeName : $"{l.NativeName} — {l.EnglishName}").ToList();

    private readonly string _startLanguage = L.Current.Code;

    public int LanguageIndex
    {
        get => Math.Max(0, L.Languages.ToList().FindIndex(l => l.Code == S.Behavior.Language));
        set
        {
            if (value < 0 || value >= L.Languages.Count) return;
            string code = L.Languages[value].Code;
            if (code == S.Behavior.Language) return;
            Set(s => s.Behavior.Language = code);
            OnPropertyChanged(nameof(LanguageChanged));
        }
    }

    /// <summary>O idioma escolhido é diferente do que está carregado (pede reinício).</summary>
    public bool LanguageChanged => S.Behavior.Language != _startLanguage;

    // ---------------- Comportamento
    /// <summary>Iniciar com o Windows (chave Run do usuário; lida do registro, não do arquivo de configurações).</summary>
    public bool StartWithWindows
    {
        get => StartupRegistration.IsEnabled();
        set
        {
            if (StartupRegistration.Set(value, Environment.ProcessPath ?? "")) OnPropertyChanged();
            if (!S.Behavior.StartupAsked) AnswerStartup(value);
        }
    }

    /// <summary>Pergunta do 1º uso (cartão no topo das Configurações) ainda sem resposta.</summary>
    public bool ShowStartupPrompt => !S.Behavior.StartupAsked;

    public void AnswerStartup(bool start)
    {
        StartupRegistration.Set(start, Environment.ProcessPath ?? "");
        Set(s => s.Behavior.StartupAsked = true);
        OnPropertyChanged(nameof(StartWithWindows));
        OnPropertyChanged(nameof(ShowStartupPrompt));
    }

    /// <summary>Índice = ordem de <see cref="DockVisibility"/> (Sempre, Inteligente, Auto-ocultar).</summary>
    public int VisibilityIndex
    {
        get => (int)S.Behavior.Visibility;
        set { if (Enum.IsDefined((DockVisibility)value)) Set(s => s.Behavior.Visibility = (DockVisibility)value); }
    }

    // Índices = ordem de AppClickAction / AppScrollAction.
    public int ClickActionIndex { get => (int)S.Behavior.ClickAction; set => SetClick(value, (s, a) => s.Behavior.ClickAction = a); }
    public int ShiftClickActionIndex { get => (int)S.Behavior.ShiftClickAction; set => SetClick(value, (s, a) => s.Behavior.ShiftClickAction = a); }
    public int MiddleClickActionIndex { get => (int)S.Behavior.MiddleClickAction; set => SetClick(value, (s, a) => s.Behavior.MiddleClickAction = a); }
    public int ShiftMiddleClickActionIndex { get => (int)S.Behavior.ShiftMiddleClickAction; set => SetClick(value, (s, a) => s.Behavior.ShiftMiddleClickAction = a); }
    public double RevealDelayMs { get => S.Behavior.RevealDelayMs; set => Set(s => s.Behavior.RevealDelayMs = Math.Clamp((int)Math.Round(value), 0, 2000)); }
    public double HideDelayMs { get => S.Behavior.HideDelayMs; set => Set(s => s.Behavior.HideDelayMs = Math.Clamp((int)Math.Round(value), 0, 5000)); }
    public bool ShowHotkey { get => S.Behavior.ShowHotkey; set => Set(s => s.Behavior.ShowHotkey = value); }
    public bool AppHotkeys { get => S.Behavior.AppHotkeys; set => Set(s => s.Behavior.AppHotkeys = value); }
    public bool ReserveSpace { get => S.Behavior.ReserveSpace; set => Set(s => s.Behavior.ReserveSpace = value); }
    public bool IsolateMonitor { get => S.Behavior.IsolateMonitor; set => Set(s => s.Behavior.IsolateMonitor = value); }
    /// <summary>0 = principal; 1… = monitor 1… (MonitorIndex = escolha − 1).</summary>
    public int MonitorChoice
    {
        get => S.Behavior.MonitorIndex + 1;
        set { if (value >= 0) Set(s => s.Behavior.MonitorIndex = value - 1); }
    }
    public bool SquareCorners { get => S.Appearance.SquareCorners; set => Set(s => s.Appearance.SquareCorners = value); }
    public bool DynamicOpacity { get => S.Appearance.DynamicOpacity; set => Set(s => s.Appearance.DynamicOpacity = value); }

    public bool PreviewOnHover
    {
        get => S.Behavior.PreviewOnHover;
        set => Set(s => s.Behavior.PreviewOnHover = value);
    }

    public double PreviewScale
    {
        get => S.Behavior.PreviewScale;
        set { if (!double.IsNaN(value)) Set(s => s.Behavior.PreviewScale = Math.Clamp(Math.Round(value, 1), 0.5, 2.0)); }
    }

    public bool UrgentAttention
    {
        get => S.Behavior.UrgentAttention;
        set => Set(s => s.Behavior.UrgentAttention = value);
    }

    public int IndicatorStyleIndex
    {
        get => (int)S.Behavior.IndicatorStyle;
        set { if (Enum.IsDefined((IndicatorStyle)value)) Set(s => s.Behavior.IndicatorStyle = (IndicatorStyle)value); }
    }

    public int ScrollActionIndex
    {
        get => (int)S.Behavior.ScrollAction;
        set { if (Enum.IsDefined((AppScrollAction)value)) Set(s => s.Behavior.ScrollAction = (AppScrollAction)value); }
    }

    private void SetClick(int value, Action<DockSettings, AppClickAction> apply)
    {
        if (Enum.IsDefined((AppClickAction)value)) Set(s => apply(s, (AppClickAction)value));
    }

    public bool MinimizeIfActive
    {
        get => S.Behavior.MinimizeIfActive;
        set => Set(s => s.Behavior.MinimizeIfActive = value);
    }

    public bool ShowRunningApps
    {
        get => S.Behavior.ShowRunningApps;
        set => Set(s => s.Behavior.ShowRunningApps = value);
    }

    public bool ShowIndicators
    {
        get => S.Behavior.ShowIndicators;
        set => Set(s => s.Behavior.ShowIndicators = value);
    }

    // ---------------- Posição
    /// <summary>Índice = ordem de <see cref="DockEdge"/> (Embaixo, Em cima, Esquerda, Direita).</summary>
    public int EdgeIndex
    {
        get => (int)S.Layout.Edge;
        set { if (Enum.IsDefined((DockEdge)value)) Set(s => s.Layout.Edge = (DockEdge)value); }
    }

    // ---------------- Widgets (modo Estendido)
    public bool IsExtended => S.Mode == DockMode.Extended;
    public bool IsNotExtended => !IsExtended; // x:Bind em Window não aceita conversores

    public bool Clock24h
    {
        get => S.Widgets.Clock24h;
        set => Set(s => s.Widgets.Clock24h = value);
    }

    public bool ClockSeconds
    {
        get => S.Widgets.ClockSeconds;
        set => Set(s => s.Widgets.ClockSeconds = value);
    }

    /// <summary>Widgets com internet (clima, agenda, moedas, serviços). Desligado de fábrica.</summary>
    public bool AllowNetwork
    {
        get => S.Widgets.AllowNetwork;
        set => Set(s => s.Widgets.AllowNetwork = value);
    }

    public double FocusMinutes
    {
        get => S.Widgets.FocusMinutes;
        set => Set(s => s.Widgets.FocusMinutes = (int)Math.Round(value));
    }

    [RelayCommand]
    private void MoveWidgetUp(WidgetItem? item) => MoveWidget(item, -1);

    [RelayCommand]
    private void MoveWidgetDown(WidgetItem? item) => MoveWidget(item, +1);

    private void MoveWidget(WidgetItem? item, int delta)
    {
        if (item is null) return;
        Set(s =>
        {
            int i = s.Widgets.Items.FindIndex(w => w.Kind == item.Kind);
            int j = i + delta;
            if (i < 0 || j < 0 || j >= s.Widgets.Items.Count) return;
            (s.Widgets.Items[i], s.Widgets.Items[j]) = (s.Widgets.Items[j], s.Widgets.Items[i]);
        });
        Reload();
    }

    /// <summary>Troca o widget de lado (esquerda/direita dos apps).</summary>
    [RelayCommand]
    private void FlipWidgetSide(WidgetItem? item)
    {
        if (item is null) return;
        Set(s =>
        {
            var w = s.Widgets.Items.FirstOrDefault(x => x.Kind == item.Kind);
            if (w != null) w.Side = w.Side == WidgetSide.Left ? WidgetSide.Right : WidgetSide.Left;
        });
        Reload();
    }

    // ---------------- Ideias do Spaces Dock (ilhas, densidade, anéis, IA, agentes)
    public bool Islands { get => S.Widgets.Islands; set => Set(s => s.Widgets.Islands = value); }
    public bool CenterApps { get => S.Widgets.CenterApps; set => Set(s => s.Widgets.CenterApps = value); }
    public bool PlayerControls { get => S.Widgets.PlayerControls; set => Set(s => s.Widgets.PlayerControls = value); }
    public bool AlarmColors { get => S.Widgets.AlarmColors; set => Set(s => s.Widgets.AlarmColors = value); }
    public bool StatCpu { get => S.Widgets.StatCpu; set => Set(s => s.Widgets.StatCpu = value); }
    public bool StatGpu { get => S.Widgets.StatGpu; set => Set(s => s.Widgets.StatGpu = value); }
    public bool StatRam { get => S.Widgets.StatRam; set => Set(s => s.Widgets.StatRam = value); }
    public bool StatDisk { get => S.Widgets.StatDisk; set => Set(s => s.Widgets.StatDisk = value); }
    public bool AiClaude { get => S.Widgets.AiClaude; set => Set(s => s.Widgets.AiClaude = value); }
    public bool AiCodex { get => S.Widgets.AiCodex; set => Set(s => s.Widgets.AiCodex = value); }
    public bool AgentBadges { get => S.Widgets.AgentBadges; set => Set(s => s.Widgets.AgentBadges = value); }

    // ---- ideias do PixelPerch
    public bool Popups { get => S.Widgets.Popups; set => Set(s => s.Widgets.Popups = value); }
    public bool HideWindowsOsd { get => S.Widgets.HideWindowsOsd; set => Set(s => s.Widgets.HideWindowsOsd = value); }
    public bool ClipboardImages { get => S.Widgets.ClipboardImages; set => Set(s => s.Widgets.ClipboardImages = value); }
    public bool ClipboardKeep { get => S.Widgets.ClipboardKeep; set => Set(s => s.Widgets.ClipboardKeep = value); }
    public bool ScreenTimeOn { get => S.Widgets.ScreenTimeOn; set => Set(s => s.Widgets.ScreenTimeOn = value); }
    public bool QuickLook { get => S.Widgets.QuickLook; set => Set(s => s.Widgets.QuickLook = value); }
    public bool CheckUpdates { get => S.Widgets.CheckUpdates; set => Set(s => s.Widgets.CheckUpdates = value); }
    public bool DailyWallpaper { get => S.Widgets.DailyWallpaper; set => Set(s => s.Widgets.DailyWallpaper = value); }
    public bool IslandOnTop { get => S.Widgets.IslandOnTop; set => Set(s => s.Widgets.IslandOnTop = value); }
    public bool NotificationBadges { get => S.Widgets.NotificationBadges; set => Set(s => s.Widgets.NotificationBadges = value); }
    public bool ThinLine { get => S.Behavior.ThinLine; set => Set(s => s.Behavior.ThinLine = value); }
    public bool HideWindowsTaskbar { get => S.Behavior.HideWindowsTaskbar; set => Set(s => s.Behavior.HideWindowsTaskbar = value); }

    /// <summary>Compacta / Normal / Espaçosa (espaçamento + preenchimento); -1 = personalizada.</summary>
    public int DensityIndex
    {
        get => DockDensity.IndexOf(S.Layout.IconSpacing, S.Layout.Padding);
        set
        {
            if (value < 0 || value >= DockDensity.Presets.Length) return;
            var p = DockDensity.Presets[value];
            Set(s => { s.Layout.IconSpacing = p.Spacing; s.Layout.Padding = p.Padding; }, nameof(IconSpacing), nameof(DockPadding));
        }
    }

    public string HooksStatus => NovaTaskbar.Windows.Agents.ClaudeHooks.IsInstalled()
        ? L.T("Claude Code hooks installed.")
        : L.T("Claude Code hooks not installed.");

    private string _hooksMessage = "";
    public string HooksMessage { get => _hooksMessage; set => SetProperty(ref _hooksMessage, value); }

    [RelayCommand]
    private void InstallHooks()
    {
        string exe = Environment.ProcessPath ?? "";
        string? error = exe.Length == 0 ? "?" : NovaTaskbar.Windows.Agents.ClaudeHooks.Install(exe);
        HooksMessage = error is null ? L.T("Done. A backup of settings.json was saved next to it.") : L.F("Could not change settings.json: {0}", error);
        OnPropertyChanged(nameof(HooksStatus));
    }

    [RelayCommand]
    private void RemoveHooks()
    {
        string? error = NovaTaskbar.Windows.Agents.ClaudeHooks.Uninstall();
        HooksMessage = error is null ? L.T("Hooks removed. A backup of settings.json was saved next to it.") : L.F("Could not change settings.json: {0}", error);
        OnPropertyChanged(nameof(HooksStatus));
    }

    [RelayCommand]
    private void UseExtended()
    {
        Set(s => DockModePresets.Apply(s, DockMode.Extended));
        Reload();
    }

    // ---------------- Apps
    [RelayCommand]
    private Task AddApp() => _pickAndPin();

    [RelayCommand]
    private void RemoveApp(PinnedAppItem? item)
    {
        if (item is null) return;
        Set(s => s.PinnedApps.RemoveAll(a => a.Id == item.App.Id));
        Reload();
    }

    [RelayCommand]
    private void MoveUp(PinnedAppItem? item) => Move(item, -1);

    [RelayCommand]
    private void MoveDown(PinnedAppItem? item) => Move(item, +1);

    private void Move(PinnedAppItem? item, int delta)
    {
        if (item is null) return;
        Set(s =>
        {
            int i = s.PinnedApps.FindIndex(a => a.Id == item.App.Id);
            int j = i + delta;
            if (i < 0 || j < 0 || j >= s.PinnedApps.Count) return;
            (s.PinnedApps[i], s.PinnedApps[j]) = (s.PinnedApps[j], s.PinnedApps[i]);
        });
        Reload();
    }

    [RelayCommand]
    private void RestoreFactory()
    {
        Set(s =>
        {
            var fresh = new DockSettings();
            s.Appearance = fresh.Appearance;
            s.Magnification = fresh.Magnification;
            s.Behavior = fresh.Behavior;
            DockModePresets.Apply(s, DockModePresets.FactoryMode);
        });
        Reload();
    }
}
