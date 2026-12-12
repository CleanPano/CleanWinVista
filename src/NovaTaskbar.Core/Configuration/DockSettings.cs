using System.Text.Json.Serialization;
using NovaTaskbar.Core.Magnification;
using NovaTaskbar.Core.Widgets;

namespace NovaTaskbar.Core.Configuration;

[JsonConverter(typeof(JsonStringEnumConverter<DockMode>))]
public enum DockMode { Classic, Floating, Extended }

/// <summary>Material de fundo. Ver docs/WINDOWS-INTEGRATION.md para o que cada um realmente faz.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GlassMaterial>))]
public enum GlassMaterial
{
    /// <summary>Desktop Acrylic (desfoque real do que está atrás, via DWM/Windows App SDK).</summary>
    Acrylic,
    /// <summary>Desktop Acrylic variante "Thin" (mais transparente).</summary>
    AcrylicThin,
    /// <summary>Mica Alt (tinge com o papel de parede; não desfoca o que está atrás da janela).</summary>
    Mica,
    /// <summary>Sem desfoque: vidro desenhado pelo app (cor + opacidade), cantos com raio livre.</summary>
    Tint,
}

[JsonConverter(typeof(JsonStringEnumConverter<ThemePreference>))]
public enum ThemePreference { System, Light, Dark }

[JsonConverter(typeof(JsonStringEnumConverter<DockEdge>))]
public enum DockEdge { Bottom, Top, Left, Right }

public sealed class AppearanceSettings
{
    public GlassMaterial Material { get; set; } = GlassMaterial.Acrylic;
    public ThemePreference Theme { get; set; } = ThemePreference.System;
    /// <summary>Cor de tingimento #RRGGBB. Vazio = cor automática do tema.</summary>
    public string TintColor { get; set; } = "";
    /// <summary>0..1 — opacidade do tingimento (Acrylic/Mica) ou do fundo (Tint).</summary>
    public double TintOpacity { get; set; } = 0.6;
    /// <summary>0..1 — opacidade de luminosidade do Acrylic.</summary>
    public double LuminosityOpacity { get; set; } = 0.04;
    /// <summary>Raio dos cantos (DIP). Aplicado integralmente no material Tint; nos materiais DWM o Windows usa o arredondamento do sistema.</summary>
    public double CornerRadius { get; set; } = 12;
    public bool BorderVisible { get; set; } = false;
    public double BorderOpacity { get; set; } = 0.22;
    public bool ShadowEnabled { get; set; } = true;
    /// <summary>Cantos retos no Dock e nos painéis de vidro (lote G).</summary>
    public bool SquareCorners { get; set; }
    /// <summary>Vidro mais opaco quando há janela maximizada ou encostada no Dock (lote G).</summary>
    public bool DynamicOpacity { get; set; }
}

public sealed class LayoutSettings
{
    public DockEdge Edge { get; set; } = DockEdge.Bottom;
    public double IconSize { get; set; } = 30; // 10/12/2026: padrão = Dock do dono
    public double IconSpacing { get; set; } = 2;
    public double Padding { get; set; } = 7;
    public double ScreenMargin { get; set; } = 23;
    /// <summary>Alargamento máximo do Dock durante a magnificação (DIP). -1 = sem limite.</summary>
    public double MaxExpansion { get; set; } = 160;
}

public sealed class MagnificationSettings
{
    public bool Enabled { get; set; } = true;
    public double MaxScale { get; set; } = 1.22;
    public double Radius { get; set; } = 170;
    public double NeighborInfluence { get; set; } = 0.2;
    public int AnimationDurationMs { get; set; } = 30;
    public EasingCurve Easing { get; set; } = EasingCurve.EaseOutCubic;
    /// <summary>Suavização do acompanhamento do cursor (ms). Menor = mais sensível.</summary>
    public int HoverSmoothingMs { get; set; } = 25;
}

/// <summary>Quando o Dock sai do caminho (inspirado nos modos "dodge" do Latte Dock; implementação própria).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DockVisibility>))]
public enum DockVisibility
{
    /// <summary>Sempre visível.</summary>
    AlwaysVisible,
    /// <summary>Some com app em tela cheia ou maximizado, navegador ou Explorador de Arquivos em primeiro plano; volta ao encostar o mouse na borda.</summary>
    Smart,
    /// <summary>Sempre escondido; aparece ao encostar o mouse na borda.</summary>
    AutoHide,
    /// <summary>Some só quando a janela em foco encosta no Dock (ideia do "intellihide" do Dash to Dock).</summary>
    DodgeWindows,
}

