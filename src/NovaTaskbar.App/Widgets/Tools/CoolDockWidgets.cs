using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using NovaTaskbar.Core.Localization;
using NovaTaskbar.Core.Tools;
using NovaTaskbar.Core.Widgets;

namespace NovaTaskbar.App.Widgets;

// Ideias do CoolDock (cooldock.app, 12/12/2026): só ideias de recurso. Desenho e código próprios, no visual do Dock.

/// <summary>Hábitos: anel = feitos hoje; painel com a semana, a sequência e marcar/desmarcar.</summary>
internal sealed class HabitsWidget(double iconSize, double width, WidgetContext ctx) : PanelWidget(WidgetKind.Habits, iconSize, width, "", withRing: true)
{
    private List<Habit> Habits => ctx.Store.Data.Habits;

    public override string Tooltip
    {
        get
        {
            if (Habits.Count == 0) return L.T("Habits: click to add one");
            int done = HabitRules.DoneToday(Habits, DateTime.Today);
            return L.F("Habits: {0} of {1} done today", done, Habits.Count) + "\n" +
                   string.Join("\n", Habits.Select(h => (HabitRules.IsDone(h, DateTime.Today) ? "✓ " : "○ ") + h.Name + "  ·  " + L.F("{0} days in a row", HabitRules.Streak(h, DateTime.Today))));
        }
    }

    public override void Update(WidgetData d)
    {
        int total = Habits.Count, done = HabitRules.DoneToday(Habits, DateTime.Today);
        SetRing(total > 0 ? (double)done / total : 0, Palette.Ink);
        SetBadge(total > done ? (total - done).ToString() : null);
    }

    protected override FrameworkElement BuildPanel()
    {
        var p = Panel(L.T("Habits"), 330);
        var list = new StackPanel { Spacing = 6 };
        void Render()
        {
            list.Children.Clear();
            var today = DateTime.Today;
            foreach (var h in Habits.ToList())
            {
                var habit = h;
                var g = new Grid { ColumnSpacing = 8 };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var check = new CheckBox { IsChecked = HabitRules.IsDone(habit, today), MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
                check.Click += (_, _) => { ctx.Store.Update(_ => HabitRules.Toggle(habit, today)); ctx.Refresh(); Render(); };
                var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                name.Children.Add(new TextBlock { Text = habit.Name, TextTrimming = TextTrimming.CharacterEllipsis });
                name.Children.Add(new TextBlock { Text = L.F("{0} days in a row", HabitRules.Streak(habit, today)), FontSize = 11, Opacity = 0.6 });
                Grid.SetColumn(name, 1);
                var week = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
                foreach (bool on in HabitRules.Week(habit, today))
                    week.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse
                    {
                        Width = 7, Height = 7, StrokeThickness = 1,
                        Stroke = Palette.Brush(Palette.Mix(Palette.Foreground, 0.5)),
                        Fill = on ? Palette.Brush(Palette.Foreground) : null,
                    });
                ToolTipService.SetToolTip(week, L.T("Last 7 days (today on the right)"));
                Grid.SetColumn(week, 2);
                var del = new Button { Content = new FontIcon { Glyph = "", FontSize = 12 }, Padding = new Thickness(6) };
                ToolTipService.SetToolTip(del, L.T("Delete habit"));
                del.Click += (_, _) => { ctx.Store.Update(x => x.Habits.Remove(habit)); ctx.Refresh(); Render(); };
                Grid.SetColumn(del, 3);
                g.Children.Add(check); g.Children.Add(name); g.Children.Add(week); g.Children.Add(del);
                list.Children.Add(g);
            }
            if (Habits.Count == 0) list.Children.Add(Hint(L.T("No habits yet. Add one below (e.g. Read 20 min, Walk, Stretch).")));
        }
        Render();
        p.Children.Add(Scroll(list, 300));
        var box = new TextBox { PlaceholderText = L.T("New habit"), MaxLength = 40, MinWidth = 220 };
        void Add()
        {
            string n = NovaTaskbar.Core.Configuration.SettingsValidator.CleanName(box.Text, 40);
            if (n.Length == 0 || Habits.Count >= Habit.MaxHabits) return;
            ctx.Store.Update(x => x.Habits.Add(new Habit { Name = n }));
            box.Text = "";
            ctx.Refresh();
            Render();
        }
        box.KeyDown += (_, e) => { if (e.Key == global::Windows.System.VirtualKey.Enter) { e.Handled = true; Add(); } };
        p.Children.Add(Row(box, Btn(L.T("Add"), Add)));
        return p;
    }
}

