using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NovaTaskbar.Core.Apps;
using NovaTaskbar.Core.Configuration;
using NovaTaskbar.Core.Layout;
using NovaTaskbar.Core.Localization;
using NovaTaskbar.Windows.Interop;
using Windows.UI;
using WinRT.Interop;

namespace NovaTaskbar.App.Dock;

/// <summary>
/// Miniaturas ao vivo das janelas de um app (lote C). Janela de vidro com o mesmo material do Dock; cada cartão tem
/// título, botão fechar e a miniatura do DWM (desenhada pelo DWM por cima da área reservada). Nunca rouba o foco.
/// Esconder = camuflar no DWM (SW_HIDE derruba o XAML do WinUI).
/// </summary>
internal sealed class PreviewWindow : Window
{
    private readonly NativeMethods.SubclassProc _subclass;
    private readonly Canvas _canvas = new() { Background = new SolidColorBrush(Colors.Transparent) };
    private readonly List<IntPtr> _thumbs = new();
    private bool _cloaked;

    public PreviewWindow()
    {
        Content = _canvas;
        Backdrop = new GlassBackdrop();
        SystemBackdrop = Backdrop;
        Hwnd = WindowNative.GetWindowHandle(this);

        var presenter = OverlappedPresenter.Create();
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(false, false);
        AppWindow.SetPresenter(presenter);
        // Sem a barra do Windows pronta (logon, Explorer reiniciando) isto lança "Not implemented" e derrubava o app.
        // WS_EX_TOOLWINDOW (abaixo) já tira a janela do Alt+Tab e da barra, então a falha pode ser ignorada.
        try { AppWindow.IsShownInSwitchers = false; }
        catch (Exception ex) when (ex is NotImplementedException or System.Runtime.InteropServices.COMException) { }
        AppWindow.Title = "CleanWinVista Previews";

        NativeMethods.MakePopup(Hwnd);
        NativeMethods.SetExStyle(Hwnd, NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE, NativeMethods.WS_EX_APPWINDOW);
        int round = NativeMethods.DWMWCP_ROUND;
        NativeMethods.DwmSetWindowAttribute(Hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

        _subclass = (h, msg, w, l, id, data) =>
        {
            if (msg == NativeMethods.WM_NCCALCSIZE && w != IntPtr.Zero) return IntPtr.Zero;
            if (msg == NativeMethods.WM_MOUSEACTIVATE) return new IntPtr(NativeMethods.MA_NOACTIVATE);
            if (msg == NativeMethods.WM_SYSCOMMAND && (w.ToInt64() & 0xFFF0) == NativeMethods.SC_MINIMIZE) return IntPtr.Zero;
            return NativeMethods.DefSubclassProc(h, msg, w, l);
        };
        NativeMethods.SetWindowSubclass(Hwnd, _subclass, UIntPtr.Zero, UIntPtr.Zero);
        NativeMethods.SetWindowPos(Hwnd, IntPtr.Zero, -32000, -32000, 1, 1,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);
        NativeMethods.Cloak(Hwnd, true);
        _cloaked = true;
        NativeMethods.ShowNoActivate(Hwnd);
    }

    public IntPtr Hwnd { get; }
    public GlassBackdrop Backdrop { get; }
    public bool IsOpen { get; private set; }
    /// <summary>Chave do item do Dock cujas janelas estão à mostra.</summary>
    public string? OwnerKey { get; private set; }
    /// <summary>Assinatura das janelas mostradas (para reconstruir quando abrem/fecham janelas).</summary>
    public string Signature { get; private set; } = "";
    public NativeMethods.RECT ScreenRect { get; private set; }

    /// <summary>Clique num cartão (traz a janela) ou no fechar (pede para fechar a janela).</summary>
    public Action<nint>? ActivateRequested;
    public Action<nint>? CloseRequested;

    public void SetSquare(bool square)
    {
        int pref = square ? NativeMethods.DWMWCP_DONOTROUND : NativeMethods.DWMWCP_ROUND;
        NativeMethods.DwmSetWindowAttribute(Hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
    }

    /// <summary>Borda fina do DWM igual à do Dock.</summary>
    public void SetBorder(bool visible, bool dark)
    {
        uint color = !visible ? NativeMethods.DWMWA_COLOR_NONE : dark ? 0x00585858u : 0x00D8D8D8u;
        NativeMethods.DwmSetWindowAttribute(Hwnd, NativeMethods.DWMWA_BORDER_COLOR, ref color, sizeof(uint));
    }

    public static string SignatureOf(IReadOnlyList<WindowInfo> windows) =>
        string.Join(",", windows.Select(w => $"{(long)w.Handle}:{(w.IsMinimized ? 1 : 0)}:{w.Title}"));

    public void Open(string ownerKey, IReadOnlyList<WindowInfo> windows, ImageSource? icon, DockEdge edge,
        (int L, int T, int R, int B) anchorPx, NativeMethods.RECT work, double dpiScale, double thumbScale, bool dark)
    {
        ClearThumbs();
        _canvas.Children.Clear();
        _canvas.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        bool vertical = edge is DockEdge.Left or DockEdge.Right;
        double maxLen = (vertical ? work.Height : work.Width) / dpiScale - 16;
        var layout = PreviewLayout.Build(windows.Count, thumbScale, vertical, maxLen);
        var fg = dark ? Color.FromArgb(255, 235, 235, 235) : Color.FromArgb(255, 30, 30, 30);
        var hover = dark ? Color.FromArgb(34, 255, 255, 255) : Color.FromArgb(26, 0, 0, 0);

        for (int i = 0; i < windows.Count && i < layout.Cards.Count; i++)
        {
            var win = windows[i];
            var c = layout.Cards[i];
            var card = new Border
            {
                Width = c.Bounds.Width, Height = c.Bounds.Height, CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Colors.Transparent),
            };
            Canvas.SetLeft(card, c.Bounds.X);
            Canvas.SetTop(card, c.Bounds.Y);
            card.PointerEntered += (_, _) => card.Background = new SolidColorBrush(hover);
            card.PointerExited += (_, _) => card.Background = new SolidColorBrush(Colors.Transparent);
            card.PointerReleased += (s, e) =>
            {
                var kind = e.GetCurrentPoint(card).Properties.PointerUpdateKind;
                if (kind == Microsoft.UI.Input.PointerUpdateKind.LeftButtonReleased) ActivateRequested?.Invoke(win.Handle);
                else if (kind == Microsoft.UI.Input.PointerUpdateKind.MiddleButtonReleased) CloseRequested?.Invoke(win.Handle);
                e.Handled = true;
            };
            _canvas.Children.Add(card);

            var title = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(win.Title) ? L.T("(untitled)") : win.Title,
                FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(fg),
                TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap,
                Width = c.Title.Width, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            };
            Canvas.SetLeft(title, c.Title.X);
            Canvas.SetTop(title, c.Title.Y + 3);
            _canvas.Children.Add(title);

            var close = new Button
            {
                Width = c.Close.Width, Height = c.Close.Height, Padding = new Thickness(0), CornerRadius = new CornerRadius(c.Close.Width / 2),
                Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0),
                Content = new FontIcon { Glyph = "", FontSize = 10, Foreground = new SolidColorBrush(fg) },
            };
            ToolTipService.SetToolTip(close, L.T("Close window"));
            close.Click += (_, _) => CloseRequested?.Invoke(win.Handle);
            Canvas.SetLeft(close, c.Close.X);
            Canvas.SetTop(close, c.Close.Y);
            _canvas.Children.Add(close);

            if (win.IsMinimized)
            {
                // Janela minimizada não tem imagem ao vivo: ícone do app + "Minimizada".
                var box = new StackPanel { Width = c.Thumb.Width, Height = c.Thumb.Height, VerticalAlignment = VerticalAlignment.Center, Spacing = 6, IsHitTestVisible = false };
                box.Children.Add(new Image { Source = icon, Width = 40, Height = 40, Margin = new Thickness(0, c.Thumb.Height / 2 - 30, 0, 0) });
                box.Children.Add(new TextBlock { Text = L.T("Minimized"), FontSize = 11, Opacity = 0.7, Foreground = new SolidColorBrush(fg), HorizontalAlignment = HorizontalAlignment.Center });
                Canvas.SetLeft(box, c.Thumb.X);
                Canvas.SetTop(box, c.Thumb.Y);
                _canvas.Children.Add(box);
            }
        }