/// <summary>
/// O que um clique (ou Shift+clique, botão do meio…) faz num app do Dock. Ideia das "ações de clique" do Dash to Dock
/// (GNOME); implementação própria.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<AppClickAction>))]
public enum AppClickAction
{
    /// <summary>Abre; traz para frente; com várias janelas alterna; no app ativo minimiza (se configurado).</summary>
    Smart,
    /// <summary>Alterna entre as janelas do app, uma por clique.</summary>
    CycleWindows,
    /// <summary>Minimiza todas as janelas do app.</summary>
    Minimize,
    /// <summary>Traz para frente; se o app já está ativo, minimiza todas as janelas.</summary>
    FocusOrMinimize,
    /// <summary>Abre uma nova janela (nova instância).</summary>
    NewWindow,
    /// <summary>Fecha o app (pede para fechar todas as janelas; o app pode perguntar se quer salvar).</summary>
    Quit,
    /// <summary>Não faz nada.</summary>
    Nothing,
    /// <summary>Mostra as miniaturas das janelas do app (lote C).</summary>
    Previews,
    /// <summary>Com uma janela age como Inteligente; com várias mostra as miniaturas.</summary>
    FocusOrPreviews,
}

/// <summary>Estilo do indicador de app aberto (ideia dos estilos do Dash to Dock; desenho próprio, monocromático).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<IndicatorStyle>))]
public enum IndicatorStyle
{
    /// <summary>Ponto que alonga no app em primeiro plano (o indicador original).</summary>
    Default,
    /// <summary>Um ponto por janela (até 4).</summary>
    Dots,
    /// <summary>Um quadradinho por janela.</summary>
    Squares,
    /// <summary>Um traço por janela.</summary>
    Dashes,
    /// <summary>Barra dividida em segmentos, um por janela.</summary>
    Segmented,
    /// <summary>Barra fina contínua.</summary>
    Solid,
}

/// <summary>Forma do indicador para N janelas (regras puras, testáveis). Medidas em DIP, no eixo do Dock.</summary>
public static class IndicatorShapes
{
    public const int MaxSegments = 4;
    public readonly record struct Shape(int Count, double SegmentLength, double Thickness, double Gap, double Radius)
    {
        public double TotalLength => Count * SegmentLength + Math.Max(0, Count - 1) * Gap;
    }

    public static Shape For(IndicatorStyle style, int windows, double iconSize)
    {
        int n = Math.Clamp(windows, 1, MaxSegments);
        double bar = Math.Max(12, iconSize * 0.55);
        return style switch
        {
            IndicatorStyle.Dots => new(n, 5, 5, 3, 2.5),
            IndicatorStyle.Squares => new(n, 5, 5, 3, 1),
            IndicatorStyle.Dashes => new(n, 9, 3, 3, 1.5),
            IndicatorStyle.Segmented => new(n, (bar - (n - 1) * 2) / n, 3, 2, 1),
            IndicatorStyle.Solid => new(1, bar, 3, 0, 1.5),
            _ => new(1, 5, 5, 0, 2.5),
        };
    }
}

/// <summary>O que a rodinha do mouse faz sobre um app do Dock.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AppScrollAction>))]
public enum AppScrollAction { Nothing, CycleWindows }

public sealed class BehaviorSettings
{
    /// <summary>Idioma da interface (um dos 20 de <see cref="NovaTaskbar.Core.Localization.L.Languages"/>). Padrão: inglês.</summary>
    public string Language { get; set; } = "en";
    /// <summary>Já perguntamos se o app deve iniciar com o Windows (pergunta do 1º uso). O estado real fica no registro.</summary>
    public bool StartupAsked { get; set; }

    /// <summary>Visibilidade do Dock (padrão: Inteligente).</summary>
    public DockVisibility Visibility { get; set; } = DockVisibility.Smart;

    /// <summary>Clicar no app que já está em primeiro plano minimiza a janela (como a barra do Windows). Desligado = comportamento do macOS.</summary>
    public bool MinimizeIfActive { get; set; } = true;
    /// <summary>Mostra apps abertos que não estão fixados, depois de um separador.</summary>
    public bool ShowRunningApps { get; set; } = true;
    /// <summary>Mostra o indicador sob apps em execução.</summary>
    public bool ShowIndicators { get; set; } = true;