/// <summary>Imagem ou GIF animado escolhido pelo usuário, com o mesmo raio do Dock. Clique escolhe outra.</summary>
internal sealed class PictureWidget : WidgetView
{
    public const long MaxBytes = 25 * 1024 * 1024;
    private readonly WidgetContext _ctx;
    private readonly Image _image = new() { Stretch = Stretch.UniformToFill };
    private readonly Border _frame;
    private readonly FontIcon _empty;
    private string _shown = "";

    public PictureWidget(double iconSize, double width, WidgetContext ctx) : base(WidgetKind.Picture, iconSize, width)
    {
        _ctx = ctx;
        double r = Math.Max(4, iconSize * 0.22);
        _frame = new Border
        {
            Width = width - 4, Height = iconSize * 0.92, CornerRadius = new CornerRadius(r), Child = _image,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(1), BorderBrush = Palette.Brush(Palette.Hairline),
        };
        _empty = Glyphs.Create("", iconSize * 0.4);
        Root.Children.Add(_frame);
        Root.Children.Add(_empty);
    }

    private string PathNow => _ctx.Store.Data.PicturePath;

    public override string Tooltip => PathNow.Length == 0 ? L.T("Picture: click to choose an image or GIF") : System.IO.Path.GetFileName(PathNow) + "\n" + L.T("Click: choose another");

    public override void Update(WidgetData d)
    {
        if (PathNow == _shown) return;
        _shown = PathNow;
        _ = LoadAsync(_shown);
    }

    private async Task LoadAsync(string path)
    {
        _empty.Visibility = path.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (path.Length == 0 || !File.Exists(path)) { _image.Source = null; _empty.Visibility = Visibility.Visible; return; }
        try
        {
            if (new FileInfo(path).Length > MaxBytes) { _image.Source = null; _empty.Visibility = Visibility.Visible; return; }
            var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            using var stream = await file.OpenReadAsync();
            var bmp = new BitmapImage { DecodePixelHeight = (int)Math.Round(IconSize * 3) }; // GIF anima sozinho (AutoPlay)
            await bmp.SetSourceAsync(stream);
            if (path == _shown) _image.Source = bmp;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException)
        {
            _ctx.Log.LogPictureFailure(ex);
            _image.Source = null;
            _empty.Visibility = Visibility.Visible;
        }
    }

    public override void OnClick(FrameworkElement anchor, global::Windows.Foundation.Point at) => _ = PickAsync();

    private async Task PickAsync()
    {
        try
        {
            var picker = new global::Windows.Storage.Pickers.FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WidgetActions.HostWindow);
            foreach (var ext in new[] { ".gif", ".png", ".jpg", ".jpeg", ".webp", ".bmp" }) picker.FileTypeFilter.Add(ext);
            var file = await picker.PickSingleFileAsync();
            if (file is null || string.IsNullOrEmpty(file.Path)) return;
            _ctx.Store.Update(x => x.PicturePath = file.Path);
            _ctx.Refresh();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException) { }
    }

    public override void AddMenuItems(MenuFlyout menu)
    {
        menu.Items.Add(Item(L.T("Choose image or GIF…"), "", () => _ = PickAsync()));
        if (PathNow.Length > 0) menu.Items.Add(Item(L.T("Remove image"), "", () => { _ctx.Store.Update(x => x.PicturePath = ""); _ctx.Refresh(); }));
    }
}

internal static class PictureLog
{
    public static void LogPictureFailure(this Microsoft.Extensions.Logging.ILogger log, Exception ex) =>
        Microsoft.Extensions.Logging.LoggerExtensions.LogInformation(log, "Imagem: não foi possível abrir ({Error})", ex.GetType().Name);
}

/// <summary>Metrônomo: clique liga/desliga; painel com BPM, compasso e "tocar no ritmo".</summary>
internal sealed class MetronomeWidget : PanelWidget
{
    private static readonly byte[] s_tick = TempoRules.ClickWav(false), s_accent = TempoRules.ClickWav(true);
    private static GCHandle s_tickPin, s_accentPin;
    private readonly WidgetContext _ctx;
    private DispatcherQueueTimer? _timer;
    private long _beat;
    private DateTime _next;
    private readonly List<DateTime> _taps = new();
    private TextBlock? _bpmText;

