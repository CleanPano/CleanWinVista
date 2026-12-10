using NovaTaskbar.Core.Configuration;
using NovaTaskbar.Core.Widgets;

namespace NovaTaskbar.UnitTests;

/// <summary>Ideias do Spaces Dock: ilhas, densidade, alarmes, selos de agentes e limites de IA.</summary>
public class SpacesDockTests
{
    [Fact]
    public void Plan_SplitsSides_AndGapsBetweenFamilies()
    {
        var (left, right) = DockIslands.Plan(
        [
            (WidgetKind.Media, WidgetSide.Left),
            (WidgetKind.AiLimits, WidgetSide.Right),
            (WidgetKind.Stats, WidgetSide.Right),
            (WidgetKind.Battery, WidgetSide.Right),
            (WidgetKind.Volume, WidgetSide.Right),
            (WidgetKind.Awake, WidgetSide.Right),
        ], islands: true);

        Assert.Equal(new[] { new IslandToken(WidgetKind.Media) }, left);
        Assert.Equal(new[]
        {
            new IslandToken(WidgetKind.AiLimits), IslandToken.Gap,
            new IslandToken(WidgetKind.Stats), new IslandToken(WidgetKind.Battery), IslandToken.Gap,
            new IslandToken(WidgetKind.Volume), new IslandToken(WidgetKind.Awake),
        }, right);
    }

    [Fact]
    public void Plan_WithoutIslands_HasNoGaps()
    {
        var (_, right) = DockIslands.Plan([(WidgetKind.Media, WidgetSide.Right), (WidgetKind.Clock, WidgetSide.Right)], islands: false);
        Assert.DoesNotContain(right, t => t.IsGap);
    }

    [Theory]
    [InlineData(4, 2, 0, 2)]
    [InlineData(1, 5, 4, 0)]
    [InlineData(3, 3, 0, 0)]
    public void Balance_PadsTheShorterSide(double l, double r, double padL, double padR)
    {
        var (a, b) = DockIslands.Balance(l, r);
        Assert.Equal(padL, a);
        Assert.Equal(padR, b);
        Assert.Equal(l + a, r + b);
    }

    [Fact]
    public void GapWeight_LeavesVisibleSpaceBetweenGlass()
    {
        double w = DockIslands.GapWeight(35, 2, 7);
        double px = w * 37 - 2 * 7;
        Assert.InRange(px, 6, 14);
    }

    [Fact]
    public void Density_FindsPresetOrCustom()
    {
        Assert.Equal(1, DockDensity.IndexOf(2, 7));      // padrão de fábrica = Normal
        Assert.Equal(0, DockDensity.IndexOf(0, 4));
        Assert.Equal(-1, DockDensity.IndexOf(3, 9));
    }

    [Theory]
    [InlineData(50, 0)]
    [InlineData(80, 1)]
    [InlineData(94.9, 1)]
    [InlineData(95, 2)]
    public void Alarm_Load(double v, int level) => Assert.Equal(level, StatAlarm.Level(StatAlarm.Metric.Load, v));

    [Fact]
    public void Alarm_Battery_OnlyWhileDischarging()
    {
        Assert.Equal(2, StatAlarm.Level(StatAlarm.Metric.Battery, 8));
        Assert.Equal(1, StatAlarm.Level(StatAlarm.Metric.Battery, 18));
        Assert.Equal(0, StatAlarm.Level(StatAlarm.Metric.Battery, 8, discharging: false));
        Assert.Equal(0, StatAlarm.Level(StatAlarm.Metric.Load, null));
    }

    [Fact]
    public void Seed_TurnsOnNewWidgets_PlayerOnTheLeft()
    {
        var s = new DockSettings();
        s.Widgets.SeedSpacesDock();
        var items = s.Widgets.Items;
        Assert.Equal(WidgetSide.Left, items.First(i => i.Kind == WidgetKind.Media).Side);
        Assert.All(new[] { WidgetKind.Stats, WidgetKind.AiLimits, WidgetKind.Brightness, WidgetKind.Awake },
            k => Assert.True(items.First(i => i.Kind == k).Enabled));
        Assert.False(items.First(i => i.Kind == WidgetKind.System).Enabled);
        int vol = items.FindIndex(i => i.Kind == WidgetKind.Volume);
        Assert.Equal(WidgetKind.Brightness, items[vol + 1].Kind);
        Assert.Equal(WidgetKind.Awake, items[vol + 2].Kind);
        Assert.Empty(s.Widgets.Sanitize());
    }

    [Fact]
    public void Side_And_Awake_RoundTripAsStrings()
    {
        var s = new DockSettings();
        s.Widgets.Items[0].Side = WidgetSide.Left;
        s.Widgets.AwakeMode = AwakeMode.ScreensOff;
        string json = System.Text.Json.JsonSerializer.Serialize(s);
        Assert.Contains("\"Left\"", json);
        Assert.Contains("\"ScreensOff\"", json);
        var back = System.Text.Json.JsonSerializer.Deserialize<DockSettings>(json)!;
        Assert.Equal(WidgetSide.Left, back.Widgets.Items[0].Side);
        Assert.Equal(AwakeMode.ScreensOff, back.Widgets.AwakeMode);
    }

    [Fact]
    public void Widths_FollowCounts()
    {
        var w = new WidgetSettings();
        Assert.Equal(0.15 + 0.95 * 4, w.WidthInSlots(WidgetKind.Stats), 6);
        w.StatGpu = false;
        Assert.Equal(0.15 + 0.95 * 3, w.WidthInSlots(WidgetKind.Stats), 6);
        w.AiCodex = false;
        Assert.Equal(0.15 + 0.95, w.WidthInSlots(WidgetKind.AiLimits), 6);
        w.PlayerControls = false;
        Assert.Equal(3.2, w.WidthInSlots(WidgetKind.Media));
    }

