using NovaTaskbar.Core.Widgets;

namespace NovaTaskbar.UnitTests;

/// <summary>Ilha dinâmica: prioridade dos estados, "terminou" temporário, carência da música e formato da contagem.</summary>
public class IslandTests
{
    [Theory]
    [InlineData(false, false, false, IslandMode.Clock)]
    [InlineData(false, false, true, IslandMode.Media)]
    [InlineData(false, true, true, IslandMode.Focus)]
    [InlineData(true, true, true, IslandMode.Timer)]
    [InlineData(true, false, false, IslandMode.Timer)]
    public void Pick_follows_priority(bool timer, bool focus, bool media, IslandMode expected) =>
        Assert.Equal(expected, IslandRules.Pick(timer, focus, media));

    [Fact]
    public void Done_state_holds_then_expires()
    {
        var done = new DateTime(2026, 12, 9, 10, 0, 0);
        Assert.True(IslandRules.CountdownActive(true, null, done));
        Assert.False(IslandRules.CountdownActive(false, null, done));
        Assert.True(IslandRules.CountdownActive(false, done, done.AddSeconds(9)));
        Assert.False(IslandRules.CountdownActive(false, done, done.Add(IslandRules.DoneHold)));
    }

    [Fact]
    public void Media_grace_after_pause()
    {
        var t = new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);
        Assert.True(IslandRules.MediaActive(true, true, DateTime.MinValue, t));
        Assert.True(IslandRules.MediaActive(true, false, t, t.AddSeconds(5)));
        Assert.False(IslandRules.MediaActive(true, false, t, t.Add(IslandRules.PauseGrace)));
        Assert.False(IslandRules.MediaActive(false, true, t, t)); // sem sessão nunca aparece
    }

    [Theory]
    [InlineData(0, "00:00")]
    [InlineData(0.2, "00:01")]
    [InlineData(59, "00:59")]
    [InlineData(600, "10:00")]
    [InlineData(3725, "1:02:05")]
    [InlineData(-5, "00:00")]
    public void Countdown_format(double seconds, string expected) =>
        Assert.Equal(expected, IslandRules.Countdown(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Island_is_new_and_off_by_default_with_fixed_width()
    {
        var w = new WidgetSettings();
        Assert.Contains(w.Items, i => i.Kind == WidgetKind.Island && !i.Enabled);
        Assert.False(WidgetSettings.IsContextual(WidgetKind.Island)); // sempre visível quando ligada (mostra a hora)
        Assert.Equal(3.6, w.WidthInSlots(WidgetKind.Island));
    }
}