    public MetronomeWidget(double iconSize, double width, WidgetContext ctx) : base(WidgetKind.Metronome, iconSize, width, "", withRing: true)
    {
        _ctx = ctx;
        if (!s_tickPin.IsAllocated) { s_tickPin = GCHandle.Alloc(s_tick, GCHandleType.Pinned); s_accentPin = GCHandle.Alloc(s_accent, GCHandleType.Pinned); }
    }

    private int Bpm => TempoRules.ClampBpm(_ctx.Store.Data.MetronomeBpm);
    private int Beats => Math.Clamp(_ctx.Store.Data.MetronomeBeats, 1, 12);
    private bool Running => _timer?.IsRunning == true;

    public override string Tooltip => L.F("Metronome: {0} BPM, {1}/4", Bpm, Beats) + "\n" + (Running ? L.T("Click: stop") : L.T("Click: start · Right-click: tempo"));

    public override void Update(WidgetData d) => SetBadge(Running ? Bpm.ToString() : null);

    public override void OnClick(FrameworkElement anchor, global::Windows.Foundation.Point at)
    {
        if (Running) Stop(); else Start();
    }

    private void Start()
    {
        _timer ??= _ctx.UI.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(5);
        _timer.IsRepeating = true;
        _timer.Tick -= OnTick;
        _timer.Tick += OnTick;
        _beat = 0;
        _next = DateTime.UtcNow;
        _timer.Start();
        _ctx.Refresh();
    }

    private void Stop()
    {
        _timer?.Stop();
        SetRing(0, Palette.Ink);
        _ctx.Refresh();
    }

    /// <summary>Agenda pela hora (não pela soma de intervalos do timer): o tempo não "escorrega".</summary>
    private void OnTick(DispatcherQueueTimer t, object o)
    {
        var now = DateTime.UtcNow;
        if (now < _next) return;
        bool accent = TempoRules.IsAccent(_beat, Beats);
        Play(accent);
        SetRing(accent ? 1 : 0.5, Palette.Ink);
        _beat++;
        var interval = TempoRules.Interval(Bpm);
        _next += interval;
        if (now - _next > interval) _next = now + interval; // ficou para trás (PC ocupado): recomeça do agora
    }

    private const uint SND_ASYNC = 0x1, SND_NODEFAULT = 0x2, SND_MEMORY = 0x4;

    [DllImport("winmm.dll", SetLastError = false)]
    private static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);

    private static void Play(bool accent) =>
        PlaySound((accent ? s_accentPin : s_tickPin).AddrOfPinnedObject(), IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);

    public override void AddMenuItems(MenuFlyout menu)
    {
        menu.Items.Add(Item(Running ? L.T("Stop") : L.T("Start"), Running ? "" : "", () => { if (Running) Stop(); else Start(); }));
    }

    protected override FrameworkElement BuildPanel()
    {
        var p = Panel(L.T("Metronome"), 300);
        _bpmText = new TextBlock { Text = $"{Bpm} BPM", FontSize = 22, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        p.Children.Add(_bpmText);
        var slider = new Slider { Minimum = TempoRules.MinBpm, Maximum = TempoRules.MaxBpm, StepFrequency = 1, Value = Bpm };
        slider.ValueChanged += (_, e) => { _ctx.Store.Update(x => x.MetronomeBpm = (int)e.NewValue); if (_bpmText != null) _bpmText.Text = $"{(int)e.NewValue} BPM"; };
        p.Children.Add(slider);
        var beats = new ComboBox { Header = L.T("Beats per bar"), ItemsSource = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 12 }.Select(n => n.ToString()).ToList(), SelectedItem = Beats.ToString(), MinWidth = 120 };
        beats.SelectionChanged += (_, _) => { if (beats.SelectedItem is string s && int.TryParse(s, out int n)) _ctx.Store.Update(x => x.MetronomeBeats = n); };
        p.Children.Add(beats);
        var start = Btn(Running ? L.T("Stop") : L.T("Start"), () => { }, accent: true);
        start.Click += (_, _) => { if (Running) Stop(); else Start(); start.Content = Running ? L.T("Stop") : L.T("Start"); };
        var tap = Btn(L.T("Tap tempo"), () =>
        {
            var now = DateTime.UtcNow;
            if (_taps.Count > 0 && (now - _taps[^1]).TotalSeconds > 2.5) _taps.Clear();
            _taps.Add(now);
            if (TempoRules.TapTempo(_taps) is { } bpm) slider.Value = bpm;
        });
        p.Children.Add(Row(start, tap));
        return p;
    }
}