        int w = (int)Math.Ceiling(layout.Width * dpiScale), h = (int)Math.Ceiling(layout.Height * dpiScale);
        var (x, y) = PreviewLayout.Place(edge, anchorPx, w, h, (work.Left, work.Top, work.Right, work.Bottom), (int)Math.Round(8 * dpiScale));
        ScreenRect = new NativeMethods.RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
        NativeMethods.SetWindowPos(Hwnd, NativeMethods.HWND_TOPMOST, x, y, w, h, NativeMethods.SWP_NOACTIVATE);

        // Miniaturas do DWM nas caixas reservadas (px relativos à janela).
        for (int i = 0; i < windows.Count && i < layout.Cards.Count; i++)
        {
            if (windows[i].IsMinimized) continue;
            if (NativeMethods.DwmRegisterThumbnail(Hwnd, windows[i].Handle, out var thumb) != 0 || thumb == IntPtr.Zero) continue;
            _thumbs.Add(thumb);
            var boxD = layout.Cards[i].Thumb;
            if (NativeMethods.DwmQueryThumbnailSourceSize(thumb, out var src) == 0) boxD = PreviewLayout.Fit(boxD, src.cx, src.cy);
            var props = new NativeMethods.DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = NativeMethods.DWM_TNP_RECTDESTINATION | NativeMethods.DWM_TNP_VISIBLE | NativeMethods.DWM_TNP_OPACITY | NativeMethods.DWM_TNP_SOURCECLIENTAREAONLY,
                rcDestination = new NativeMethods.RECT
                {
                    Left = (int)Math.Round(boxD.X * dpiScale), Top = (int)Math.Round(boxD.Y * dpiScale),
                    Right = (int)Math.Round(boxD.Right * dpiScale), Bottom = (int)Math.Round(boxD.Bottom * dpiScale),
                },
                opacity = 255, fVisible = true, fSourceClientAreaOnly = false,
            };
            NativeMethods.DwmUpdateThumbnailProperties(thumb, ref props);
        }

        if (_cloaked) { NativeMethods.Cloak(Hwnd, false); _cloaked = false; }
        IsOpen = true;
        OwnerKey = ownerKey;
        Signature = SignatureOf(windows);
    }

    public void ClosePreviews()
    {
        ClearThumbs();
        if (!_cloaked) { NativeMethods.Cloak(Hwnd, true); _cloaked = true; }
        IsOpen = false;
        OwnerKey = null;
        Signature = "";
    }

    private void ClearThumbs()
    {
        foreach (var t in _thumbs) NativeMethods.DwmUnregisterThumbnail(t);
        _thumbs.Clear();
    }

    public void Shutdown()
    {
        ClearThumbs();
        NativeMethods.RemoveWindowSubclass(Hwnd, _subclass, UIntPtr.Zero);
        Close();
    }
}
