using NovaTaskbar.Core.Configuration;
using NovaTaskbar.Core.Layout;
using NovaTaskbar.Core.Widgets;

namespace NovaTaskbar.UnitTests;

/// <summary>Lotes D–G: visibilidade avançada, Dock fixo, monitores e itens extras.</summary>
public class DockExtrasTests
{
    private static readonly ForegroundApp App = new("notepad.exe", "Notepad", false, false, false);
    private static readonly ForegroundApp Desktop = new(null, "Progman", false, true, false);

    [Fact]
    public void DodgeWindows_hides_only_when_window_touches_dock()
    {
        Assert.True(DockVisibilityRules.ShouldHide(DockVisibility.DodgeWindows, App, false, false, fgOverlapsDock: true));
        Assert.False(DockVisibilityRules.ShouldHide(DockVisibility.DodgeWindows, App, false, false, fgOverlapsDock: false));
        Assert.False(DockVisibilityRules.ShouldHide(DockVisibility.DodgeWindows, Desktop, false, false, fgOverlapsDock: true));
        Assert.False(DockVisibilityRules.ShouldHide(DockVisibility.DodgeWindows, App, pointerNear: true, false, fgOverlapsDock: true));
        Assert.True(DockVisibilityRules.ShouldHide(DockVisibility.Smart, App, false, false)); // modos antigos intactos
    }

    [Fact]
    public void Overlaps()
    {
        Assert.True(DockVisibilityRules.Overlaps((0, 0, 100, 100), (50, 50, 150, 150)));
        Assert.False(DockVisibilityRules.Overlaps((0, 0, 100, 100), (100, 0, 200, 100))); // só encostando na borda não conta
    }

    [Fact]
    public void Reveal_delay()
    {
        var t = new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);
        Assert.True(DockVisibilityRules.RevealAllowed(t, t, TimeSpan.Zero));
        Assert.False(DockVisibilityRules.RevealAllowed(t, t.AddMilliseconds(200), TimeSpan.FromMilliseconds(300)));
        Assert.True(DockVisibilityRules.RevealAllowed(t, t.AddMilliseconds(300), TimeSpan.FromMilliseconds(300)));
    }

    [Theory]
    [InlineData(DockEdge.Bottom, 0, 980, 1920, 1040)]
    [InlineData(DockEdge.Top, 0, 0, 1920, 60)]
    [InlineData(DockEdge.Left, 0, 0, 60, 1040)]
    [InlineData(DockEdge.Right, 1860, 0, 1920, 1040)]
    public void Reserved_strip(DockEdge edge, int l, int t, int r, int b) =>
        Assert.Equal((l, t, r, b), DockVisibilityRules.ReservedStrip(edge, (0, 0, 1920, 1040), 60));

    [Fact]
    public void New_settings_defaults_and_clamps()
    {
        var b = new BehaviorSettings();
        Assert.Equal(0, b.RevealDelayMs);
        Assert.Equal(700, b.HideDelayMs);   // o atraso que o Dock já usava
        Assert.Equal(-1, b.MonitorIndex);
        Assert.False(b.ReserveSpace);
        Assert.False(b.AppHotkeys);
        var s = new DockSettings();
        s.Behavior.RevealDelayMs = 99999;
        s.Behavior.HideDelayMs = -3;
        s.Behavior.MonitorIndex = 77;
        SettingsValidator.Sanitize(s);
        Assert.Equal(2000, s.Behavior.RevealDelayMs);
        Assert.Equal(0, s.Behavior.HideDelayMs);
        Assert.Equal(-1, s.Behavior.MonitorIndex);
    }

    [Fact]
    public void New_widgets_exist_and_drives_is_contextual()
    {
        var w = new WidgetSettings();
        foreach (var k in new[] { WidgetKind.Trash, WidgetKind.Drives, WidgetKind.AllApps })
            Assert.Contains(w.Items, i => i.Kind == k && i.Enabled); // ligados no padrão de fábrica (Dock do dono, 10/12/2026)
        Assert.True(WidgetSettings.IsContextual(WidgetKind.Drives));
        Assert.False(WidgetSettings.IsContextual(WidgetKind.Trash));
    }
}