    // ---- Ações de clique e rolagem (lote A, 09/12/2026). Padrões = comportamento que o Dock já tinha.
    public AppClickAction ClickAction { get; set; } = AppClickAction.Smart;
    public AppClickAction ShiftClickAction { get; set; } = AppClickAction.Minimize;
    public AppClickAction MiddleClickAction { get; set; } = AppClickAction.NewWindow;
    public AppClickAction ShiftMiddleClickAction { get; set; } = AppClickAction.Quit;
    public AppScrollAction ScrollAction { get; set; } = AppScrollAction.Nothing;
    /// <summary>Estilo do indicador de app aberto (lote B).</summary>
    public IndicatorStyle IndicatorStyle { get; set; } = IndicatorStyle.Default;
    /// <summary>App pedindo atenção (janela piscando): o ícone pula e o Dock aparece por alguns segundos, mesmo escondido.</summary>
    public bool UrgentAttention { get; set; } = true;
    /// <summary>Miniaturas das janelas ao parar o mouse sobre um app aberto (lote C).</summary>
    public bool PreviewOnHover { get; set; } = true;
    /// <summary>Tamanho das miniaturas (0,5–2,0; 1 = 200×125 DIP).</summary>
    public double PreviewScale { get; set; } = 0.9;

    // ---- Lote D: visibilidade avançada
    /// <summary>Tempo com o mouse parado na borda antes do Dock aparecer (0 = na hora). Evita aparecer sem querer.</summary>
    public int RevealDelayMs { get; set; }
    /// <summary>Espera antes de esconder depois que o mouse sai do Dock.</summary>
    public int HideDelayMs { get; set; } = 700;
    /// <summary>Alt+Shift+Espaço mostra o Dock por alguns segundos.</summary>
    public bool ShowHotkey { get; set; } = true;
    /// <summary>Dock fixo: reserva o espaço na borda da tela (as janelas maximizadas não o cobrem). Só em "Sempre visível".</summary>
    public bool ReserveSpace { get; set; }

    // ---- Lote E: monitores
    /// <summary>Monitor do Dock: -1 = principal; 0, 1, 2… = ordem da esquerda para a direita.</summary>
    public int MonitorIndex { get; set; } = -1;
    /// <summary>Mostra só as janelas abertas no monitor do Dock.</summary>
    public bool IsolateMonitor { get; set; }

    // ---- Lote F: atalhos
    /// <summary>Alt+Shift+1…0 abre/traz o 1º…10º app do Dock.</summary>
    public bool AppHotkeys { get; set; }

    // ---- Ideias do PixelPerch (11/12/2026)
    /// <summary>Escondido por janela maximizada, o Dock vira uma linha fina na borda (em tela cheia some de vez).</summary>
    public bool ThinLine { get; set; }
    /// <summary>O Dock substitui a barra do Windows (ela fica escondida e volta sozinha se o Dock fechar).</summary>
    public bool HideWindowsTaskbar { get; set; }

    // ---- Ideias do CoolDock (12/12/2026; implementação própria)
    /// <summary>O Dock e seus vidros não aparecem em capturas, gravações e compartilhamento de tela (Teams, Zoom, OBS, Print).</summary>
    public bool HideFromCapture { get; set; }
    /// <summary>Uma cópia do Dock (só apps) em cada um dos outros monitores.</summary>
    public bool AllMonitors { get; set; }
}

/// <summary>Pasta de apps no Dock: um ícone que abre uma grade com vários apps (ideia do CoolDock; implementação própria).</summary>
public sealed class AppFolder
{
    public const int MaxApps = 24;
    public const int MaxFolders = 16;
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = "";
    /// <summary>Cor da pasta #RRGGBB. Vazio = vidro neutro (padrão minimalista).</summary>
    public string Color { get; set; } = "";
    public List<PinnedApp> Apps { get; set; } = new();
}

/// <summary>Perfil do Dock: apps fixados (com pastas) e widgets guardados com um nome.</summary>
public sealed class DockProfile
{
    public const int MaxProfiles = 12;
    public string Name { get; set; } = "";
    public List<PinnedApp> PinnedApps { get; set; } = new();
    public WidgetSettings? Widgets { get; set; }
}

/// <summary>Acesso de assistentes de IA (Claude, Codex…) ao Dock pelo protocolo MCP, só neste PC e só desta conta.</summary>
public sealed class AssistantSettings
{
    /// <summary>Liga o canal local do MCP (desligado por padrão).</summary>
    public bool Enabled { get; set; }
    /// <summary>false = o assistente só lê. true = pode fixar apps, ligar widgets, trocar perfil e mudar a aparência.</summary>
    public bool AllowChanges { get; set; }
}