/// <summary>Contador: clique soma; botão direito diminui ou zera.</summary>
internal sealed class ClickerWidget : WidgetView
{
    private readonly WidgetContext _ctx;
    private readonly TextBlock _value;

    public ClickerWidget(double iconSize, double width, WidgetContext ctx) : base(WidgetKind.Clicker, iconSize, width)
    {
        _ctx = ctx;
        var ring = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = iconSize * 0.82, Height = iconSize * 0.82, StrokeThickness = 1, Stroke = Palette.Brush(Palette.Hairline) };
        _value = Text(F(0.34), true);
        _value.FontFeatures();
        Root.Children.Add(ring);
        Root.Children.Add(_value);
    }

    private int Step => Math.Clamp(_ctx.Store.Data.ClickerStep, 1, 100);

    public override string Tooltip => L.F("Counter: {0}", _ctx.Store.Data.ClickerCount) + "\n" + L.F("Click: +{0} · Right-click: −, reset", Step);

    public override void Update(WidgetData d)
    {
        int n = _ctx.Store.Data.ClickerCount;
        _value.Text = Math.Abs(n) >= 10000 ? Compact.Number(n) : n.ToString();
        _value.FontSize = F(Math.Abs(n) >= 1000 ? 0.26 : 0.34);
    }

    public override void OnClick(FrameworkElement anchor, global::Windows.Foundation.Point at)
    {
        _ctx.Store.Update(x => x.ClickerCount = (int)Math.Clamp((long)x.ClickerCount + Step, -9_999_999, 9_999_999));
        _ctx.Refresh();
    }

    public override void OnWheel(int delta)
    {
        int dir = delta > 0 ? 1 : -1;
        _ctx.Store.Update(x => x.ClickerCount = (int)Math.Clamp((long)x.ClickerCount + dir * Step, -9_999_999, 9_999_999));
        _ctx.Refresh();
    }

    public override void AddMenuItems(MenuFlyout menu)
    {
        menu.Items.Add(Item(L.F("−{0}", Step), "", () => { _ctx.Store.Update(x => x.ClickerCount -= Step); _ctx.Refresh(); }));
        menu.Items.Add(Item(L.T("Reset to zero"), "", () => { _ctx.Store.Update(x => x.ClickerCount = 0); _ctx.Refresh(); }));
        var step = new MenuFlyoutSubItem { Text = L.T("Step") };
        foreach (int s in new[] { 1, 2, 5, 10, 100 })
        {
            int v = s;
            step.Items.Add(new RadioMenuFlyoutItem { Text = "+" + v, GroupName = "cstep", IsChecked = Step == v }.With(i => i.Click += (_, _) => { _ctx.Store.Update(x => x.ClickerStep = v); _ctx.Refresh(); }));
        }
        menu.Items.Add(step);
    }
}

/// <summary>Todoist: nº de tarefas de hoje + a próxima; painel marca como feita e adiciona rápido. Token criptografado no PC.</summary>
internal sealed class TodoistWidget : WidgetView
{
    private const string SecretId = "todoist";
    private readonly WidgetContext _ctx;
    private readonly TextBlock _count, _next;
    private static IReadOnlyList<TodoistTask> s_tasks = [];
    private static DateTime s_loaded = DateTime.MinValue;
    private static bool s_loading, s_failed;

    public TodoistWidget(double iconSize, double width, WidgetContext ctx) : base(WidgetKind.Todoist, iconSize, width)
    {
        _ctx = ctx;
        _count = Text(F(0.34), true);
        _count.FontFeatures();
        _next = Text(F(0.2), false, 0.7);
        _next.MaxWidth = width - 6;
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        sp.Children.Add(_count);
        sp.Children.Add(_next);
        Root.Children.Add(sp);
    }

    private bool HasToken => _ctx.Secrets.Has(SecretId);

