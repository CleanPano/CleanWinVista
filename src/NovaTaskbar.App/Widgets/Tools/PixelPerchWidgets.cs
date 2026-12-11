using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using NovaTaskbar.App.Services;
using NovaTaskbar.App.Services.PixelPerch;
using NovaTaskbar.Core.Localization;
using NovaTaskbar.Core.Tools;
using NovaTaskbar.Core.Widgets;
using NovaTaskbar.Windows.SystemInfo;
using Windows.ApplicationModel.DataTransfer;

namespace NovaTaskbar.App.Widgets;

// ============================================================================================================
// Ideias do PixelPerch (github.com/Rover1218/PixelPerch, MIT) — só as ideias; desenho e código próprios, no visual
// monocromático do Dock: histórico da área de transferência, tempo de tela, gerenciador de tarefas, conversor de
// arquivos e papéis de parede.
// ============================================================================================================

/// <summary>Histórico da área de transferência: texto, imagens e arquivos; fixar, buscar, arrastar para fora.</summary>
internal sealed class ClipboardWidget : PanelWidget
{
    public ClipboardWidget(double iconSize, double width) : base(WidgetKind.Clipboard, iconSize, width, Glyphs.Clipboard) { }

    private static ClipboardHistory? H => ClipboardHistory.Instance;

    public override string Tooltip => L.F("Clipboard · {0} items", H?.Items.Count ?? 0) + "\n" + L.T("Click: history · Drag an item out to paste it anywhere");

    public override void Update(WidgetData d) { }

    protected override FrameworkElement BuildPanel()
    {
        var p = Panel(L.T("Clipboard"), 380);
        if (H is null) { p.Children.Add(Hint(L.T("Loading…"))); return p; }
        var box = new TextBox { PlaceholderText = L.T("Search what you copied…") };
        var list = new StackPanel { Spacing = 4 };
        void Fill()
        {
            list.Children.Clear();
            var items = ClipboardRules.View(H!.Items, box.Text).Take(80).ToList();
            if (items.Count == 0)
                list.Children.Add(Hint(H.Items.Count == 0
                    ? L.T("Copy text, a picture or files (Ctrl+C) and they show up here. Click an item to copy it again, or drag it out.")
                    : L.T("Nothing matches.")));
            foreach (var item in items) list.Children.Add(Row(item, Fill));
        }
        box.TextChanged += (_, _) => Fill();
        box.Loaded += (_, _) => box.Focus(FocusState.Programmatic);
        p.Children.Add(box);
        p.Children.Add(Scroll(list, 380));
        p.Children.Add(Row(
            Btn(L.T("Clear (keeps pinned)"), () => { H?.Clear(); Fill(); }, ""),
            Btn(L.T("Clipboard settings"), () => WidgetActions.OpenSettings("ms-settings:clipboard"), "")));
        p.Children.Add(Hint(L.T("Copies from password managers are never kept. History is encrypted for your Windows account.")));
        Fill();
        return p;
    }

