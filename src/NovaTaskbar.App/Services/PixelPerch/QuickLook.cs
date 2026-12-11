using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using NovaTaskbar.App.Widgets;
using NovaTaskbar.Core.Localization;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace NovaTaskbar.App.Services.PixelPerch;

/// <summary>
/// Prévia rápida: Espaço com um arquivo selecionado no Explorador abre uma janela com o conteúdo (imagem, vídeo, som,
/// PDF, texto ou miniatura e detalhes). ← → passam pelos arquivos da pasta; Espaço ou Esc fecham; Enter abre no app padrão.
/// Ideia do PixelPerch (MIT); código próprio, no vidro do Dock.
/// </summary>
internal static class QuickLook
{
    private static PreviewWindow? s_window;
    private static ILogger? s_log;

    public static void Init(ILogger log) => s_log = log;

    // ---------------------------------------------------------------- decisão no gancho do teclado (tem de ser rápida)

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int max);

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public int cbSize, flags;
        public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
        public int l, t, r, b;
    }

    private static string ClassOf(IntPtr h)
    {
        var sb = new StringBuilder(128);
        return GetClassName(h, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    /// <summary>
    /// Espaço numa janela do Explorador com a lista de arquivos em foco (não na barra de endereço, na busca nem
    /// renomeando). Devolve true para engolir o Espaço; a prévia abre logo depois, fora do gancho.
    /// </summary>
    public static bool OnSpace(IntPtr foreground, Microsoft.UI.Dispatching.DispatcherQueue ui)
    {
        if (s_window is not null) return false; // a própria janela trata as teclas
        if (ClassOf(foreground) != "CabinetWClass") return false;
        uint thread = GetWindowThreadProcessId(foreground, out _);
        var gi = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        if (!GetGUIThreadInfo(thread, ref gi) || gi.hwndFocus == IntPtr.Zero) return false;
        if (ClassOf(gi.hwndFocus) != "DirectUIHWND") return false; // lista de arquivos; Edit = renomeando/endereço
        ui.TryEnqueue(() => _ = OpenFromExplorerAsync(foreground));
        return true;
    }

    private static async Task OpenFromExplorerAsync(IntPtr explorer)
    {
        var paths = await Task.Run(() => SelectedIn(explorer));
        if (paths.Count == 0) return;
        Show(paths[0]);
    }

    /// <summary>Itens selecionados na aba ativa da janela do Explorador (Shell.Application, sem bibliotecas de terceiros).</summary>
    private static List<string> SelectedIn(IntPtr hwnd)
    {
        var result = new List<string>();
        try
        {
            var title = new StringBuilder(512);
            GetWindowText(hwnd, title, title.Capacity);
            string t = title.ToString();
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null) return result;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic windows = shell.Windows();
            int count = windows.Count;
            List<string>? fallback = null;
            for (int i = 0; i < count; i++)
            {
                dynamic? w = windows.Item(i);
                if (w is null) continue;
                long h;
                try { h = (long)w.HWND; } catch { continue; }
                if (h != hwnd.ToInt64()) continue;
                var sel = new List<string>();
                foreach (dynamic item in w.Document.SelectedItems()) sel.Add((string)item.Path);
                string name = "";
                try { name = (string)w.LocationName; } catch { }
                // Explorador com abas: várias "janelas" com o mesmo HWND; a ativa é a que dá nome ao título.
                if (name.Length > 0 && t.StartsWith(name, StringComparison.CurrentCultureIgnoreCase)) return sel;
                fallback ??= sel;
            }
            return fallback ?? result;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            s_log?.LogDebug(ex, "Prévia: seleção do Explorador indisponível");
            return result;
        }
    }

    public static void Show(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        if (s_window is null)
        {
            s_window = new PreviewWindow();
            s_window.Closed += (_, _) => s_window = null;
        }
        s_window.Load(path);
        s_window.Activate();
    }

    // ---------------------------------------------------------------- janela

    private sealed class PreviewWindow : Window
    {
        private readonly Grid _root = new();
        private readonly Grid _body = new();
        private readonly TextBlock _name = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _info = new() { FontSize = 12, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center };
        private string _path = "";
        private MediaPlayerElement? _media;

        private static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".ico", ".heic", ".avif", ".jfif" };
        private static readonly HashSet<string> Media = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".m4v", ".mp3", ".wav", ".flac", ".m4a", ".aac", ".ogg", ".wma", ".opus" };
        private static readonly HashSet<string> Text = new(StringComparer.OrdinalIgnoreCase) { ".txt", ".md", ".log", ".json", ".xml", ".csv", ".ini", ".cfg", ".yml", ".yaml", ".cs", ".js", ".ts", ".py", ".ps1", ".cmd", ".bat", ".html", ".css", ".sql", ".toml", ".sh", ".c", ".cpp", ".h", ".java", ".rs", ".go", ".srt" };

        public PreviewWindow()
        {
            Title = "CleanWinVista";
            AppWindow.Resize(new global::Windows.Graphics.SizeInt32(960, 680));
            if (AppWindow.Presenter is OverlappedPresenter op) { op.IsMinimizable = false; op.IsMaximizable = true; }
            try { AppWindow.IsShownInSwitchers = true; } catch (Exception ex) when (ex is NotImplementedException or COMException) { }
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            AppWindow.Move(new global::Windows.Graphics.PointInt32(area.X + (area.Width - 960) / 2, area.Y + (area.Height - 680) / 2));
            ExtendsContentIntoTitleBar = true;

            var header = new Grid { Padding = new Thickness(16, 10, 140, 8), ColumnSpacing = 12 };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var names = new StackPanel { Spacing = 0 };
            names.Children.Add(_name);
            names.Children.Add(_info);
            header.Children.Add(names);
            var open = new Button { Content = L.T("Open"), Padding = new Thickness(12, 4, 12, 5) };
            open.Click += (_, _) => { WidgetActions.Open(_path); Close(); };
            Grid.SetColumn(open, 1);
            header.Children.Add(open);
            var folder = new Button { Content = new FontIcon { Glyph = "", FontSize = 13 }, Padding = new Thickness(8, 5, 8, 5) };
            ToolTipService.SetToolTip(folder, L.T("Show in folder"));
            folder.Click += (_, _) => WidgetActions.Reveal(_path);
            Grid.SetColumn(folder, 2);
            header.Children.Add(folder);
            SetTitleBar(header);

            _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _root.Children.Add(header);
            _body.Margin = new Thickness(12, 0, 12, 12);
            Grid.SetRow(_body, 1);
            _root.Children.Add(_body);
            PanelStyle.ApplyToWindow(this, _root);
            _root.KeyDown += OnKey;
            _root.IsTabStop = true;
            Content = _root;
            Activated += (_, e) => { if (e.WindowActivationState != WindowActivationState.Deactivated) _root.Focus(FocusState.Programmatic); };
            Closed += (_, _) => StopMedia();
        }

        private void OnKey(object sender, KeyRoutedEventArgs e)
        {
            switch (e.Key)
            {
                case global::Windows.System.VirtualKey.Space:
                case global::Windows.System.VirtualKey.Escape:
                    e.Handled = true; Close(); break;
                case global::Windows.System.VirtualKey.Enter:
                    e.Handled = true; WidgetActions.Open(_path); Close(); break;
                case global::Windows.System.VirtualKey.Left:
                case global::Windows.System.VirtualKey.Up:
                    e.Handled = true; Step(-1); break;
                case global::Windows.System.VirtualKey.Right:
                case global::Windows.System.VirtualKey.Down:
                    e.Handled = true; Step(1); break;
            }
        }

        private void Step(int dir)
        {
            string? dir0 = Path.GetDirectoryName(_path);
            if (dir0 is null) return;
            try
            {
                var all = Directory.EnumerateFileSystemEntries(dir0)
                    .Where(p => (File.GetAttributes(p) & (System.IO.FileAttributes.Hidden | System.IO.FileAttributes.System)) == 0)
                    .OrderBy(p => Directory.Exists(p) ? 0 : 1).ThenBy(p => Path.GetFileName(p), StringComparer.CurrentCultureIgnoreCase).ToList();
                int i = all.FindIndex(p => string.Equals(p, _path, StringComparison.OrdinalIgnoreCase));
                if (i < 0 || all.Count < 2) return;
                Load(all[(i + dir + all.Count) % all.Count]);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        private void StopMedia()
        {
            if (_media?.MediaPlayer is { } mp) { mp.Pause(); mp.Dispose(); }
            _media = null;
        }

        public void Load(string path)
        {
            _path = path;
            StopMedia();
            _body.Children.Clear();
            _name.Text = Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path;
            Title = _name.Text;
            _info.Text = "";
            _ = Fill(path);
        }

        private async Task Fill(string path)
        {
            string ext = Path.GetExtension(path);
            try
            {
                if (Directory.Exists(path))
                {
                    int n = 0;
                    try { n = Directory.EnumerateFileSystemEntries(path).Take(10000).Count(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                    _info.Text = L.F("Folder · {0} items", n);
                    await Thumb(await StorageFolder.GetFolderFromPathAsync(path));
                    return;
                }
                var fi = new FileInfo(path);
                _info.Text = $"{Size(fi.Length)} · {fi.LastWriteTime:g}";
                if (Images.Contains(ext))
                {
                    var bmp = new BitmapImage();
                    using (var s = await (await StorageFile.GetFileFromPathAsync(path)).OpenReadAsync()) await bmp.SetSourceAsync(s);
                    if (path != _path) return;
                    _info.Text += $" · {bmp.PixelWidth}×{bmp.PixelHeight}";
                    _body.Children.Add(new Image { Source = bmp, Stretch = Stretch.Uniform });
                }
                else if (Media.Contains(ext))
                {
                    _media = new MediaPlayerElement
                    {
                        Source = global::Windows.Media.Core.MediaSource.CreateFromStorageFile(await StorageFile.GetFileFromPathAsync(path)),
                        AreTransportControlsEnabled = true, AutoPlay = true, Stretch = Stretch.Uniform,
                    };
                    if (path != _path) return;
                    _body.Children.Add(_media);
                }
                else if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    var doc = await PdfDocument.LoadFromFileAsync(await StorageFile.GetFileFromPathAsync(path));
                    _info.Text += " · " + L.F("{0} pages", doc.PageCount);
                    var pages = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center };
                    for (uint i = 0; i < Math.Min(doc.PageCount, 20u); i++)
                    {
                        using var page = doc.GetPage(i);
                        var ms = new InMemoryRandomAccessStream();
                        await page.RenderToStreamAsync(ms, new PdfPageRenderOptions { DestinationWidth = 1600 });
                        ms.Seek(0);
                        var bmp = new BitmapImage();
                        await bmp.SetSourceAsync(ms);
                        if (path != _path) return;
                        pages.Children.Add(new Image { Source = bmp, MaxWidth = 860 });
                        if (i == 0) _body.Children.Add(new ScrollViewer { Content = pages, ZoomMode = ZoomMode.Enabled });
                    }
                }
                else if (Text.Contains(ext) && fi.Length < 2 * 1024 * 1024)
                {
                    string text = await File.ReadAllTextAsync(path);
                    if (path != _path) return;
                    _body.Children.Add(new ScrollViewer
                    {
                        Content = new TextBlock { Text = text, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap },
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    });
                }
                else await Thumb(await StorageFile.GetFileFromPathAsync(path));
            }
            catch (Exception ex)
            {
                s_log?.LogDebug(ex, "Prévia: não abriu {Ext}", ext);
                if (path == _path && _body.Children.Count == 0)
                    _body.Children.Add(new TextBlock { Text = L.T("No preview for this file. Press Enter to open it."), Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            }
        }

        private async Task Thumb(IStorageItemProperties item)
        {
            using var t = await item.GetThumbnailAsync(ThumbnailMode.SingleItem, 256, ThumbnailOptions.ResizeThumbnail);
            if (t is null) return;
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(t);
            var p = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            p.Children.Add(new Image { Source = bmp, Width = 256, Height = 256 });
            p.Children.Add(new TextBlock { Text = item is StorageFile f ? f.DisplayType : L.T("Folder"), Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Center });
            _body.Children.Add(p);
        }

        private static string Size(long b) => b switch
        {
            < 1024 => $"{b} B",
            < 1024 * 1024 => $"{b / 1024.0:0.#} KB",
            < 1024L * 1024 * 1024 => $"{b / 1024.0 / 1024:0.#} MB",
            _ => $"{b / 1024.0 / 1024 / 1024:0.##} GB",
        };
    }
}
