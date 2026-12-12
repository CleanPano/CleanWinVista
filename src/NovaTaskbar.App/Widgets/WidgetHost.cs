using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using NovaTaskbar.App.Services;
using NovaTaskbar.Core.Widgets;
using NovaTaskbar.Windows.SystemInfo;

namespace NovaTaskbar.App.Widgets;

/// <summary>
/// Coleta os dados dos widgets e os entrega às views. Um único timer de 1 s, ligado só quando há widgets
/// visíveis (modo Estendido); CPU/RAM/rede a cada 2 s, volume a cada 2 s, bateria a cada 30 s; mídia por eventos.
/// Widgets contextuais (música) têm um segundo timer de 5 s que decide se aparecem no Dock.
/// </summary>
internal sealed class WidgetHost : IDisposable
{
    public static WidgetHost? Instance { get; private set; }

    private readonly SettingsService _settings;
    private readonly ILogger<WidgetHost> _log;
    private readonly SystemMetrics _metrics = new();
    private readonly WidgetData _data = new();
    private readonly List<WidgetView> _views = new();
    private readonly List<WidgetView> _dockViews = new();
    private readonly List<WidgetView> _extra = new(); // widgets fora do Dock (Ilha no topo)

    /// <summary>Widget mostrado fora do Dock (recebe os mesmos dados).</summary>
    public void AddExtra(WidgetView v) { _extra.Add(v); SetViews(_dockViews.ToList()); }

    public void RemoveExtra(WidgetView v) { _extra.Remove(v); SetViews(_dockViews.ToList()); }
    private DispatcherQueueTimer? _timer;
    private DispatcherQueue? _ui;
    private long _ticks;
    private bool _mediaStarted;
    private string _lastArtKey = "";

    // ---- contexto (widgets que aparecem só quando há o que mostrar)
    private static readonly TimeSpan PauseGrace = TimeSpan.FromSeconds(8);       // música pausada: tempo para retomar pelo Dock
    private DispatcherQueueTimer? _contextTimer;
    private readonly HashSet<WidgetKind> _shown = new();
    private DateTime _lastPlayingUtc = DateTime.MinValue;
    private const int BatteryCheckTicks = 6;   // bateria do sistema: 6 × 5 s = 30 s
    private const int DevicesCheckTicks = 12;  // periféricos: 12 × 5 s = 1 min (consulta Bluetooth é mais cara)
    private readonly DeviceBatteries _devices;
    private long _contextTicks;
    private bool _readingDevices;

    // ---- Ideias do Spaces Dock
    private PerfCounters? _perf;
    private bool _readingBrightness, _readingAi;
    private const int BrightnessCheckTicks = 6; // 6 × 5 s = 30 s (DDC/CI é lento)
    private static readonly TimeSpan AiInterval = TimeSpan.FromMinutes(5);

    /// <summary>Monitor onde o Dock está (brilho). Definido pelo Dock a cada mudança de layout.</summary>
    public static IntPtr DockMonitor { get; set; }

    public WidgetHost(SettingsService settings, AudioVolume audio, MediaWatcher media, WidgetStore store, SecretStore secrets, NetGate net,
        NovaTaskbar.Windows.Apps.AppLauncher launcher, ILogger<WidgetHost> log)
    {
        _settings = settings;
        Audio = audio;
        Media = media;
        _log = log;
        _devices = new DeviceBatteries(log);
        Context = new WidgetContext
        {
            Store = store, Secrets = secrets, Net = net, Audio = audio, Launcher = launcher, Settings = settings, Log = log,
            UI = DispatcherQueue.GetForCurrentThread()!, Refresh = Refresh,
        };
        Instance = this;
        Focus = new FocusTimer(TimeSpan.FromMinutes(settings.Current.Widgets.FocusMinutes));
        settings.Changed += (_, _) =>
        {
            var d = TimeSpan.FromMinutes(_settings.Current.Widgets.FocusMinutes);
            if (Focus.Duration != d) { Focus.SetDuration(d); Refresh(); }
            ApplyAwake();
        };
        ApplyAwake();
    }

    public AudioVolume Audio { get; }
    public MediaWatcher Media { get; }
    public FocusTimer Focus { get; }
    public KeyboardLayouts Keyboards { get; } = new();

    /// <summary>Serviços dos widgets de ferramenta (o Dock preenche Windows/Activate).</summary>
    public WidgetContext Context { get; }

