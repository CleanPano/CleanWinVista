using System.Numerics;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Ellipse = Microsoft.UI.Xaml.Shapes.Ellipse;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using PenLineCap = Microsoft.UI.Xaml.Media.PenLineCap;
using NovaTaskbar.App.Widgets;
using NovaTaskbar.Core.Widgets;
using NovaTaskbar.Windows.Agents;

namespace NovaTaskbar.App.Dock;

/// <summary>
/// Selos de agentes de IA (ideia do Spaces Dock): os hooks do Claude Code avisam o Dock pelo pipe local e o ícone do
/// terminal onde o agente roda ganha um selo — girando (trabalhando), pulsando (esperando você) ou ✓ (terminou).
/// </summary>
public sealed partial class DockWindow
{
    private readonly AgentBoard _agents = new();
    private AgentPipeServer? _agentPipe;
    private DispatcherQueueTimer? _agentTimer;

    /// <summary>Liga o canal dos agentes (uma vez, na abertura do Dock).</summary>
    private void StartAgents()
    {
        if (_agentPipe != null) return;
        var ui = DispatcherQueue;
        _agentPipe = new AgentPipeServer(m => ui.TryEnqueue(() =>
        {
            try { if (_agents.Apply(m, DateTime.UtcNow)) UpdateBadges(); }
            catch (Exception ex) { _log.LogError(ex, "Selos de agentes: falha ao atualizar"); } // callback do DispatcherQueue: não pode escapar
        }), _log);
        _agentTimer = ui.CreateTimer();
        _agentTimer.Interval = TimeSpan.FromSeconds(30);
        _agentTimer.Tick += (_, _) =>
        {
            try { _agents.Expire(DateTime.UtcNow); UpdateBadges(); } // ✓ e "trabalhando" vencidos somem
            catch (Exception ex) { _log.LogError(ex, "Selos de agentes: falha ao atualizar"); }
        };
        _agentTimer.Start();
    }

    private nint _lastTouchedForeground;

    /// <summary>Registra o app em primeiro plano como usado agora (seção "Recentes" do Todos os apps).</summary>
    private void TouchForegroundApp()
    {
        try { TouchForegroundAppCore(); }
        catch (Exception ex) { _log.LogWarning(ex, "Uso de apps: falha ao registrar"); }
    }

    private void TouchForegroundAppCore()
    {
        var fg = _tracker.Foreground;
        if (fg == 0 || fg == _lastTouchedForeground) return;
        _lastTouchedForeground = fg;
        var w = _tracker.Windows.FirstOrDefault(x => x.Handle == fg);
        if (w?.ExePath is not { Length: > 0 } exe) return;
        var store = _widgets.Context.Store;
        if (AppCatalogUsage.ShouldTouch(store.Data.AppLastUsed, exe))
            store.Update(d => NovaTaskbar.Core.Tools.AppCatalog.Touch(d.AppLastUsed, exe, DateTime.Now));
    }

    /// <summary>Recalcula o selo de cada app (chamado em cada sincronização e a cada evento de agente).</summary>
    private void UpdateBadges()
    {
        if (_agents.Count == 0 && !_items.Any(v => v.Badge != null)) return;
        bool enabled = _settings.Current.Widgets.AgentBadges;
        var now = DateTime.UtcNow;
        foreach (var v in _items)
        {
            if (v.Entry is null) continue;
            var pids = v.Entry.Windows.Select(w => w.ProcessId).ToHashSet();
            if (v.Entry.IsActive) _agents.Acknowledge(pids, now); // olhou o terminal: o ✓ some
            var state = enabled && pids.Count > 0 ? _agents.For(pids, now) : AgentState.Idle;
            if (state == AgentState.Idle && v.Badge is null) continue;
            v.Badge ??= new AgentBadgeView(v.Root, _p.BaseIconSize, _reduceMotion);
            v.Badge.Set(state);
        }
    }
}

