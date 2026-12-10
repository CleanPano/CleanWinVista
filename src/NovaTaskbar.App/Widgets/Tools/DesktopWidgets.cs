using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NovaTaskbar.App.Services;
using NovaTaskbar.Core.Localization;
using NovaTaskbar.Core.Widgets;
using NovaTaskbar.Windows.Interop;

namespace NovaTaskbar.App.Widgets;

/// <summary>Lixeira (lote F; ideia do Dash to Dock). Clique abre; menu esvazia (o Windows pede confirmação).</summary>
internal sealed class TrashWidget(double iconSize, double width) : PanelWidget(WidgetKind.Trash, iconSize, width, "")
{
    private DateTime _lastCheck = DateTime.MinValue;
    private long _items;

    public override string Tooltip => _items > 0 ? L.F("Recycle Bin · {0} items", _items) : L.T("Recycle Bin (empty)");

    public override void Update(WidgetData d)
    {
        if ((d.Now - _lastCheck).TotalSeconds < 10) return; // a consulta percorre todas as unidades: no máximo a cada 10 s
        _lastCheck = d.Now;
        _ = Task.Run(() =>
        {
            var info = new NativeMethods.SHQUERYRBINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.SHQUERYRBINFO>() };
            return NativeMethods.SHQueryRecycleBin(null, ref info) == 0 ? info.i64NumItems : -1;
        }).ContinueWith(t =>
        {
            if (t.Result < 0) return;
            _items = t.Result;
            SetBadge(_items > 0 ? (_items > 99 ? "99+" : _items.ToString()) : null);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    public override void OnClick(FrameworkElement anchor, global::Windows.Foundation.Point at) => WidgetActions.Open("shell:RecycleBinFolder");

    protected override FrameworkElement BuildPanel() => Panel(L.T("Recycle Bin"));

    public override void AddMenuItems(MenuFlyout menu)
    {
        menu.Items.Add(Item(L.T("Open Recycle Bin"), "", () => WidgetActions.Open("shell:RecycleBinFolder")));
        if (_items > 0)
            menu.Items.Add(Item(L.T("Empty Recycle Bin…"), "", () =>
            {
                NativeMethods.SHEmptyRecycleBin(WidgetActions.HostWindow, null, 0); // 0 = o Windows confirma e mostra o progresso
                _lastCheck = DateTime.MinValue;
            }));
    }
}

/// <summary>Unidades removíveis (pendrives, cartões). Aparece quando há alguma; painel abre e "remove com segurança".</summary>
internal sealed class DrivesWidget(double iconSize, double width) : PanelWidget(WidgetKind.Drives, iconSize, width, "")
{
    private IReadOnlyList<DriveInfo> _drives = [];

    public override string Tooltip => _drives.Count == 0 ? L.T("No removable drives")
        : string.Join("\n", _drives.Select(Describe));

    public override void Update(WidgetData d)
    {
        _drives = d.RemovableDrives;
        SetBadge(_drives.Count > 1 ? _drives.Count.ToString() : null);
    }

    private static string Describe(DriveInfo di)
    {
        try
        {
            string label = string.IsNullOrWhiteSpace(di.VolumeLabel) ? L.T("Removable drive") : di.VolumeLabel;
            return $"{label} ({di.Name.TrimEnd('\\')}) · " + L.F("{0} free", FormatSize(di.AvailableFreeSpace));
        }
        catch (IOException) { return di.Name; }
        catch (UnauthorizedAccessException) { return di.Name; }
    }

    private static string FormatSize(long bytes)
    {
        string[] u = ["B", "KB", "MB", "GB", "TB"];
        double v = bytes; int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return v.ToString(v >= 100 || i == 0 ? "0" : "0.0", L.Culture) + " " + u[i];
    }

    protected override FrameworkElement BuildPanel()
    {
        var p = Panel(L.T("Removable drives"), 320);
        if (_drives.Count == 0) p.Children.Add(Hint(L.T("No removable drives")));
        foreach (var di in _drives)
        {
            string root = di.Name;
            p.Children.Add(Btn(Describe(di), () => WidgetActions.Open(root), ""));
        }
        p.Children.Add(Btn(L.T("Safely remove hardware…"), () =>
        {
            try { Process.Start(new ProcessStartInfo("rundll32.exe", "shell32.dll,Control_RunDLL hotplug.dll") { UseShellExecute = false }); }
            catch (System.ComponentModel.Win32Exception) { }
        }, ""));
        p.Children.Add(Hint(L.T("Close files on the drive before removing it.")));
        return p;
    }

    /// <summary>Unidades removíveis prontas (chamado pelo host a cada 5 s).</summary>
    public static IReadOnlyList<DriveInfo> Read()
    {
        try { return DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable && d.IsReady).ToList(); }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }
}

/// <summary>Todos os apps: grade com ícones dos atalhos do menu Iniciar e busca (ideia do botão "Mostrar aplicativos" do Dash to Dock).</summary>
internal sealed class AllAppsWidget(double iconSize, double width, WidgetContext ctx) : PanelWidget(WidgetKind.AllApps, iconSize, width, "")
{
    private static IReadOnlyList<(string Name, string Path)>? s_apps;

    public override string Tooltip => L.T("All apps");
    public override void Update(WidgetData d) { }

    protected override FrameworkElement BuildPanel()
    {
        s_apps ??= SearchWidget.StartMenuApps().GroupBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).Select(g => g.First())
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var p = Panel(L.T("All apps"), 520);
        var box = new TextBox { PlaceholderText = L.T("Filter apps…") };
        var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 96, ItemHeight = 92 };
        var tiles = new List<(string Name, FrameworkElement Tile)>();
        foreach (var (name, path) in s_apps)
        {
            string target = path, label = name;
            var img = new Image { Width = 32, Height = 32 };
            var sp = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(img);
            sp.Children.Add(new TextBlock { Text = name, FontSize = 11, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Width = 84 });
            var b = new Button { Content = sp, Width = 92, Height = 88, Padding = new Thickness(2), Background = null, BorderThickness = new Thickness(0) };
            ToolTipService.SetToolTip(b, name);
            b.Click += (_, _) => { ctx.Launcher.Launch(target, label); OpenPanel?.Hide(); };
            grid.Children.Add(b);
            tiles.Add((name, b));
            if (WidgetActions.Icons is { } icons)
            {
                var task = icons.GetPixelsAsync(target, 64);
                _ = task.ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion) img.Source = IconService.ToImageSource(t.Result); },
                    TaskScheduler.FromCurrentSynchronizationContext());
            }
        }
        box.TextChanged += (_, _) =>
        {
            string q = box.Text.Trim();
            foreach (var (name, tile) in tiles)
                tile.Visibility = q.Length == 0 || name.Contains(q, StringComparison.CurrentCultureIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key != global::Windows.System.VirtualKey.Enter) return;
            var first = tiles.FirstOrDefault(t => t.Tile.Visibility == Visibility.Visible);
            if (first.Name != null)
            {
                var app = s_apps.First(a => a.Name == first.Name);
                ctx.Launcher.Launch(app.Path, app.Name);
                OpenPanel?.Hide();
            }
        };
        box.Loaded += (_, _) => box.Focus(FocusState.Programmatic);
        p.Children.Add(box);
        if (s_apps.Count == 0) p.Children.Add(Hint(L.T("No apps found in the Start menu.")));
        p.Children.Add(Scroll(grid, 420));
        return p;
    }
}