    /// <summary>Largura do widget em vagas (periféricos crescem com o número de aparelhos).</summary>
    public double Slots(WidgetKind kind) => kind == WidgetKind.Devices
        ? WidgetSettings.DevicesWidth(_data.Devices.Count)
        : _settings.Current.Widgets.WidthInSlots(kind);

    /// <summary>Parte da chave do item no Dock que, ao mudar, recria o widget (ex.: nº de periféricos).</summary>
    public string Variant(WidgetKind kind) => kind == WidgetKind.Devices ? Math.Min(_data.Devices.Count, WidgetSettings.MaxDevicesShown).ToString() : "";

    /// <summary>Algum widget mudou de valor e precisa de quadros de animação.</summary>
    public event EventHandler? NeedsFrame;

    /// <summary>Um widget contextual apareceu ou sumiu (o Dock deve sincronizar os itens).</summary>
    public event EventHandler? ContextChanged;

    /// <summary>Widgets comuns sempre aparecem; contextuais só quando há o que mostrar.</summary>
    public bool IsShown(WidgetKind kind) => !WidgetSettings.IsContextual(kind) || _shown.Contains(kind);

    /// <summary>Liga/desliga a observação de contexto (modo Estendido horizontal).</summary>
    public void EnableContext(bool on)
    {
        _ui ??= DispatcherQueue.GetForCurrentThread();
        if (!on) { _contextTimer?.Stop(); return; }
        StartMedia();
        if (_contextTimer is null)
        {
            _contextTimer = _ui.CreateTimer();
            _contextTimer.Interval = TimeSpan.FromSeconds(5);
            _contextTimer.Tick += (_, _) => ContextTick();
        }
        if (!_contextTimer.IsRunning) { _contextTimer.Start(); _contextTicks = 0; ContextTick(raise: false); }
    }

    private void ContextTick(bool raise = true)
    {
        long t = _contextTicks++;
        if (t % BatteryCheckTicks == 0) _data.Battery = SystemMetrics.Battery();
        SampleKeyboard();
        _data.RemovableDrives = DrivesWidget.Read(); // barato (lista de unidades); a cada 5 s
        if (t % DevicesCheckTicks == 0) _ = RefreshDevicesAsync();
        if (t % BrightnessCheckTicks == 0 && Enabled(WidgetKind.Brightness)) _ = RefreshBrightnessAsync();
        Evaluate(raise); // também expira a carência da música pausada
    }