/// <summary>Consulta sem gravar: evita escrever o arquivo de dados a cada troca de janela.</summary>
internal static class AppCatalogUsage
{
    public static bool ShouldTouch(IDictionary<string, DateTime> lastUsed, string exe) =>
        !lastUsed.TryGetValue(NovaTaskbar.Core.Tools.AppCatalog.Key(exe), out var prev) || DateTime.Now - prev >= TimeSpan.FromMinutes(5);
}

/// <summary>Selo monocromático no canto do ícone: anel girando / ponto pulsando / ✓.</summary>
internal sealed class AgentBadgeView
{
    private readonly Grid _root;
    private readonly Path _arc;
    private readonly Ellipse _dot;
    private readonly FontIcon _check;
    private readonly bool _reduceMotion;
    private AgentState _state = AgentState.Idle;

    public AgentBadgeView(Grid host, double iconSize, bool reduceMotion)
    {
        _reduceMotion = reduceMotion;
        double d = Math.Round(Math.Max(12, iconSize * 0.42));
        var ink = Palette.Brush(Palette.Ink);
        _root = new Grid
        {
            Width = d, Height = d,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -d * 0.22, -d * 0.22, 0),
            Visibility = Visibility.Collapsed, IsHitTestVisible = false,
        };
        _root.Children.Add(new Ellipse { Width = d, Height = d, Fill = Palette.Brush(Palette.Background), Stroke = Palette.Brush(Palette.Mix(Palette.Ink, 0.35)), StrokeThickness = 1 });
        double r = d / 2, t = Math.Max(1.6, d * 0.13);
        _arc = new Path
        {
            Width = d, Height = d, Stroke = ink, StrokeThickness = t,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Data = GeometryBuilder.Arc(r, r - t * 1.6, 0, Math.PI * 1.35),
        };
        _dot = new Ellipse { Width = d * 0.42, Height = d * 0.42, Fill = ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _check = new FontIcon { Glyph = "", FontSize = d * 0.6, Foreground = ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _root.Children.Add(_arc);
        _root.Children.Add(_dot);
        _root.Children.Add(_check);
        host.Children.Add(_root);
    }

    public void Set(AgentState state)
    {
        if (state == _state) return;
        _state = state;
        _root.Visibility = state == AgentState.Idle ? Visibility.Collapsed : Visibility.Visible;
        _arc.Visibility = state == AgentState.Working ? Visibility.Visible : Visibility.Collapsed;
        _dot.Visibility = state == AgentState.Waiting ? Visibility.Visible : Visibility.Collapsed;
        _check.Visibility = state == AgentState.Done ? Visibility.Visible : Visibility.Collapsed;

        var arc = ElementCompositionPreview.GetElementVisual(_arc);
        var dot = ElementCompositionPreview.GetElementVisual(_dot);
        arc.StopAnimation("RotationAngleInDegrees");
        dot.StopAnimation("Opacity");
        if (_reduceMotion) return;
        var comp = arc.Compositor;
        if (state == AgentState.Working)
        {
            arc.CenterPoint = new Vector3((float)(_root.Width / 2), (float)(_root.Height / 2), 0);
            var spin = comp.CreateScalarKeyFrameAnimation();
            spin.InsertKeyFrame(0f, 0f);
            spin.InsertKeyFrame(1f, 360f, comp.CreateLinearEasingFunction());
            spin.Duration = TimeSpan.FromSeconds(1.1);
            spin.IterationBehavior = AnimationIterationBehavior.Forever;
            arc.StartAnimation("RotationAngleInDegrees", spin);
        }
        else if (state == AgentState.Waiting)
        {
            var pulse = comp.CreateScalarKeyFrameAnimation();
            var ease = comp.CreateCubicBezierEasingFunction(new Vector2(0.45f, 0f), new Vector2(0.55f, 1f));
            pulse.InsertKeyFrame(0f, 1f);
            pulse.InsertKeyFrame(0.5f, 0.25f, ease);
            pulse.InsertKeyFrame(1f, 1f, ease);
            pulse.Duration = TimeSpan.FromSeconds(1.2);
            pulse.IterationBehavior = AnimationIterationBehavior.Forever;
            dot.StartAnimation("Opacity", pulse);
        }
    }
}
