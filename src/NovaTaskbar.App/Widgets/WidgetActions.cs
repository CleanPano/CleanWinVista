using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using NovaTaskbar.Windows.Interop;

namespace NovaTaskbar.App.Widgets;

/// <summary>Ações fixas dos widgets (alvos codificados — nada vem da configuração).</summary>
internal static class WidgetActions
{
    public static void Open(string path) => Execute(path);

    /// <summary>Abre um arquivo/pasta local com o app padrão (só caminhos absolutos que existem; nada de rede/URI).</summary>
    public static bool OpenFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !System.IO.Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        if (!File.Exists(path) && !Directory.Exists(path)) return false;
        Execute(path);
        return true;
    }

    /// <summary>Mostra o arquivo selecionado no Explorador.</summary>
    public static void Reveal(string path)
    {
        if (File.Exists(path)) Execute("explorer.exe", $"/select,\"{path}\"");
    }

    /// <summary>Abre um link no navegador padrão (só http/https, sem credenciais embutidas).</summary>
    public static bool OpenUrl(string url)
    {
        if (!NovaTaskbar.Core.Tools.UrlRules.IsSafeWebUrl(url)) return false;
        Execute(url);
        return true;
    }

    /// <summary>Abre um URI de app do Windows conhecido (lista fechada).</summary>
    public static void OpenWindowsUri(string uri)
    {
        if (uri is "ms-screenclip:" or "ms-clock:" or "ms-photos:" or "outlookcal:" or "ms-availablenetworks:" or "ms-settings-connectabledevices:devicediscovery" || uri.StartsWith("ms-settings:", StringComparison.Ordinal)) Execute(uri);
    }

    public static void OpenSettings(string uri)
    {
        if (uri.StartsWith("ms-settings:", StringComparison.Ordinal)) Execute(uri);
    }

    private static void Execute(string file, string? args = null)
    {
        NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
        var info = new NativeMethods.SHELLEXECUTEINFO
        {
            cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.SHELLEXECUTEINFO>(),
            fMask = NativeMethods.SEE_MASK_NOASYNC,
            lpVerb = "open",
            lpFile = file,
            lpParameters = args,
            nShow = NativeMethods.SW_SHOWNORMAL,
        };
        NativeMethods.ShellExecuteEx(ref info);
    }

    /// <summary>Janela do Dock (definida pelo DockWindow). Usada para receber o teclado enquanto um painel está aberto.</summary>
    public static IntPtr HostWindow { get; set; }
    /// <summary>Ícones de apps (para a grade "Todos os apps").</summary>
    public static NovaTaskbar.App.Services.IconService? Icons { get; set; }

    /// <summary>Lado em que os painéis abrem (para longe da borda da tela). Definido pelo DockWindow antes do clique.</summary>
    public static FlyoutPlacementMode PanelPlacement { get; set; } = FlyoutPlacementMode.Top;

    /// <summary>Widget que está abrindo o painel agora (definido pelo DockWindow antes do clique).</summary>
    public static object? ClickOwner { get; set; }
    private static object? s_openOwner, s_closedOwner;
    private static long s_closedAt;

    /// <summary>
    /// O painel deste widget está aberto (ou acabou de fechar pelo próprio clique)? Assim o clique no mesmo botão
    /// fecha o painel em vez de reabrir, e o clique em outro botão abre o outro direto.
    /// </summary>
    public static bool PanelOpenOrJustClosed(object owner) =>
        ReferenceEquals(s_openOwner, owner) ||
        (ReferenceEquals(s_closedOwner, owner) && Environment.TickCount64 - s_closedAt < 400);

    public static Flyout ShowFlyout(UIElement content, FrameworkElement anchor, global::Windows.Foundation.Point at)
    {
        var f = new Flyout { Content = content, ShouldConstrainToRootBounds = false, Placement = PanelPlacement };
        // Sem isto, o "light dismiss" engolia o clique no Dock: era preciso clicar fora antes de usar outro botão.
        f.OverlayInputPassThroughElement = anchor;
        var owner = ClickOwner;
        ClickOwner = null;
        f.Opened += (_, _) => s_openOwner = owner;
        f.Closed += (_, _) =>
        {
            if (ReferenceEquals(s_openOwner, owner)) s_openOwner = null;
            s_closedOwner = owner;
            s_closedAt = Environment.TickCount64;
        };
        PanelStyle.Apply(f, wide: true);
        OutsideClickDismiss.Attach(f);
        TakeKeyboard(f);
        f.ShowAt(anchor, new FlyoutShowOptions { Position = at, Placement = PanelPlacement });
        return f;
    }

    /// <summary>
    /// O Dock não ativa ao ser clicado (para não roubar o foco), então o teclado continuava indo para o app de trás
    /// e não dava para digitar nos painéis (notas, calculadora, busca…). Com o painel aberto, o Dock vira a janela
    /// ativa; ao fechar, o foco volta para a janela que estava ativa antes.
    /// </summary>
    private static void TakeKeyboard(Flyout f)
    {
        IntPtr previous = IntPtr.Zero;
        f.Opened += (_, _) =>
        {
            if (HostWindow == IntPtr.Zero) return;
            previous = NativeMethods.GetForegroundWindow();
            if (previous != HostWindow) NativeMethods.SetForegroundWindow(HostWindow);
        };
        f.Closed += (_, _) =>
        {
            if (previous == IntPtr.Zero || previous == HostWindow || !NativeMethods.IsWindow(previous)) return;
            if (NativeMethods.GetForegroundWindow() == HostWindow) NativeMethods.SetForegroundWindow(previous);
            previous = IntPtr.Zero;
        };
    }
}