    /// <param name="force">Avisa o Dock mesmo sem mudança de visibilidade (ex.: nº de periféricos mudou a largura).</param>
    private void Evaluate(bool raise, bool force = false)
    {
        var now = DateTime.UtcNow;
        bool changed =
            Toggle(WidgetKind.Media, _data.Media.Playing || now - _lastPlayingUtc < PauseGrace)
            | Toggle(WidgetKind.Battery, _data.Battery.HasBattery)                 // só notebooks/tablets
            | Toggle(WidgetKind.Keyboard, _data.Keyboards.Count >= 2)
            | Toggle(WidgetKind.Devices, _data.Devices.Count > 0)
            | Toggle(WidgetKind.Drives, _data.RemovableDrives.Count > 0)
            | Toggle(WidgetKind.Brightness, _data.Brightness is not null);
        if ((changed || force) && raise) ContextChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool Toggle(WidgetKind kind, bool on) => on ? _shown.Add(kind) : _shown.Remove(kind);

    private void StartMedia()
    {
        if (_mediaStarted || _ui is null) return;
        _mediaStarted = true;
        var ui = _ui;
        Media.Changed += (_, _) => ui.TryEnqueue(() => _ = RefreshMediaAsync());
        _ = Media.StartAsync();
    }

    public WidgetView Create(WidgetKind kind, double iconSize, double spacing, bool reduceMotion)
    {
        if (iconSize <= 0) throw new ArgumentOutOfRangeException(nameof(iconSize), "Widget criado antes do layout (tamanho do ícone 0).");
        var cfg = _settings.Current.Widgets;
        double width = (iconSize + spacing) * Slots(kind) - spacing;
        WidgetView v = kind switch
        {
            WidgetKind.Clock => new ClockWidget(iconSize, width, cfg, reduceMotion, Context),
            WidgetKind.System => new SystemWidget(iconSize, width, cfg.StyleOf(kind)),
            WidgetKind.Network => new NetworkWidget(iconSize, width, cfg.StyleOf(kind)),
            WidgetKind.Battery => new BatteryWidget(iconSize, width),
            WidgetKind.Volume => new VolumeWidget(iconSize, width, Audio),
            WidgetKind.Media => new MediaWidget(iconSize, width, Media, reduceMotion, cfg.PlayerControls),
            WidgetKind.Focus => new FocusWidget(iconSize, width, Focus, cfg, Refresh),
            WidgetKind.Keyboard => new KeyboardWidget(iconSize, width, Keyboards, Refresh),
            WidgetKind.Devices => new DevicesWidget(iconSize, width),
            WidgetKind.Clipboard => new ClipboardWidget(iconSize, width),
            WidgetKind.Screenshot => new ScreenshotWidget(iconSize, width),
            WidgetKind.ColorPicker => new ColorPickerWidget(iconSize, width),
            WidgetKind.Emoji => new EmojiWidget(iconSize, width),
            WidgetKind.Converter => new ConverterWidget(iconSize, width, Context),
            WidgetKind.Calculator => new CalculatorWidget(iconSize, width, Context),
            WidgetKind.Stopwatch => new StopwatchWidget(iconSize, width),
            WidgetKind.Timer => new TimerWidget(iconSize, width, Context),
            WidgetKind.Notes => new NotesWidget(iconSize, width, Context),
            WidgetKind.Todos => new TodosWidget(iconSize, width, Context),
            WidgetKind.Water => new WaterWidget(iconSize, width, Context),
            WidgetKind.Posture => new PostureWidget(iconSize, width, Context),
            WidgetKind.Progress => new ProgressWidget(iconSize, width, Context),
            WidgetKind.AnalogClock => new AnalogClockWidget(iconSize, width),
            WidgetKind.WorldClock => new WorldClockWidget(iconSize, width, Context),
            WidgetKind.Downloads => new DownloadsWidget(iconSize, width),
            WidgetKind.FileShelf => new FileShelfWidget(iconSize, width, Context),
            WidgetKind.Bookmarks => new BookmarksWidget(iconSize, width, Context),
            WidgetKind.Search => new SearchWidget(iconSize, width, Context),
            WidgetKind.AppSwitcher => new AppSwitcherWidget(iconSize, width, Context),
            WidgetKind.Photos => new PhotosWidget(iconSize, width),
            WidgetKind.QuickToggles => new QuickTogglesWidget(iconSize, width, Context),
            WidgetKind.VoiceMemo => new VoiceMemoWidget(iconSize, width, Context),
            WidgetKind.Weather => new WeatherWidget(iconSize, width, Context),
            WidgetKind.Calendar => new CalendarWidget(iconSize, width, Context),
            WidgetKind.Services => new ServicesWidget(iconSize, width, Context),
            WidgetKind.Power => new PowerWidget(iconSize, width, Context),
            WidgetKind.Trash => new TrashWidget(iconSize, width),
            WidgetKind.Drives => new DrivesWidget(iconSize, width),
            WidgetKind.AllApps => new AllAppsWidget(iconSize, width, Context),
            WidgetKind.Island => new IslandWidget(iconSize, width, cfg, Focus, Media, reduceMotion, Context),
            WidgetKind.Stats => new StatsWidget(iconSize, width, cfg),
            WidgetKind.Brightness => new BrightnessWidget(iconSize, width, this),
            WidgetKind.Awake => new AwakeWidget(iconSize, width, this),
            WidgetKind.AiLimits => new AiLimitsWidget(iconSize, width, cfg, this),
            WidgetKind.ScreenTime => new ScreenTimeWidget(iconSize, width),
            WidgetKind.TaskManager => new TaskManagerWidget(iconSize, width),
            WidgetKind.FileConvert => new FileConvertWidget(iconSize, width),
            WidgetKind.Wallpapers => new WallpapersWidget(iconSize, width, Context),
            WidgetKind.Habits => new HabitsWidget(iconSize, width, Context),
            WidgetKind.Picture => new PictureWidget(iconSize, width, Context),
            WidgetKind.Metronome => new MetronomeWidget(iconSize, width, Context),
            WidgetKind.Clicker => new ClickerWidget(iconSize, width, Context),
            WidgetKind.Todoist => new TodoistWidget(iconSize, width, Context),
            WidgetKind.HomeAssistant => new HomeAssistantWidget(iconSize, width, Context),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        return v;
    }

    /// <summary>Define as views ativas; liga/desliga o timer conforme houver widgets.</summary>
    public void SetViews(IEnumerable<WidgetView> views)
    {
        _dockViews.Clear();
        _dockViews.AddRange(views);
        _views.Clear();
        _views.AddRange(_dockViews.Concat(_extra));
        _ui ??= DispatcherQueue.GetForCurrentThread();
        if (_views.Count == 0) { _timer?.Stop(); return; }

        if (_timer is null)
        {
            _timer = _ui.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += (_, _) => Tick();
        }
        if (!_timer.IsRunning) _timer.Start();

        if (_views.Any(v => v.Kind is WidgetKind.Media or WidgetKind.Island)) StartMedia();
        Sample(all: true);
        Push();
    }

    public void Refresh() { _data.Now = DateTime.Now; Push(); }

    public void SetFocusMinutes(int minutes)
    {
        _settings.Update(s => s.Widgets.FocusMinutes = minutes);
        Focus.SetDuration(TimeSpan.FromMinutes(minutes));
        Refresh();
    }

    private void Tick()
    {
        _ticks++;
        Sample(all: false);
        Push();
    }

    private void Sample(bool all)
    {
        _data.Now = DateTime.Now;
        bool Has(WidgetKind k) => _views.Any(v => v.Kind == k);
        try
        {
            if ((Has(WidgetKind.System) || Has(WidgetKind.Stats)) && (all || _ticks % 2 == 0)) SampleSystem();
            if (Has(WidgetKind.Stats) && (all || _ticks % 2 == 0)) SamplePerf();
            if (Has(WidgetKind.Stats) && (all || _ticks % 30 == 0)) _data.Disk = DiskUsage.SystemDrive();
            if (Has(WidgetKind.AiLimits) && DateTime.UtcNow - _data.AiUpdated > AiInterval) _ = RefreshAiAsync();
            if (Has(WidgetKind.Network) && (all || _ticks % 2 == 0)) SampleNetwork();
            if (Has(WidgetKind.Volume) && (all || _ticks % 2 == 1)) _data.Volume = Audio.Read();
            if (Has(WidgetKind.Battery) && (all || _ticks % 30 == 0)) _data.Battery = SystemMetrics.Battery();
            if (Has(WidgetKind.Keyboard)) SampleKeyboard(); // a cada segundo: acompanha a troca de janela/idioma
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            _log.LogWarning(ex, "Falha ao ler métricas");
        }
    }

    private void SampleKeyboard()
    {
        _data.Keyboards = Keyboards.Installed();
        _data.KeyboardCurrent = Keyboards.Current();
    }

    private async Task RefreshDevicesAsync()
    {
        if (_readingDevices) return;
        _readingDevices = true;
        try
        {
            var list = await Task.Run(_devices.ReadAsync); // Bluetooth/WinRT fora do UI thread
            bool changed = list.Count != _data.Devices.Count || !list.SequenceEqual(_data.Devices);
            _data.Devices = list;
            if (changed) { Evaluate(raise: true, force: true); Push(); }
        }
        finally { _readingDevices = false; }
    }

    private void SampleSystem()
    {
        _data.Cpu = _metrics.CpuPercent() ?? _data.Cpu;
        _data.Memory = _metrics.Memory();
        if (_data.Cpu is { } c) _data.CpuHistory.Add(c);
        if (_data.Memory is { } m) _data.RamHistory.Add(m.UsedPercent);
    }

    // ---------------- Ideias do Spaces Dock

    private bool Enabled(WidgetKind kind) =>
        _settings.Current.Mode == NovaTaskbar.Core.Configuration.DockMode.Extended && _settings.Current.Widgets.Items.Any(w => w.Kind == kind && w.Enabled);

    private void SamplePerf()
    {
        _perf ??= new PerfCounters();
        if (!_perf.Sample()) return;
        _data.Gpu = _perf.Gpu();
        _data.Cores = _perf.Cores();
        if (_data.Gpu is { } g) _data.GpuHistory.Add(g);
    }

    /// <summary>Lê o brilho fora do UI thread (DDC/CI leva dezenas de ms).</summary>
    public async Task RefreshBrightnessAsync()
    {
        if (_readingBrightness) return;
        _readingBrightness = true;
        try
        {
            var monitor = DockMonitor;
            int? value = await Task.Run(() => MonitorBrightness.Read(monitor));
            bool appeared = (value is null) != (_data.Brightness is null);
            _data.Brightness = value;
            if (appeared) Evaluate(raise: true);
            Push();
        }
        finally { _readingBrightness = false; }
    }

    public async Task SetBrightnessAsync(int percent)
    {
        var monitor = DockMonitor;
        _data.Brightness = Math.Clamp(percent, 0, 100); // resposta imediata; confirma depois
        Push();
        int? applied = await Task.Run(() => MonitorBrightness.Set(monitor, percent));
        if (applied is null) _log.LogInformation("Brilho: o monitor não aceitou a mudança");
    }

    /// <summary>Aplica o "Manter acordado" (só com o widget ligado; desligar o widget devolve o Windows ao normal).</summary>
    private void ApplyAwake()
    {
        var mode = Enabled(WidgetKind.Awake) ? _settings.Current.Widgets.AwakeMode : AwakeMode.Off;
        if (KeepAwake.Current != mode) KeepAwake.Apply(mode);
    }

    public void SetAwake(AwakeMode mode) => _settings.Update(s =>
    {
        s.Widgets.AwakeMode = mode;
        if (mode != AwakeMode.Off) s.Widgets.AwakeLastMode = mode;
    });

    /// <summary>Limites de IA: lê o login local de cada CLI (só leitura) e consulta o próprio provedor via NetGate.</summary>
    public async Task RefreshAiAsync()
    {
        if (_readingAi) return;
        _readingAi = true;
        _data.AiUpdated = DateTime.UtcNow;
        try
        {
            var cfg = _settings.Current.Widgets;
            var list = new List<ProviderUsage>();
            if (cfg.AiClaude) list.Add(await ReadClaudeAsync());
            if (cfg.AiCodex) list.Add(await ReadCodexAsync());
            if (cfg.AiCopilot) list.Add(await ReadCopilotAsync());
            if (cfg.AiGemini) list.Add(await ReadGeminiAsync());
            _data.Ai = list;
            Push();
        }
        finally { _readingAi = false; }
    }

    private static string Home(string env, string folder) =>
        Environment.GetEnvironmentVariable(env) is { Length: > 0 } custom ? custom
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), folder);