    public override string Tooltip => !_ctx.Net.Allowed ? L.T("Todoist: turn on “Allow internet widgets” in settings")
        : !HasToken ? L.T("Todoist: click to connect")
        : s_failed ? L.T("Todoist: could not load the tasks (check the token)")
        : s_tasks.Count == 0 ? L.T("Todoist: nothing for today")
        : L.F("Todoist: {0} tasks for today", s_tasks.Count) + "\n" + string.Join("\n", s_tasks.Take(5).Select(t => "○ " + t.Content));

    public override void Update(WidgetData d)
    {
        if (_ctx.Net.Allowed && HasToken && !s_loading && DateTime.UtcNow - s_loaded > TimeSpan.FromMinutes(5)) _ = LoadAsync();
        _count.Text = !_ctx.Net.Allowed ? "off" : !HasToken ? "+" : s_failed ? "!" : s_tasks.Count.ToString();
        _next.Text = !HasToken ? "Todoist" : s_tasks.FirstOrDefault()?.Content ?? L.T("All done");
    }

    private IEnumerable<KeyValuePair<string, string>> Auth() => [new("Authorization", "Bearer " + (_ctx.Secrets.Get(SecretId) ?? ""))];

    private async Task LoadAsync()
    {
        s_loading = true;
        try
        {
            string filter = _ctx.Store.Data.TodoistFilter is { Length: > 0 and <= 200 } f ? f : TodoistRules.DefaultFilter;
            var json = await _ctx.Net.GetStringAsync(TodoistRules.FilterUrl + Uri.EscapeDataString(filter), Auth());
            s_failed = json is null;
            if (json != null) s_tasks = TodoistRules.ParseTasks(json);
            s_loaded = DateTime.UtcNow;
        }
        finally
        {
            s_loading = false;
            _ctx.UI.TryEnqueue(() => _ctx.Refresh());
        }
    }

