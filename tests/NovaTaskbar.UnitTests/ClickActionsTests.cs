using NovaTaskbar.Core.Apps;
using NovaTaskbar.Core.Configuration;

namespace NovaTaskbar.UnitTests;

/// <summary>Lote A: ações de clique/rolagem configuráveis (ideia do Dash to Dock; implementação própria).</summary>
public class ClickActionsTests
{
    private static DockEntry Entry(params nint[] windows)
    {
        var e = new DockEntry { Key = "k", DisplayName = "A", IconPath = "", LaunchPath = @"C:\a\a.exe" };
        foreach (var h in windows) e.Windows.Add(new WindowInfo(h, 1, "t", "c", @"C:\a\a.exe", null, 0, 0, 0, true, false, false));
        return e;
    }

    [Fact]
    public void Smart_is_the_old_behavior()
    {
        var e = Entry(10, 11, 12);
        Assert.Equal(ClickPolicy.Decide(e, 10, true), ClickPolicy.Resolve(AppClickAction.Smart, e, 10, true));
    }

    [Fact]
    public void NotRunning_launches_only_for_opening_actions()
    {
        var e = Entry();
        Assert.Equal(ClickActionKind.Launch, ClickPolicy.Resolve(AppClickAction.CycleWindows, e, 0, true).Kind);
        Assert.Equal(ClickActionKind.Launch, ClickPolicy.Resolve(AppClickAction.FocusOrMinimize, e, 0, true).Kind);
        Assert.Equal(ClickActionKind.Launch, ClickPolicy.Resolve(AppClickAction.NewWindow, e, 0, true).Kind);
        Assert.Equal(ClickActionKind.None, ClickPolicy.Resolve(AppClickAction.Minimize, e, 0, true).Kind);
        Assert.Equal(ClickActionKind.None, ClickPolicy.Resolve(AppClickAction.Quit, e, 0, true).Kind);
        Assert.Equal(ClickActionKind.None, ClickPolicy.Resolve(AppClickAction.Nothing, e, 0, true).Kind);
    }

    [Fact]
    public void Running_actions()
    {
        var e = Entry(30, 10, 20); // ordem Z: 30 é a mais recente
        Assert.Equal(new ClickAction(ClickActionKind.Activate, 30), ClickPolicy.Resolve(AppClickAction.CycleWindows, e, 99, true)); // em segundo plano: traz a mais recente
        Assert.Equal(new ClickAction(ClickActionKind.Activate, 20), ClickPolicy.Resolve(AppClickAction.CycleWindows, e, 10, true)); // ativo: próxima na ordem estável
        Assert.Equal(ClickActionKind.MinimizeAll, ClickPolicy.Resolve(AppClickAction.Minimize, e, 99, true).Kind);
        Assert.Equal(ClickActionKind.MinimizeAll, ClickPolicy.Resolve(AppClickAction.FocusOrMinimize, e, 20, true).Kind);
        Assert.Equal(new ClickAction(ClickActionKind.Activate, 30), ClickPolicy.Resolve(AppClickAction.FocusOrMinimize, e, 99, true));
        Assert.Equal(ClickActionKind.CloseAll, ClickPolicy.Resolve(AppClickAction.Quit, e, 99, true).Kind);
        Assert.Equal(ClickActionKind.Launch, ClickPolicy.Resolve(AppClickAction.NewWindow, e, 99, true).Kind);
    }

    [Fact]
    public void Cycle_wraps_both_ways_in_stable_order()
    {
        var e = Entry(30, 10, 20);
        Assert.Equal((nint)20, ClickPolicy.Cycle(e, 10, +1));
        Assert.Equal((nint)10, ClickPolicy.Cycle(e, 30, +1));
        Assert.Equal((nint)30, ClickPolicy.Cycle(e, 10, -1));
        Assert.Equal((nint)10, ClickPolicy.Cycle(e, 77, +1)); // janela desconhecida → primeira
    }

    [Fact]
    public void Scroll_only_when_enabled_and_running()
    {
        Assert.Equal(ClickActionKind.None, ClickPolicy.Scroll(AppScrollAction.Nothing, Entry(10, 20), 10, 1).Kind);
        Assert.Equal(ClickActionKind.None, ClickPolicy.Scroll(AppScrollAction.CycleWindows, Entry(), 0, 1).Kind);
        Assert.Equal(new ClickAction(ClickActionKind.Activate, 20), ClickPolicy.Scroll(AppScrollAction.CycleWindows, Entry(10, 20), 10, 1));
        Assert.Equal(new ClickAction(ClickActionKind.Activate, 10), ClickPolicy.Scroll(AppScrollAction.CycleWindows, Entry(10, 20), 99, 1));
    }

    [Fact]
    public void Defaults_keep_previous_behavior_and_invalid_values_are_fixed()
    {
        var b = new BehaviorSettings();
        Assert.Equal(AppClickAction.Smart, b.ClickAction);
        Assert.Equal(AppClickAction.NewWindow, b.MiddleClickAction);
        Assert.Equal(AppScrollAction.Nothing, b.ScrollAction);
        var s = new DockSettings();
        s.Behavior.ClickAction = (AppClickAction)99;
        s.Behavior.ScrollAction = (AppScrollAction)99;
        SettingsValidator.Sanitize(s);
        Assert.Equal(AppClickAction.Smart, s.Behavior.ClickAction);
        Assert.Equal(AppScrollAction.Nothing, s.Behavior.ScrollAction);
    }
}