    // ---------------- agentes

    [Fact]
    public void AgentMessage_ValidatesInput()
    {
        Assert.True(AgentMessage.TryParse("v1\tabc-123\tworking\t100,200,3", out var m));
        Assert.Equal("abc-123", m.Session);
        Assert.Equal(new[] { 100, 200 }, m.Pids); // PIDs ≤ 4 (sistema) são descartados
        Assert.False(AgentMessage.TryParse("v1\tabc\trm -rf\t1", out _));
        Assert.False(AgentMessage.TryParse("v1\ta b\tworking\t", out _));
        Assert.False(AgentMessage.TryParse("v2\tabc\tworking\t", out _));
        Assert.False(AgentMessage.TryParse(new string('x', 5000), out _));
        Assert.True(AgentMessage.TryParse(new AgentMessage("s1", "done", [42]).Format(), out var round));
        Assert.Equal("done", round.State);
    }

    [Fact]
    public void Board_PicksMostUrgent_AndExpires()
    {
        var board = new AgentBoard();
        var t = new DateTime(2026, 12, 10, 12, 0, 0);
        board.Apply(new("a", "working", [10, 20]), t);
        board.Apply(new("b", "waiting", [30, 20]), t);
        Assert.Equal(AgentState.Waiting, board.For([20], t));
        Assert.Equal(AgentState.Working, board.For([10], t));
        Assert.Equal(AgentState.Idle, board.For([99], t));

        board.Apply(new("b", "done", []), t); // sem PIDs: mantém os anteriores
        Assert.Equal(AgentState.Working, board.For([20], t));
        Assert.Equal(AgentState.Done, board.For([30], t));

        Assert.True(board.Acknowledge([30], t));
        Assert.Equal(AgentState.Idle, board.For([30], t));

        Assert.Equal(AgentState.Idle, board.For([10], t + AgentBoard.WorkingStale + TimeSpan.FromSeconds(1)));
        board.Apply(new("a", "end", []), t);
        Assert.Equal(AgentState.Idle, board.For([10], t));
    }

    [Fact]
    public void Board_LimitsSessions()
    {
        var board = new AgentBoard();
        var t = DateTime.UtcNow;
        for (int i = 0; i < AgentBoard.MaxSessions + 10; i++) board.Apply(new($"s{i}", "working", [100 + i]), t.AddSeconds(i));
        Assert.Equal(AgentBoard.MaxSessions, board.Count);
        Assert.Equal(AgentState.Idle, board.For([100], t)); // a mais antiga saiu
    }

    // ---------------- limites de IA

    [Fact]
    public void ClaudeToken_ReadsAndRejectsExpired()
    {
        var now = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        static string Creds(long ms) => """{"claudeAiOauth":{"accessToken":"tok","expiresAt":""" + ms + "}}";
        string ok = Creds(now.AddHours(1).ToUnixTimeMilliseconds());
        string old = Creds(now.AddHours(-1).ToUnixTimeMilliseconds());
        Assert.Equal("tok", AiUsageParser.ClaudeToken(ok, now));
        Assert.Null(AiUsageParser.ClaudeToken(old, now));
        Assert.Null(AiUsageParser.ClaudeToken("not json", now));
        Assert.Null(AiUsageParser.ClaudeToken("{}", now));
    }

    [Fact]
    public void ParseClaude_ReadsBothWindows()
    {
        var u = AiUsageParser.ParseClaude("""{"five_hour":{"utilization":23.5,"resets_at":"2026-12-10T15:00:00+00:00"},"seven_day":{"utilization":61,"resets_at":null},"seven_day_opus":null}""");
        Assert.True(u.Ok);
        Assert.Equal(23.5, u.Session!.Value.Percent);
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 15, 0, 0, TimeSpan.Zero), u.Session.Value.ResetsAt);
        Assert.Equal(61, u.Week!.Value.Percent);
        Assert.False(AiUsageParser.ParseClaude("{}").Ok);
        Assert.False(AiUsageParser.ParseClaude("<html>").Ok);
    }

    [Fact]
    public void ParseCodex_ReadsResetAtOrAfter()
    {
        var now = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        var u = AiUsageParser.ParseCodex("""{"plan_type":"plus","rate_limit":{"primary_window":{"used_percent":12,"reset_after_seconds":3600},"secondary_window":{"used_percent":140,"reset_at":1765400000}}}""", now);
        Assert.True(u.Ok);
        Assert.Equal(12, u.Session!.Value.Percent);
        Assert.Equal(now.AddHours(1), u.Session.Value.ResetsAt);
        Assert.Equal(100, u.Week!.Value.Percent); // limitado a 100 %
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1765400000), u.Week.Value.ResetsAt);
    }

    [Fact]
    public void CodexToken_ReadsTokenAndAccount()
    {
        var t = AiUsageParser.CodexToken("""{"OPENAI_API_KEY":null,"tokens":{"access_token":"abc","account_id":"acc"}}""");
        Assert.Equal(("abc", "acc"), t!.Value);
        Assert.Null(AiUsageParser.CodexToken("""{"tokens":{}}"""));
    }

    [Fact]
    public void Until_IsShort()
    {
        var now = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal("2 h 05 min", AiUsageParser.Until(now.AddMinutes(125), now));
        Assert.Equal("3 d 0 h", AiUsageParser.Until(now.AddDays(3), now));
        Assert.Equal("1 min", AiUsageParser.Until(now.AddSeconds(10), now));
        Assert.Equal("", AiUsageParser.Until(null, now));
    }
}