    private static async Task<string?> ReadSmallFileAsync(string path)
    {
        try { return File.Exists(path) && new FileInfo(path).Length < 256 * 1024 ? await File.ReadAllTextAsync(path) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private async Task<ProviderUsage> ReadClaudeAsync()
    {
        if (!Context.Net.Allowed) return ProviderUsage.Fail(AiProvider.Claude, "Internet widgets are off");
        var json = await ReadSmallFileAsync(Path.Combine(Home("CLAUDE_CONFIG_DIR", ".claude"), ".credentials.json"));
        var token = json is null ? null : AiUsageParser.ClaudeToken(json, DateTimeOffset.UtcNow);
        if (token is null) return ProviderUsage.Fail(AiProvider.Claude, "Sign in to Claude Code (run claude)");
        var body = await Context.Net.GetStringAsync(AiUsageParser.ClaudeUsageUrl,
        [
            new("Authorization", "Bearer " + token),
            new("anthropic-beta", "oauth-2025-04-20"),
            new("Accept", "application/json"),
        ]);
        return body is null ? ProviderUsage.Fail(AiProvider.Claude, "Could not read the limits (open Claude Code to renew the sign-in)") : AiUsageParser.ParseClaude(body);
    }

    /// <summary>GitHub Copilot: token pessoal colado nas configurações (guardado com DPAPI).</summary>
    private async Task<ProviderUsage> ReadCopilotAsync()
    {
        if (!Context.Net.Allowed) return ProviderUsage.Fail(AiProvider.Copilot, "Internet widgets are off");
        var token = Context.Secrets.Get("ai:copilot");
        if (string.IsNullOrWhiteSpace(token)) return ProviderUsage.Fail(AiProvider.Copilot, "Paste a GitHub token in settings");
        var headers = new List<KeyValuePair<string, string>> { new("Authorization", "token " + token.Trim()), new("Accept", "application/json"), new("User-Agent", "CleanWinVista") };
        var body = await Context.Net.GetStringAsync(AiUsageParser.CopilotUsageUrl, headers);
        return body is null ? ProviderUsage.Fail(AiProvider.Copilot, "Could not read the limits (check the token)") : AiUsageParser.ParseCopilot(body);
    }

    /// <summary>Gemini CLI: usa o login local (~/.gemini/oauth_creds.json), só leitura, sem renovar o token.</summary>
    private async Task<ProviderUsage> ReadGeminiAsync()
    {
        if (!Context.Net.Allowed) return ProviderUsage.Fail(AiProvider.Gemini, "Internet widgets are off");
        var json = await ReadSmallFileAsync(Path.Combine(Home("GEMINI_HOME", ".gemini"), "oauth_creds.json"));
        var token = json is null ? null : AiUsageParser.GeminiToken(json, DateTimeOffset.UtcNow);
        if (token is null) return ProviderUsage.Fail(AiProvider.Gemini, "Sign in to the Gemini CLI (run gemini)");
        var headers = new List<KeyValuePair<string, string>> { new("Authorization", "Bearer " + token) };
        var load = await Context.Net.PostJsonAsync(AiUsageParser.GeminiLoadUrl, AiUsageParser.GeminiLoadBody, headers);
        var project = load is null ? null : AiUsageParser.GeminiProject(load);
        var body = await Context.Net.PostJsonAsync(AiUsageParser.GeminiQuotaUrl, AiUsageParser.GeminiQuotaBody(project), headers);
        return body is null ? ProviderUsage.Fail(AiProvider.Gemini, "Could not read the limits (open the Gemini CLI to renew the sign-in)") : AiUsageParser.ParseGemini(body);
    }

    private async Task<ProviderUsage> ReadCodexAsync()
    {
        if (!Context.Net.Allowed) return ProviderUsage.Fail(AiProvider.Codex, "Internet widgets are off");
        var json = await ReadSmallFileAsync(Path.Combine(Home("CODEX_HOME", ".codex"), "auth.json"));
        var auth = json is null ? null : AiUsageParser.CodexToken(json);
        if (auth is not { } a) return ProviderUsage.Fail(AiProvider.Codex, "Sign in to the Codex CLI (run codex)");
        var headers = new List<KeyValuePair<string, string>> { new("Authorization", "Bearer " + a.Token), new("Accept", "application/json") };
        if (!string.IsNullOrEmpty(a.Account)) headers.Add(new("ChatGPT-Account-Id", a.Account));
        var body = await Context.Net.GetStringAsync(AiUsageParser.CodexUsageUrl, headers);
        return body is null ? ProviderUsage.Fail(AiProvider.Codex, "Could not read the limits (open the Codex CLI to renew the sign-in)") : AiUsageParser.ParseCodex(body, DateTimeOffset.UtcNow);
    }

    private void SampleNetwork()
    {
        _data.Network = _metrics.Network();
        if (_data.Network is not { } n) return;
        _data.DownHistory.Add(n.Down);
        _data.UpHistory.Add(n.Up);
    }

    /// <summary>Muda o estilo de um widget (a chave do item no Dock inclui o estilo → é recriado).</summary>
    public void SetStyle(WidgetKind kind, WidgetStyle style) => _settings.Update(s =>
    {
        var w = s.Widgets.Items.FirstOrDefault(x => x.Kind == kind);
        if (w != null) w.Style = style;
    });

    private void Push()
    {
        if (_views.Count == 0) return;
        _data.MediaActive = IslandRules.MediaActive(_data.Media.HasSession, _data.Media.Playing, _lastPlayingUtc, DateTime.UtcNow);
        foreach (var v in _views)
        {
            // Push roda em callbacks do DispatcherQueue: uma exceção aqui não chega ao UnhandledException do XAML e o
            // Windows fecha o app na hora (falha "stowed" no CoreMessagingXP, travamento de 10/12/2026). Isola cada widget.
            try { v.Update(_data); }
            catch (Exception ex) { _log.LogError(ex, "Widget {Kind} falhou ao atualizar", v.Kind); }
        }
        NeedsFrame?.Invoke(this, EventArgs.Empty);
    }

    private async Task RefreshMediaAsync()
    {
        var state = await Media.ReadAsync(withThumbnail: true);
        string artKey = state.HasSession ? state.Title + "|" + state.Artist : "";
        if (artKey != _lastArtKey)
        {
            _lastArtKey = artKey;
            _data.MediaArt = await DecodeAsync(state.Thumbnail);
        }
        bool wasPlaying = _data.Media.Playing;
        _data.Media = state;
        if (state.Playing || wasPlaying) _lastPlayingUtc = DateTime.UtcNow; // ao pausar, começa a carência
        Evaluate(raise: true);
        Push();
    }

    private static async Task<ImageSource?> DecodeAsync(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0) return null;
        try
        {
            var bmp = new BitmapImage { DecodePixelWidth = 96 };
            using var ms = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
            await ms.WriteAsync(bytes.AsBuffer());
            ms.Seek(0);
            await bmp.SetSourceAsync(ms);
            return bmp;
        }
        catch (Exception) { return null; } // capa em formato inesperado: mostra o ícone padrão
    }

    public void Dispose()
    {
        _timer?.Stop();
        _contextTimer?.Stop();
        _perf?.Dispose();
        Media.Dispose();
    }
}