public sealed class PinnedApp
{
    /// <summary>Identidade estável (caminho normalizado em minúsculas).</summary>
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";
    /// <summary>Caminho de .exe, .lnk, pasta ou shell:AppsFolder\&lt;AUMID&gt; (app empacotado). Nunca contém argumentos.</summary>
    public string Path { get; set; } = "";
    /// <summary>Não nulo = este item é uma pasta de apps (Path fica vazio).</summary>
    public AppFolder? Folder { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsFolder => Folder is not null;
}

public sealed class DockSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public DockMode Mode { get; set; } = DockModePresets.FactoryMode;
    public AppearanceSettings Appearance { get; set; } = new();
    public LayoutSettings Layout { get; set; } = new();
    public MagnificationSettings Magnification { get; set; } = new();
    public BehaviorSettings Behavior { get; set; } = new();
    /// <summary>Widgets do modo Estendido.</summary>
    public WidgetSettings Widgets { get; set; } = new();
    public List<PinnedApp> PinnedApps { get; set; } = new();

    /// <summary>Verdadeiro depois que os apps padrão foram oferecidos uma vez (não recria se o usuário remover todos).</summary>
    public bool DefaultsSeeded { get; set; }

    /// <summary>Verdadeiro depois que os widgets das ideias do Spaces Dock foram ligados uma vez (10/12/2026).</summary>
    public bool SpacesDockSeeded { get; set; }

    /// <summary>Perfis guardados (o ativo também fica aqui, com a cópia do momento em que se trocou de perfil).</summary>
    public List<DockProfile> Profiles { get; set; } = new();
    /// <summary>Nome do perfil em uso. Vazio = ainda não há perfis.</summary>
    public string ActiveProfile { get; set; } = "";
    public AssistantSettings Assistant { get; set; } = new();

    public MagnificationParameters ToMagnificationParameters() => new(
        BaseIconSize: Layout.IconSize,
        Spacing: Layout.IconSpacing,
        MaxScale: Magnification.Enabled ? Magnification.MaxScale : 1.0,
        Radius: Magnification.Radius,
        NeighborInfluence: Magnification.NeighborInfluence,
        MaxExpansion: Layout.MaxExpansion);

    public DockSettings Clone() =>
        System.Text.Json.JsonSerializer.Deserialize<DockSettings>(
            System.Text.Json.JsonSerializer.Serialize(this, SettingsJson.Options), SettingsJson.Options)!;
}

public static class DockModePresets
{
    /// <summary>Modo do padrão de fábrica (o que um usuário novo vê): Estendido com widgets.</summary>
    public const DockMode FactoryMode = DockMode.Extended;

    /// <summary>Aplica os valores de layout/aparência característicos do modo. O usuário pode ajustar depois.</summary>
    public static void Apply(DockSettings s, DockMode mode)
    {
        s.Mode = mode;
        switch (mode)
        {
            case DockMode.Classic:
                s.Layout.IconSize = 33; s.Layout.IconSpacing = 8; s.Layout.Padding = 12; s.Layout.ScreenMargin = 10;
                s.Magnification.MaxScale = 1.31; s.Magnification.Radius = 53; s.Magnification.AnimationDurationMs = 40;
                s.Magnification.HoverSmoothingMs = 70;
                s.Appearance.CornerRadius = 10; s.Appearance.TintOpacity = 0.6;
                break;
            case DockMode.Floating:
                s.Layout.IconSize = 28; s.Layout.IconSpacing = 5; s.Layout.Padding = 8; s.Layout.ScreenMargin = 16;
                s.Magnification.MaxScale = 1.3; s.Magnification.AnimationDurationMs = 40;
                s.Appearance.CornerRadius = 10; s.Appearance.TintOpacity = 0.45;
                break;
            case DockMode.Extended: // padrão de fábrica = Dock do dono do app (atualizado em 10/12/2026)
                s.Layout.IconSize = 30; s.Layout.IconSpacing = 2; s.Layout.Padding = 7; s.Layout.ScreenMargin = 23;
                s.Magnification.MaxScale = 1.22; s.Magnification.Radius = 170; s.Magnification.AnimationDurationMs = 30;
                s.Magnification.HoverSmoothingMs = 25; s.Magnification.NeighborInfluence = 0.2;
                s.Appearance.CornerRadius = 12; s.Appearance.TintOpacity = 0.6;
                break;
        }
    }
}
