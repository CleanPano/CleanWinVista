using System.Text.Json.Serialization;

namespace NovaTaskbar.Core.Widgets;

/// <summary>Lado do Dock onde o widget fica (ideia do Spaces Dock: ilhas dos dois lados dos apps).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<WidgetSide>))]
public enum WidgetSide { Right, Left }

/// <summary>Família do widget. No modo Ilhas, widgets vizinhos da mesma família dividem uma pílula.</summary>
public enum IslandGroup { Player, Stats, Controls, Ai, Time, Tools }

/// <summary>Item planejado ao lado dos apps: um widget ou um espaço entre ilhas.</summary>
public readonly record struct IslandToken(WidgetKind? Widget)
{
    public bool IsGap => Widget is null;
    public static IslandToken Gap => new(null);
}

/// <summary>
/// Layout em ilhas (inspirado no Spaces Dock, implementação própria): a pílula dos apps fica no centro e os widgets
/// formam pílulas separadas à esquerda e à direita, uma por família. Regras puras (testáveis).
/// </summary>
public static class DockIslands
{
    public static IslandGroup Group(WidgetKind kind) => kind switch
    {
        WidgetKind.Media or WidgetKind.Island => IslandGroup.Player,
        WidgetKind.System or WidgetKind.Network or WidgetKind.Battery or WidgetKind.Stats or WidgetKind.Devices or WidgetKind.TaskManager or WidgetKind.ScreenTime => IslandGroup.Stats,
        WidgetKind.Volume or WidgetKind.Brightness or WidgetKind.Keyboard or WidgetKind.Awake or WidgetKind.Power => IslandGroup.Controls,
        WidgetKind.AiLimits => IslandGroup.Ai,
        WidgetKind.Clock or WidgetKind.AnalogClock or WidgetKind.WorldClock or WidgetKind.Weather or WidgetKind.Calendar => IslandGroup.Time,
        _ => IslandGroup.Tools,
    };

    /// <summary>
    /// Divide os widgets visíveis (na ordem configurada) entre os dois lados. Com <paramref name="islands"/>, um espaço
    /// separa vizinhos de famílias diferentes. A lista da esquerda vai da borda para os apps; a da direita, dos apps para a borda.
    /// </summary>
    public static (List<IslandToken> Left, List<IslandToken> Right) Plan(IEnumerable<(WidgetKind Kind, WidgetSide Side)> visible, bool islands)
    {
        var left = new List<IslandToken>();
        var right = new List<IslandToken>();
        IslandGroup? lastL = null, lastR = null;
        foreach (var (kind, side) in visible)
        {
            var list = side == WidgetSide.Left ? left : right;
            ref IslandGroup? last = ref (side == WidgetSide.Left ? ref lastL : ref lastR);
            var g = Group(kind);
            if (islands && last is { } prev && prev != g) list.Add(IslandToken.Gap);
            list.Add(new IslandToken(kind));
            last = g;
        }
        return (left, right);
    }

    /// <summary>
    /// Pesos dos espaçadores invisíveis nas pontas que mantêm a pílula dos apps no centro da tela:
    /// o lado mais curto recebe a diferença.
    /// </summary>
    public static (double Left, double Right) Balance(double leftWeight, double rightWeight)
    {
        leftWeight = Math.Max(0, leftWeight);
        rightWeight = Math.Max(0, rightWeight);
        return (Math.Max(0, rightWeight - leftWeight), Math.Max(0, leftWeight - rightWeight));
    }

    /// <summary>
    /// Peso (em vagas de ícone) do espaço entre duas ilhas: a folga visível entre os vidros + o preenchimento interno
    /// das duas pílulas vizinhas.
    /// </summary>
    public static double GapWeight(double iconSize, double spacing, double padding)
    {
        double slot = Math.Max(1, iconSize + spacing);
        double visible = Math.Max(6, iconSize * 0.28);
        return (visible + 2 * Math.Max(0, padding)) / slot;
    }
}

/// <summary>Densidade do Dock (atalho para espaçamento + preenchimento), como no Spaces Dock.</summary>
public static class DockDensity
{
    public static readonly (string Name, double Spacing, double Padding)[] Presets =
    [
        ("Compact", 0, 4),
        ("Normal", 2, 7),
        ("Roomy", 6, 11),
    ];

    /// <summary>Índice do preset que bate com os valores atuais; -1 = personalizado.</summary>
    public static int IndexOf(double spacing, double padding)
    {
        for (int i = 0; i < Presets.Length; i++)
            if (Math.Abs(Presets[i].Spacing - spacing) < 0.5 && Math.Abs(Presets[i].Padding - padding) < 0.5) return i;
        return -1;
    }
}

/// <summary>Cores de alarme dos anéis de sistema: neutro no normal, amarelo sob carga, vermelho no extremo.</summary>
public static class StatAlarm
{
    public enum Metric { Load, Battery }

    /// <returns>0 = normal, 1 = atenção (amarelo), 2 = crítico (vermelho).</returns>
    public static int Level(Metric metric, double? value, bool discharging = true)
    {
        if (value is not { } v || double.IsNaN(v)) return 0;
        return metric switch
        {
            Metric.Load => v >= 95 ? 2 : v >= 80 ? 1 : 0,
            Metric.Battery => !discharging ? 0 : v <= 10 ? 2 : v <= 20 ? 1 : 0,
            _ => 0,
        };
    }
}

/// <summary>Modo do "Manter acordado".</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AwakeMode>))]
public enum AwakeMode
{
    /// <summary>Windows normal (proteção de tela, bloqueio, suspensão).</summary>
    Off,
    /// <summary>Tela sempre ligada e sem suspensão.</summary>
    ScreensOn,
    /// <summary>A tela pode apagar, mas o PC não suspende.</summary>
    ScreensOff,
}