    private static FrameworkElement Row(ClipItem item, Action refresh)
    {
        var g = new Grid { ColumnSpacing = 6, Padding = new Thickness(6, 4, 4, 4), CornerRadius = new CornerRadius(6), Background = Palette.Brush(Palette.Mix(Palette.Foreground, 0.06)) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        FrameworkElement content;
        if (item.Kind == ClipKind.Image)
        {
            var img = new Image { MaxHeight = 90, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
            _ = LoadAsync(img, item);
            content = img;
        }
        else
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            if (item.Kind == ClipKind.Files) sp.Children.Add(new FontIcon { Glyph = "", FontSize = 13, Opacity = 0.7 });
            sp.Children.Add(new TextBlock { Text = ClipboardRules.Preview(item), TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2, TextWrapping = TextWrapping.Wrap, MaxWidth = 270 });
            content = sp;
        }
        if (item.Pinned) ToolTipService.SetToolTip(g, L.T("Pinned"));
        g.Children.Add(content);

        var pin = IconBtn(item.Pinned ? "" : "", item.Pinned ? L.T("Unpin") : L.T("Pin"), () => { ClipboardHistory.Instance?.TogglePin(item); refresh(); });
        Grid.SetColumn(pin, 1);
        g.Children.Add(pin);
        var del = IconBtn("", L.T("Delete"), () => { ClipboardHistory.Instance?.Remove(item); refresh(); });
        Grid.SetColumn(del, 2);
        g.Children.Add(del);

        content.Tapped += async (_, _) => { if (ClipboardHistory.Instance is { } h) await h.CopyAsync(item); refresh(); };
        // Arrastar para fora: qualquer app/pasta recebe o texto, a imagem ou os arquivos.
        g.CanDrag = true;
        g.DragStarting += async (_, e) =>
        {
            var deferral = e.GetDeferral();
            try
            {
                if (ClipboardHistory.Instance is { } h && await h.PackageAsync(item) is { } pkg)
                {
                    var view = pkg.GetView();
                    if (view.Contains(StandardDataFormats.Text)) e.Data.SetText(await view.GetTextAsync());
                    if (view.Contains(StandardDataFormats.Bitmap)) e.Data.SetBitmap(await view.GetBitmapAsync());
                    if (view.Contains(StandardDataFormats.StorageItems)) e.Data.SetStorageItems(await view.GetStorageItemsAsync());
                    e.Data.RequestedOperation = DataPackageOperation.Copy;
                }
                else e.Cancel = true;
            }
            finally { deferral.Complete(); }
        };
        return g;
    }

    private static async Task LoadAsync(Image img, ClipItem item)
    {
        var bytes = ClipboardHistory.Instance?.ImageBytes(item);
        if (bytes is null) return;
        try
        {
            var bmp = new BitmapImage { DecodePixelHeight = 180 };
            using var ms = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
            await ms.WriteAsync(bytes.AsBuffer());
            ms.Seek(0);
            await bmp.SetSourceAsync(ms);
            img.Source = bmp;
        }
        catch (Exception) { }
    }

    internal static Button IconBtn(string glyph, string tip, Action click)
    {
        var b = new Button { Content = new FontIcon { Glyph = glyph, FontSize = 12 }, Padding = new Thickness(6), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(b, tip);
        b.Click += (_, _) => click();
        return b;
    }
}

/// <summary>Tempo de tela: hoje e últimos 7 dias, por app (frente × segundo plano).</summary>
internal sealed class ScreenTimeWidget(double iconSize, double width) : PanelWidget(WidgetKind.ScreenTime, iconSize, width, "", withRing: true)
{
    private static ScreenTimeData? D => ScreenTimeTracker.Instance?.Data;

    private double TodaySeconds => D is { } d ? ScreenTimeRules.Daily(d, DateOnly.FromDateTime(DateTime.Now), 1)[0].Front : 0;

    public override string Tooltip => L.F("Screen time today: {0}", ScreenTimeRules.Format(TodaySeconds));

    // Anel: fração de 8 h de tela hoje.
    public override void Update(WidgetData d) => SetRing(Math.Min(1, TodaySeconds / (8 * 3600)), Palette.Ink);

    protected override FrameworkElement BuildPanel()
    {
        var p = Panel(L.T("Screen time"), 360);
        if (D is not { } data) { p.Children.Add(Hint(L.T("Loading…"))); return p; }
        var today = DateOnly.FromDateTime(DateTime.Now);
        var content = new StackPanel { Spacing = 6 };
        int days = 1;
        var seg = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var bToday = new ToggleButton { Content = L.T("Today"), IsChecked = true };
        var bWeek = new ToggleButton { Content = L.T("7 days") };
        seg.Children.Add(bToday);
        seg.Children.Add(bWeek);

        void Fill()
        {
            content.Children.Clear();
            var rows = ScreenTimeRules.Top(data, today, days);
            double total = rows.Sum(r => r.Front);
            content.Children.Add(new TextBlock { Text = ScreenTimeRules.Format(total), FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            // Barras dos 7 dias (o de hoje mais forte).
            var daily = ScreenTimeRules.Daily(data, today, 7);
            double max = Math.Max(1, daily.Max(x => x.Front));
            var bars = new Grid { Height = 54, ColumnSpacing = 6 };
            for (int i = 0; i < daily.Count; i++)
            {
                bars.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var col = new Grid();
                col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                col.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var r = new Rectangle { RadiusX = 2, RadiusY = 2, VerticalAlignment = VerticalAlignment.Bottom, Height = Math.Max(2, 38 * daily[i].Front / max), Fill = Palette.Brush(i == daily.Count - 1 ? Palette.Ink : Palette.Mix(Palette.Ink, 0.45)) };
                var t = new TextBlock { Text = daily[i].Day.ToString("ddd", L.Culture)[..1].ToUpper(L.Culture), FontSize = 10, Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Center };
                Grid.SetRow(t, 1);
                col.Children.Add(r);
                col.Children.Add(t);
                ToolTipService.SetToolTip(col, $"{daily[i].Day.ToString("D", L.Culture)}: {ScreenTimeRules.Format(daily[i].Front)}");
                Grid.SetColumn(col, i);
                bars.Children.Add(col);
            }
            content.Children.Add(bars);
            if (rows.Count == 0) content.Children.Add(Hint(L.T("Nothing counted yet. Time is counted while you use the PC.")));
            double top = Math.Max(1, rows.Count > 0 ? rows[0].Front : 1);
            foreach (var row in rows.Take(12))
            {
                var g = new Grid { ColumnSpacing = 8 };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var name = new StackPanel { Spacing = 2 };
                name.Children.Add(new TextBlock { Text = row.App, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13 });
                name.Children.Add(new Rectangle { Height = 3, RadiusX = 1.5, RadiusY = 1.5, HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(2, 220 * row.Front / top), Fill = Palette.Brush(Palette.Ink) });
                var t = new TextBlock { Text = ScreenTimeRules.Format(row.Front) + (row.Back >= 60 ? "\n" + L.F("{0} in background", ScreenTimeRules.Format(row.Back)) : ""), FontSize = 12, Opacity = 0.75, TextAlignment = TextAlignment.Right };
                Grid.SetColumn(t, 1);
                g.Children.Add(name);
                g.Children.Add(t);
                content.Children.Add(g);
            }
        }
        bToday.Click += (_, _) => { days = 1; bToday.IsChecked = true; bWeek.IsChecked = false; Fill(); };
        bWeek.Click += (_, _) => { days = 7; bWeek.IsChecked = true; bToday.IsChecked = false; Fill(); };
        p.Children.Add(seg);
        p.Children.Add(Scroll(content, 420));
        p.Children.Add(Row(Btn(L.T("Delete what was counted"), () => { ScreenTimeTracker.Instance?.Clear(); OpenPanel?.Hide(); }, "")));
        p.Children.Add(Hint(L.T("Only app names and minutes, kept for 14 days on this PC. “Background” is time an app ran behind another one while you were at the PC.")));
        Fill();
        return p;
    }
}

/// <summary>Gerenciador de tarefas: apps agrupados por programa, CPU e memória, com ✕ para encerrar.</summary>
internal sealed class TaskManagerWidget(double iconSize, double width) : PanelWidget(WidgetKind.TaskManager, iconSize, width, "")
{
    public override string Tooltip => L.T("Task manager") + "\n" + L.T("Click: what your PC is doing, and ✕ to end an app");
    public override void Update(WidgetData d) { }
    protected override FrameworkElement BuildPanel() => TaskList.Build(() => OpenPanel?.IsOpen == true);
}

/// <summary>Lista de processos (usada pelo widget e pelo painel do Sistema). Atualiza a cada 2 s enquanto aberta.</summary>
internal static class TaskList
{
    private static readonly ProcessSampler Sampler = new();

    public static FrameworkElement Build(Func<bool>? isOpen = null)
    {
        var p = new StackPanel { Spacing = 6, Padding = new Thickness(4), Width = 380 };
        p.Children.Add(new TextBlock { Text = L.T("Task manager"), FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var sortCpu = true;
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var byCpu = new ToggleButton { Content = "CPU", IsChecked = true };
        var byRam = new ToggleButton { Content = L.T("Memory") };
        header.Children.Add(byCpu);
        header.Children.Add(byRam);
        p.Children.Add(header);
        var list = new StackPanel { Spacing = 2 };
        p.Children.Add(new ScrollViewer { Content = list, MaxHeight = 400, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var tm = new HyperlinkButton { Content = L.T("Open Windows Task Manager"), Padding = new Thickness(0) };
        tm.Click += (_, _) => WidgetActions.Open(System.IO.Path.Combine(Environment.SystemDirectory, "Taskmgr.exe"));
        p.Children.Add(tm);

        void Fill()
        {
            var rows = ProcessSampler.Group(Sampler.Sample());
            rows = (sortCpu ? rows.OrderByDescending(r => r.Cpu).ThenByDescending(r => r.Memory) : rows.OrderByDescending(r => r.Memory)).Take(25).ToList();
            list.Children.Clear();
            foreach (var r in rows)
            {
                var g = new Grid { ColumnSpacing = 8, Padding = new Thickness(2) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                string title = r.Count > 1 ? $"{r.Name} ({r.Count})" : r.Name;
                var name = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
                if (r.Title.Length > 0) ToolTipService.SetToolTip(name, r.Title);
                var cpu = new TextBlock { Text = $"{r.Cpu:0.0}%", FontSize = 12, Opacity = 0.8, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                var mem = new TextBlock { Text = $"{r.Memory / 1048576.0:0} MB", FontSize = 12, Opacity = 0.8, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(cpu, 1);
                Grid.SetColumn(mem, 2);
                g.Children.Add(name);
                g.Children.Add(cpu);
                g.Children.Add(mem);
                if (ProcessSampler.CanEnd(r.Name, r.Pids[0]))
                {
                    var pids = r.Pids;
                    string n = r.Name;
                    var end = ClipboardWidget.IconBtn("", L.F("End {0}", n), () => { });
                    end.Click += async (_, _) =>
                    {
                        // Confirmação no próprio botão: o 1º clique arma, o 2º encerra.
                        if (end.Tag is not true) { end.Tag = true; end.Content = new TextBlock { Text = L.T("End?"), FontSize = 11 }; return; }
                        await ProcessSampler.EndAsync(pids);
                        Fill();
                    };
                    Grid.SetColumn(end, 3);
                    g.Children.Add(end);
                }
                list.Children.Add(g);
            }
        }
        byCpu.Click += (_, _) => { sortCpu = true; byCpu.IsChecked = true; byRam.IsChecked = false; Fill(); };
        byRam.Click += (_, _) => { sortCpu = false; byRam.IsChecked = true; byCpu.IsChecked = false; Fill(); };
        Sampler.Sample(); // 1ª leitura (base da CPU)
        Fill();
        var timer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(2);
        timer.Tick += (_, _) =>
        {
            if (p.XamlRoot is null || (isOpen != null && !isOpen())) { timer.Stop(); return; }
            Fill();
        };
        p.Loaded += (_, _) => timer.Start();
        p.Unloaded += (_, _) => timer.Stop();
        return p;
    }
}

/// <summary>Converter arquivos: soltar no ícone ou escolher; o arquivo novo vai para o lado do original.</summary>
internal sealed class FileConvertWidget(double iconSize, double width) : PanelWidget(WidgetKind.FileConvert, iconSize, width, Glyphs.Convert)
{
    private List<string> _files = new();
    private bool _busy;

    public override string Tooltip => _busy ? L.T("Converting…") : L.T("Convert files") + "\n" + L.T("Drop files here, or click to choose");
    public override void Update(WidgetData d) => SetBadge(_busy ? "…" : null);
    public override bool AcceptsDrops => true;

    public override bool AcceptDrop(IReadOnlyList<string> paths)
    {
        var ok = paths.Where(p => System.IO.Path.IsPathFullyQualified(p) && File.Exists(p)).Take(100).ToList();
        if (ok.Count == 0) return false;
        _files = ok;
        if (Root.XamlRoot != null) OnClick(Root, new global::Windows.Foundation.Point(Width / 2, 0));
        return true;
    }

    protected override FrameworkElement BuildPanel()
    {
        var p = Panel(L.T("Convert files"), 380);
        var files = new StackPanel { Spacing = 2 };
        var targets = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 88, ItemHeight = 36 };
        var status = Hint("");
        void Fill()
        {
            files.Children.Clear();
            targets.Children.Clear();
            foreach (var f in _files.Take(6)) files.Children.Add(new TextBlock { Text = System.IO.Path.GetFileName(f), TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13 });
            if (_files.Count > 6) files.Children.Add(Hint(L.F("+{0} more", _files.Count - 6)));
            if (_files.Count == 0) { status.Text = L.T("Drop files on the icon, or choose them. Pictures, sound, video and PDF pages need nothing installed."); return; }
            var list = ConvertRules.CommonTargets(_files);
            if (list.Count == 0) { status.Text = L.T("These files can't be converted together. Choose files of one kind."); return; }
            status.Text = L.T("Convert into:");
            foreach (var t in list)
            {
                string target = t;
                var b = new Button { Content = Label(t), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 4, 4) };
                b.Click += async (_, _) =>
                {
                    if (_busy) return;
                    _busy = true;
                    var progress = new Progress<string>(name => status.Text = L.F("Converting {0}…", name));
                    var r = await FileConverter.ConvertAsync(_files, target, progress);
                    _busy = false;
                    status.Text = (r.Outputs.Count > 0 ? L.F("Done: {0} new file(s) next to the originals.", r.Outputs.Count) : L.T("Nothing was converted."))
                        + (r.Failed.Count > 0 ? "\n" + L.F("{0} file(s) could not be converted (password, damaged or unsupported).", r.Failed.Count) : "")
                        + (r.Note is null ? "" : "\n" + r.Note);
                    if (r.Outputs.Count > 0) WidgetActions.Reveal(r.Outputs[0]);
                };
                targets.Children.Add(b);
            }
        }
        var choose = Btn(L.T("Choose files…"), async () =>
        {
            var picker = new global::Windows.Storage.Pickers.FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WidgetActions.HostWindow);
            picker.FileTypeFilter.Add("*");
            var picked = await picker.PickMultipleFilesAsync();
            if (picked is { Count: > 0 }) { _files = picked.Select(f => f.Path).Where(File.Exists).ToList(); Fill(); }
        }, "");
        p.Children.Add(choose);
        p.Children.Add(files);
        p.Children.Add(status);
        p.Children.Add(targets);
        p.Children.Add(Hint(L.T("The original is never changed or overwritten. Everything happens on this PC.")));
        Fill();
        return p;
    }

    private static string Label(string t) => t switch
    {
        "pdf-all" => L.T("One PDF"),
        "mp4-small" => L.T("Smaller MP4"),
        "m4a" => "M4A",
        "png" => "PNG",
        _ => t.ToUpperInvariant(),
    };
}

/// <summary>Papéis de parede: seções (Calmo, Natureza, Espaço…), "Aleatório" e "um novo por dia".</summary>
internal sealed class WallpapersWidget(double iconSize, double width, WidgetContext ctx) : PanelWidget(WidgetKind.Wallpapers, iconSize, width, "")
{
    private static Wallpapers? s_service;
    private Wallpapers Service => s_service ??= new Wallpapers(ctx.Net, new AppPaths(), ctx.Log);

    public override string Tooltip => L.T("Wallpapers") + "\n" + L.T("Click: pick a new desktop picture");
    public override void Update(WidgetData d) { }

    private static (int W, int H) Screen()
    {
        var area = Microsoft.UI.Windowing.DisplayArea.Primary;
        return (Math.Max(1280, area.OuterBounds.Width), Math.Max(720, area.OuterBounds.Height));
    }

    protected override FrameworkElement BuildPanel()
    {
        var p = Panel(L.T("Wallpapers"), 460);
        if (!ctx.Net.Allowed)
        {
            p.Children.Add(Hint(L.T("Turn on “Allow internet widgets” in Settings to browse wallpapers.")));
            return p;
        }
        var sections = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemHeight = 34, ItemWidth = 110 };
        var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 146, ItemHeight = 92 };
        var status = Hint("");
        var (sw, sh) = Screen();

        async Task Load(Wallpapers.Section s)
        {
            ctx.Store.Update(d => d.WallpaperSection = s.Id);
            grid.Children.Clear();
            status.Text = L.T("Loading…");
            var picks = await Service.BrowseAsync(s, sw, sh);
            status.Text = picks.Count == 0 ? L.T("Could not load pictures right now.") : L.T("Click a picture to use it. It is cut to your screen.");
            foreach (var pick in picks)
            {
                var img = new Image { Stretch = Stretch.UniformToFill };
                var cell = new Button { Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 6), Width = 140, Height = 86, Content = img, CornerRadius = new CornerRadius(6) };
                var chosen = pick;
                cell.Click += async (_, _) =>
                {
                    status.Text = L.T("Applying…");
                    status.Text = await Service.ApplyAsync(chosen, sw, sh) ? L.T("Wallpaper changed.") : L.T("Could not apply this picture.");
                };
                grid.Children.Add(cell);
                _ = LoadThumb(img, chosen);
            }
        }

        foreach (var s in Wallpapers.Sections)
        {
            var section = s;
            var b = new Button { Content = L.T(s.Name), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 4, 4) };
            b.Click += async (_, _) => await Load(section);
            sections.Children.Add(b);
        }
        var daily = new ToggleSwitch { Header = L.T("A new wallpaper every day (Bing picture of the day)"), IsOn = ctx.Settings.Current.Widgets.DailyWallpaper };
        daily.Toggled += async (_, _) =>
        {
            ctx.Settings.Update(s => s.Widgets.DailyWallpaper = daily.IsOn);
            if (daily.IsOn) await Service.DailyAsync(ctx.Store, sw, sh);
        };
        p.Children.Add(sections);
        p.Children.Add(status);
        p.Children.Add(Scroll(grid, 300));
        p.Children.Add(daily);
        p.Children.Add(Hint(L.T("Pictures come from Wallhaven (general, safe content only), Picsum and Bing. They see only the section you open.")));
        var last = Wallpapers.Sections.FirstOrDefault(x => x.Id == ctx.Store.Data.WallpaperSection);
        _ = Load(last.Id is null ? Wallpapers.Sections[0] : last);
        return p;
    }

    private async Task LoadThumb(Image img, Wallpapers.Pick pick)
    {
        var bytes = await Service.ThumbAsync(pick);
        if (bytes is null) return;
        try
        {
            var bmp = new BitmapImage { DecodePixelWidth = 280 };
            using var ms = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
            await ms.WriteAsync(bytes.AsBuffer());
            ms.Seek(0);
            await bmp.SetSourceAsync(ms);
            img.Source = bmp;
        }
        catch (Exception) { }
    }

    /// <summary>Usado pelo serviço do Dock para o "diário" (sem abrir o painel).</summary>
    internal static Task DailyAsync(WidgetContext ctx)
    {
        s_service ??= new Wallpapers(ctx.Net, new AppPaths(), ctx.Log);
        var (w, h) = Screen();
        return s_service.DailyAsync(ctx.Store, w, h);
    }
}
