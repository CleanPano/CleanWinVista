using NovaTaskbar.Core.Configuration;

namespace NovaTaskbar.Core.Layout;

/// <summary>O que está em primeiro plano, reduzido ao que importa para decidir esconder o Dock.</summary>
public readonly record struct ForegroundApp(string? ExeName, string? ClassName, bool IsFullscreen, bool IsShell, bool IsOwn, bool IsMaximized = false);

/// <summary>Regras puras de auto-ocultar (testáveis).</summary>
public static class DockVisibilityRules
{
    /// <summary>Navegadores conhecidos (nome do executável, sem diferenciar maiúsculas).</summary>
    public static readonly IReadOnlySet<string> Browsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "opera_gx.exe", "vivaldi.exe",
        "arc.exe", "zen.exe", "librewolf.exe", "waterfox.exe", "floorp.exe", "thorium.exe", "chromium.exe", "iexplore.exe",
    };

    /// <summary>Janela do Explorador de Arquivos (não a área de trabalho nem a barra de tarefas, que também são explorer.exe).</summary>
    public const string ExplorerWindowClass = "CabinetWClass";

    /// <summary>
    /// Esta janela em primeiro plano pede que o Dock saia do caminho? Qualquer janela de app em foco, sim;
    /// só a área de trabalho/barra de tarefas (shell) e o próprio Dock não.
    /// </summary>
    public static bool ShouldDodge(ForegroundApp fg) => !fg.IsShell && !fg.IsOwn;

    /// <summary>
    /// O cursor pode trazer o Dock de volta? Não quando ele já está escondido e há um app em tela cheia
    /// (vídeo, jogo, F11): passar ou rolar o mouse na parte de baixo da tela não deve fazê-lo aparecer.
    /// </summary>
    public static bool PointerMayReveal(ForegroundApp fg, bool currentlyHidden) =>
        !(currentlyHidden && fg.IsFullscreen && !fg.IsShell && !fg.IsOwn);

    /// <summary>
    /// Decide se o Dock deve estar escondido. <paramref name="pointerNear"/> = cursor no Dock ou na faixa da borda;
    /// <paramref name="busy"/> = menu aberto, arrastando, soltando arquivo.
    /// </summary>
    public static bool ShouldHide(DockVisibility mode, ForegroundApp fg, bool pointerNear, bool busy, bool fgOverlapsDock = false) => mode switch
    {
        _ when busy || pointerNear => false,
        DockVisibility.AutoHide => true,
        DockVisibility.Smart => ShouldDodge(fg),
        DockVisibility.DodgeWindows => fgOverlapsDock && ShouldDodge(fg),
        _ => false,
    };

    /// <summary>Dois retângulos (px) se sobrepõem?</summary>
    public static bool Overlaps((int L, int T, int R, int B) a, (int L, int T, int R, int B) b) =>
        a.L < b.R && b.L < a.R && a.T < b.B && b.T < a.B;

    /// <summary>
    /// Borda "com pressão": o cursor precisa ficar na faixa da borda por <paramref name="delay"/> antes de revelar.
    /// </summary>
    public static bool RevealAllowed(DateTime enteredEdgeUtc, DateTime nowUtc, TimeSpan delay) =>
        delay <= TimeSpan.Zero || nowUtc - enteredEdgeUtc >= delay;

    /// <summary>Faixa reservada (AppBar) para o Dock fixo: a partir da borda do retângulo, com a espessura dada (px).</summary>
    public static (int L, int T, int R, int B) ReservedStrip(DockEdge edge, (int L, int T, int R, int B) area, int thickness) => edge switch
    {
        DockEdge.Top => (area.L, area.T, area.R, area.T + thickness),
        DockEdge.Left => (area.L, area.T, area.L + thickness, area.B),
        DockEdge.Right => (area.R - thickness, area.T, area.R, area.B),
        _ => (area.L, area.B - thickness, area.R, area.B),
    };
}