    public override void OnClick(FrameworkElement anchor, global::Windows.Foundation.Point at)
    {
        var p = new StackPanel { Spacing = 8, Padding = new Thickness(4), Width = 340 };
        p.Children.Add(new TextBlock { Text = "Todoist", FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        if (!_ctx.Net.Allowed) p.Children.Add(new TextBlock { Text = L.T("Turn on “Allow internet widgets” in settings to fetch the tasks."), TextWrapping = TextWrapping.Wrap, Opacity = 0.75 });
        var list = new StackPanel { Spacing = 4 };
        void Render()
        {
            list.Children.Clear();
            foreach (var t in s_tasks.Take(15))
            {
                var task = t;
                var cb = new CheckBox { Content = new TextBlock { Text = task.Content, TextWrapping = TextWrapping.Wrap, MaxWidth = 280 } };
                cb.Checked += async (_, _) =>
                {
                    cb.IsEnabled = false;
                    if (TodoistRules.IsSafeId(task.Id) && await _ctx.Net.PostJsonAsync(TodoistRules.CloseUrl(task.Id), "{}", Auth()) is not null)
                    {
                        s_tasks = s_tasks.Where(x => x.Id != task.Id).ToList();
                        Render();
                        _ctx.Refresh();
                    }
                    else { cb.IsChecked = false; cb.IsEnabled = true; }
                };
                list.Children.Add(cb);
            }
            if (HasToken && s_tasks.Count == 0) list.Children.Add(new TextBlock { Text = s_failed ? L.T("Could not load the tasks (check the token).") : L.T("Nothing for today."), Opacity = 0.7 });
        }
        if (HasToken)
        {
            Render();
            p.Children.Add(new ScrollViewer { Content = list, MaxHeight = 320 });
            var quick = new TextBox { PlaceholderText = L.T("Quick add (e.g. Call Ana tomorrow 5pm #Work)"), MaxLength = 300 };
            async Task Add()
            {
                string text = quick.Text.Trim();
                if (text.Length == 0) return;
                quick.IsEnabled = false;
                bool ok = await _ctx.Net.PostJsonAsync(TodoistRules.QuickAddUrl, TodoistRules.QuickAddBody(text), Auth()) is not null;
                quick.IsEnabled = true;
                if (ok) { quick.Text = ""; s_loaded = DateTime.MinValue; await LoadAsync(); Render(); }
            }
            quick.KeyDown += (_, e) => { if (e.Key == global::Windows.System.VirtualKey.Enter) { e.Handled = true; _ = Add(); } };
            p.Children.Add(quick);
            var filter = new TextBox { Header = L.T("Filter"), Text = _ctx.Store.Data.TodoistFilter, MaxLength = 200 };
            filter.LostFocus += (_, _) => { _ctx.Store.Update(x => x.TodoistFilter = filter.Text.Trim().Length > 0 ? filter.Text.Trim() : TodoistRules.DefaultFilter); s_loaded = DateTime.MinValue; };
            p.Children.Add(filter);
        }
        var token = new PasswordBox { Header = HasToken ? L.T("Replace token (saved encrypted)") : L.T("API token (todoist.com › Settings › Integrations › Developer)") };
        var save = new Button { Content = HasToken ? L.T("Save") : L.T("Connect") };
        save.Click += (_, _) =>
        {
            _ctx.Secrets.Set(SecretId, token.Password.Trim().Length > 0 ? token.Password.Trim() : null);
            token.Password = "";
            s_loaded = DateTime.MinValue; s_tasks = []; s_failed = false;
            _ctx.Refresh();
        };
        p.Children.Add(token);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(save);
        if (HasToken)
        {
            var off = new Button { Content = L.T("Disconnect") };
            off.Click += (_, _) => { _ctx.Secrets.Set(SecretId, null); s_tasks = []; _ctx.Refresh(); };
            row.Children.Add(off);
        }
        p.Children.Add(row);
        WidgetActions.ShowFlyout(new ScrollViewer { Content = p, MaxHeight = 560 }, anchor, at);
    }
}

/// <summary>Home Assistant: até 6 entidades com estado e liga/desliga (trancas e portões pedem confirmação).</summary>
internal sealed class HomeAssistantWidget(double iconSize, double width, WidgetContext ctx) : PanelWidget(WidgetKind.HomeAssistant, iconSize, width, "")
{
    private const string SecretId = "ha";
    public const int MaxEntities = 6;
    private static readonly Dictionary<string, HaEntity> s_states = new();
    private static DateTime s_loaded = DateTime.MinValue;
    private static bool s_loading;
    private static string s_error = "";

    private string BaseUrl => ctx.Store.Data.HaUrl;
    private string? Token => ctx.Secrets.Get(SecretId);
    private bool Configured => BaseUrl.Length > 0 && Token is { Length: > 0 };

    public override string Tooltip => !ctx.Net.Allowed ? L.T("Home Assistant: turn on “Allow internet widgets” in settings")
        : !Configured ? L.T("Home Assistant: click to connect")
        : s_error.Length > 0 ? "Home Assistant: " + s_error
        : "Home Assistant\n" + string.Join("\n", ctx.Store.Data.HaEntities.Select(id => s_states.TryGetValue(id, out var e) ? $"{e.Name}: {e.State}" : id));

    public override void Update(WidgetData d)
    {
        if (ctx.Net.Allowed && Configured && !s_loading && DateTime.UtcNow - s_loaded > TimeSpan.FromSeconds(30)) _ = LoadAsync();
        int on = ctx.Store.Data.HaEntities.Count(id => s_states.TryGetValue(id, out var e) && HomeAssistantRules.IsOn(e));
        SetBadge(on > 0 ? on.ToString() : null);
    }

    private async Task LoadAsync()
    {
        s_loading = true;
        try
        {
            string token = Token ?? "";
            bool any = false;
            foreach (var id in ctx.Store.Data.HaEntities.Take(MaxEntities).ToList())
            {
                if (!HomeAssistantRules.IsEntityId(id)) continue;
                var json = await ctx.Net.HomeAsync(BaseUrl, "/api/states/" + id, token);
                if (json != null && HomeAssistantRules.ParseState(json) is { } e) { s_states[id] = e; any = true; }
            }
            s_error = any || ctx.Store.Data.HaEntities.Count == 0 ? "" : L.T("could not reach the server (check the address and token)");
            s_loaded = DateTime.UtcNow;
        }
        finally
        {
            s_loading = false;
            ctx.UI.TryEnqueue(() => ctx.Refresh());
        }
    }

    protected override FrameworkElement BuildPanel()
    {
        var p = Panel("Home Assistant", 340);
        var list = new StackPanel { Spacing = 6 };
        void Render()
        {
            list.Children.Clear();
            foreach (var id in ctx.Store.Data.HaEntities.ToList())
            {
                string entityId = id;
                s_states.TryGetValue(entityId, out var e);
                var g = new Grid { ColumnSpacing = 8 };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                name.Children.Add(new TextBlock { Text = e?.Name ?? entityId, TextTrimming = TextTrimming.CharacterEllipsis });
                name.Children.Add(new TextBlock { Text = e?.State ?? "…", FontSize = 11, Opacity = 0.6 });
                g.Children.Add(name);
                if (e != null && HomeAssistantRules.CanToggle(e.Domain))
                {
                    var act = new Button { Content = e.Domain is "scene" or "script" ? L.T("Run") : HomeAssistantRules.IsOn(e) ? L.T("Turn off") : L.T("Turn on") };
                    if (e.Domain == "lock") act.Content = e.State == "locked" ? L.T("Unlock") : L.T("Lock");
                    if (e.Domain == "cover") act.Content = e.State is "open" or "opening" ? L.T("Close") : L.T("Open");
                    bool armed = false;
                    act.Click += async (_, _) =>
                    {
                        if (HomeAssistantRules.NeedsConfirmation(e.Domain) && !armed) { armed = true; act.Content = L.T("Confirm"); return; }
                        act.IsEnabled = false;
                        string body = System.Text.Json.JsonSerializer.Serialize(new { entity_id = entityId });
                        await ctx.Net.HomeAsync(BaseUrl, "/api/services/" + HomeAssistantRules.Service(e), Token ?? "", body);
                        await Task.Delay(400);
                        s_loaded = DateTime.MinValue;
                        await LoadAsync();
                        Render();
                    };
                    Grid.SetColumn(act, 1);
                    g.Children.Add(act);
                }
                var del = new Button { Content = new FontIcon { Glyph = "", FontSize = 12 }, Padding = new Thickness(6) };
                del.Click += (_, _) => { ctx.Store.Update(x => x.HaEntities.Remove(entityId)); s_states.Remove(entityId); Render(); ctx.Refresh(); };
                Grid.SetColumn(del, 2);
                g.Children.Add(del);
                list.Children.Add(g);
            }
            if (ctx.Store.Data.HaEntities.Count == 0) list.Children.Add(Hint(L.T("Add an entity id, e.g. light.living_room, switch.coffee, lock.front_door, scene.movie.")));
        }
        Render();
        p.Children.Add(list);

        var entity = new TextBox { PlaceholderText = "light.living_room", MaxLength = 100, MinWidth = 220 };
        var addMsg = Hint("");
        p.Children.Add(Row(entity, Btn(L.T("Add"), () =>
        {
            string id = entity.Text.Trim().ToLowerInvariant();
            if (!HomeAssistantRules.IsEntityId(id)) { addMsg.Text = L.T("Invalid entity id (e.g. light.kitchen)."); return; }
            if (ctx.Store.Data.HaEntities.Count >= MaxEntities || ctx.Store.Data.HaEntities.Contains(id)) return;
            ctx.Store.Update(x => x.HaEntities.Add(id));
            entity.Text = ""; addMsg.Text = "";
            s_loaded = DateTime.MinValue;
            Render();
            ctx.Refresh();
        })));
        p.Children.Add(addMsg);

        var url = new TextBox { Header = L.T("Server address"), Text = BaseUrl, PlaceholderText = "http://homeassistant.local:8123", MaxLength = 200 };
        var token = new PasswordBox { Header = Token is null ? L.T("Long-lived access token (Profile › Security)") : L.T("Replace token (saved encrypted)") };
        var msg = Hint(L.T("http is accepted only on your home network (private IP, .local, .lan). Anywhere else use https."));
        p.Children.Add(url);
        p.Children.Add(token);
        p.Children.Add(Btn(L.T("Save"), () =>
        {
            string u = url.Text.Trim().TrimEnd('/');
            if (u.Length > 0 && !HomeAssistantRules.IsAllowedBase(u, out _)) { msg.Text = L.T("Use https, or http on your home network only (e.g. http://192.168.1.10:8123)."); return; }
            ctx.Store.Update(x => x.HaUrl = u);
            if (token.Password.Trim().Length > 0) ctx.Secrets.Set(SecretId, token.Password.Trim());
            token.Password = "";
            msg.Text = L.T("Saved.");
            s_loaded = DateTime.MinValue; s_states.Clear(); s_error = "";
            ctx.Refresh();
        }));
        p.Children.Add(msg);
        return new ScrollViewer { Content = p, MaxHeight = 560 };
    }
}
