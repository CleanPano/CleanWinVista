using System.Text.Json.Nodes;
using NovaTaskbar.Core.Apps;
using NovaTaskbar.Core.Assistant;
using NovaTaskbar.Core.Configuration;
using NovaTaskbar.Core.Imaging;
using NovaTaskbar.Core.Tools;
using NovaTaskbar.Core.Widgets;

namespace NovaTaskbar.UnitTests;

/// <summary>Ideias do CoolDock (implementação própria): perfis, pastas, backups, Jump Lists, widgets novos, MCP.</summary>
public class DockProfilesTests
{
    private static DockSettings WithApps(params string[] paths)
    {
        var s = new DockSettings();
        s.PinnedApps = paths.Select(p => new PinnedApp { Path = p, DisplayName = p, Id = SettingsValidator.MakeId(p) }).ToList();
        return s;
    }

    [Fact]
    public void EnsureInitialized_CreatesMainFromCurrentDock()
    {
        var s = WithApps("a.exe", "b.exe");
        DockProfiles.EnsureInitialized(s);
        Assert.Single(s.Profiles);
        Assert.Equal("Main", s.ActiveProfile);
        Assert.Equal(2, s.Profiles[0].PinnedApps.Count);
    }

    [Fact]
    public void Create_ThenSwitch_KeepsEachProfilesApps()
    {
        var s = WithApps("a.exe");
        Assert.Equal("Work", DockProfiles.Create(s, "Work"));
        s.PinnedApps.Add(new PinnedApp { Path = "c.exe", Id = "c.exe" });
        Assert.True(DockProfiles.Switch(s, "Main"));
        Assert.Single(s.PinnedApps);
        Assert.True(DockProfiles.Switch(s, "work")); // sem diferenciar maiúsculas
        Assert.Equal(2, s.PinnedApps.Count);
        Assert.False(DockProfiles.Switch(s, "Work")); // já é o ativo
        Assert.False(DockProfiles.Switch(s, "Nope"));
    }

    [Fact]
    public void Profiles_AreDeepCopies()
    {
        var s = WithApps("a.exe");
        DockProfiles.EnsureInitialized(s);
        s.PinnedApps[0].DisplayName = "changed";
        Assert.Equal("a.exe", s.Profiles[0].PinnedApps[0].DisplayName);
    }

    [Fact]
    public void Create_MakesUniqueNames_AndRespectsLimit()
    {
        var s = WithApps();
        Assert.Equal("Work", DockProfiles.Create(s, "Work"));
        Assert.Equal("work 2", DockProfiles.Create(s, "work"));
        while (s.Profiles.Count < DockProfile.MaxProfiles) DockProfiles.Create(s, "x");
        Assert.Null(DockProfiles.Create(s, "one more"));
    }

    [Fact]
    public void Neighbor_WrapsAround()
    {
        var s = WithApps();
        Assert.Null(DockProfiles.Neighbor(s, 1));
        DockProfiles.Create(s, "B");
        DockProfiles.Create(s, "C");
        Assert.Equal("Main", DockProfiles.Neighbor(s, 1));
        Assert.Equal("B", DockProfiles.Neighbor(s, -1));
    }

    [Fact]
    public void Delete_NeverRemovesLast_AndLoadsNextWhenActive()
    {
        var s = WithApps("a.exe");
        DockProfiles.EnsureInitialized(s);
        Assert.False(DockProfiles.Delete(s, "Main"));
        DockProfiles.Create(s, "Empty");
        s.PinnedApps.Clear();
        Assert.True(DockProfiles.Delete(s, "Empty"));
        Assert.Equal("Main", s.ActiveProfile);
        Assert.Single(s.PinnedApps);
    }

    [Fact]
    public void Rename_RejectsDuplicatesAndEmpty_AndFollowsActive()
    {
        var s = WithApps();
        DockProfiles.Create(s, "Work");
        Assert.False(DockProfiles.Rename(s, "Work", "main"));
        Assert.False(DockProfiles.Rename(s, "Work", "   "));
        Assert.True(DockProfiles.Rename(s, "Work", "Office"));
        Assert.Equal("Office", s.ActiveProfile);
    }
}

public class DockFoldersTests
{
    private static PinnedApp App(string p) => new() { Path = p, DisplayName = p, Id = SettingsValidator.MakeId(p) };

    [Fact]
    public void CreateWith_ReplacesAppInPlace()
    {
        var s = new DockSettings { PinnedApps = [App("a.exe"), App("b.exe"), App("c.exe")] };
        var id = DockFolders.CreateWith(s, s.PinnedApps[1], "Tools");
        Assert.NotNull(id);
        Assert.Equal(3, s.PinnedApps.Count);
        Assert.True(s.PinnedApps[1].IsFolder);
        Assert.Equal("Tools", s.PinnedApps[1].DisplayName);
        Assert.Equal("b.exe", s.PinnedApps[1].Folder!.Apps[0].Path);
    }

    [Fact]
    public void Add_TakesLooseAppOut_AndRefusesDuplicates()
    {
        var s = new DockSettings { PinnedApps = [App("a.exe"), App("b.exe")] };
        var id = DockFolders.CreateWith(s, s.PinnedApps[0], "F")!;
        Assert.True(DockFolders.Add(s, id, App("b.exe")));
        Assert.Single(s.PinnedApps);
        Assert.False(DockFolders.Add(s, id, App("b.exe")));
        Assert.Equal(2, DockFolders.Find(s, id)!.Folder!.Apps.Count);
    }

    [Fact]
    public void MoveOut_LastApp_RemovesFolder()
    {
        var s = new DockSettings { PinnedApps = [App("a.exe")] };
        var id = DockFolders.CreateWith(s, s.PinnedApps[0], "F")!;
        Assert.True(DockFolders.MoveOut(s, id, "a.exe"));
        Assert.Single(s.PinnedApps);
        Assert.False(s.PinnedApps[0].IsFolder);
    }

    [Fact]
    public void Ungroup_PutsAppsBackInPlace()
    {
        var s = new DockSettings { PinnedApps = [App("x.exe"), App("a.exe"), App("y.exe")] };
        var id = DockFolders.CreateWith(s, s.PinnedApps[1], "F")!;
        DockFolders.Add(s, id, App("b.exe"));
        Assert.True(DockFolders.Ungroup(s, id));
        Assert.Equal(["x.exe", "a.exe", "b.exe", "y.exe"], s.PinnedApps.Select(p => p.Path));
    }

    [Fact]
    public void SetColor_AcceptsHexOrEmptyOnly()
    {
        var s = new DockSettings { PinnedApps = [App("a.exe")] };
        var id = DockFolders.CreateWith(s, s.PinnedApps[0], "F")!;
        Assert.True(DockFolders.SetColor(s, id, "#5E81AC"));
        Assert.False(DockFolders.SetColor(s, id, "red; drop"));
        Assert.True(DockFolders.SetColor(s, id, ""));
        Assert.All(DockFolders.Colors.Where(c => c.Length > 0), c => Assert.True(SettingsValidator.TryParseHexColor(c, out _, out _, out _)));
    }

    [Fact]
    public void IconSignature_ChangesWithColorAndApps()
    {
        var f = new AppFolder { Apps = [App("a.exe")] };
        string a = DockFolders.IconSignature(f);
        f.Color = "#C46A5A";
        Assert.NotEqual(a, DockFolders.IconSignature(f));
    }

    [Fact]
    public void Validator_KeepsFolders_NoNesting_AndSanitizesProfiles()
    {
        var s = new DockSettings();
        var inner = new AppFolder { Name = "nested", Apps = [App("z.exe")] };
        s.PinnedApps =
        [
            new PinnedApp { Folder = new AppFolder { Name = "  Tools\u0007 ", Color = "bogus", Apps = [App("a.exe"), new PinnedApp { Folder = inner }] } },
        ];
        s.Profiles = [new DockProfile { Name = "" }, new DockProfile { Name = "Work" }, new DockProfile { Name = "work" }];
        SettingsValidator.Sanitize(s);
        var f = Assert.Single(s.PinnedApps).Folder!;
        Assert.Equal("Tools", f.Name);
        Assert.Equal("", f.Color);
        Assert.All(f.Apps, a => Assert.False(a.IsFolder));
        Assert.Equal(1, s.Profiles.Count(p => p.Name.Equals("work", StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain(s.Profiles, p => p.Name.Length == 0);
    }
}

public class SettingsBackupTests
{
    [Fact]
    public void BackupName_RoundTrips()
    {
        var t = new DateTime(2026, 12, 12, 8, 30, 5);
        string name = SettingsStore.BackupName(t);
        Assert.Equal("settings-20261212-083005.json", name);
        Assert.Equal(t, SettingsStore.ParseBackupTime(name));
        Assert.Null(SettingsStore.ParseBackupTime("settings.json"));
        Assert.Null(SettingsStore.ParseBackupTime("settings-2026-bad.json"));
    }

    [Fact]
    public void Export_ThenTryReadFile_RoundTrips()
    {
        string dir = Path.Combine(Path.GetTempPath(), "cwv-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var s = new DockSettings { PinnedApps = [new PinnedApp { Path = @"C:\Tools\a.exe", Id = @"c:\tools\a.exe", DisplayName = "A" }] };
            string file = Path.Combine(dir, "export.json");
            SettingsStore.Export(s, file);
            Assert.True(SettingsStore.TryReadFile(file, out var back, out _));
            Assert.Equal(1, SettingsStore.Summarize(back!).Apps);

            File.WriteAllText(Path.Combine(dir, "bad.json"), "{ not json");
            Assert.False(SettingsStore.TryReadFile(Path.Combine(dir, "bad.json"), out _, out _));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class JumpListRulesTests
{
    [Fact]
    public void ImplicitAppIds_UsesLongestKnownFolder()
    {
        var folders = new[] { (@"C:\Program Files", "{PF}"), (@"C:\Program Files\Common", "{COMMON}") };
        var ids = JumpListRules.ImplicitAppIds(@"C:\Program Files\Common\app.exe", folders);
        Assert.Equal([@"{COMMON}\app.exe", @"C:\Program Files\Common\app.exe"], ids);
        Assert.Equal([@"D:\x.exe"], JumpListRules.ImplicitAppIds(@"D:\x.exe", folders));
    }

    [Theory]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", "--incognito")]
    [InlineData(@"C:\Program Files (x86)\Microsoft\Edge\Application\MSEDGE.EXE", "--inprivate")]
    [InlineData(@"C:\Program Files\Mozilla Firefox\firefox.exe", "-private-window")]
    public void Browser_KnownExecutables(string exe, string arg) => Assert.Equal(arg, JumpListRules.Browser(exe)!.PrivateArg);

    [Fact]
    public void Browser_UnknownIsNull() => Assert.Null(JumpListRules.Browser(@"C:\Windows\notepad.exe"));

    [Fact]
    public void ParseProfiles_OnlySafeDirectories()
    {
        const string json = """
            {"profile":{"info_cache":{
              "Default":{"name":"Pessoal"},
              "Profile 2":{"name":"Trabalho"},
              "Guest Profile":{"name":"Guest"},
              "--evil":{"name":"x"},
              "Profile 3":{"name":"\u0007"}
            }}}
            """;
        var list = JumpListRules.ParseProfiles(json);
        Assert.Equal(["Default", "Profile 3", "Profile 2"], list.Select(p => p.Directory));
        Assert.Equal("Profile 3", list[1].Name); // nome só de controle vira o nome da pasta
        Assert.Empty(JumpListRules.ParseProfiles("not json"));
    }

    [Fact]
    public void ProfileArgument_RejectsUnsafe()
    {
        Assert.Equal("--profile-directory=Profile 2", JumpListRules.ProfileArgument("Profile 2"));
        Assert.Null(JumpListRules.ProfileArgument("Default --disable-web-security"));
        Assert.Null(JumpListRules.ProfileArgument("Guest Profile"));
    }

    [Fact]
    public void CleanRecent_LocalOnly_NoDuplicates_Max()
    {
        var list = JumpListRules.CleanRecent([@"C:\a.txt", @"c:\A.TXT", @"\\server\share\b.txt", "https://x/y", null, "relative.txt", @"D:\c.txt"], 10);
        Assert.Equal([@"C:\a.txt", @"D:\c.txt"], list);
        Assert.Equal(2, JumpListRules.CleanRecent(Enumerable.Range(0, 5).Select(i => $@"C:\{i}.txt"), 2).Count);
    }
}

public class HabitAndTempoTests
{
    private static readonly DateTime Today = new(2026, 12, 12);

    [Fact]
    public void Streak_CountsBackFromToday_UnfinishedTodayDoesNotBreak()
    {
        var h = new Habit { Name = "Read" };
        HabitRules.Toggle(h, Today.AddDays(-1));
        HabitRules.Toggle(h, Today.AddDays(-2));
        Assert.Equal(2, HabitRules.Streak(h, Today));
        HabitRules.Toggle(h, Today);
        Assert.Equal(3, HabitRules.Streak(h, Today));
        Assert.Equal(1, HabitRules.DoneToday([h, new Habit()], Today));
        HabitRules.Toggle(h, Today); // desmarca
        Assert.False(HabitRules.IsDone(h, Today));
    }

    [Fact]
    public void Week_HasSevenDaysEndingToday()
    {
        var h = new Habit();
        HabitRules.Toggle(h, Today);
        var w = HabitRules.Week(h, Today);
        Assert.Equal(7, w.Length);
        Assert.True(w[6]);
        Assert.False(w[0]);
    }

    [Fact]
    public void Toggle_DropsVeryOldDays()
    {
        var h = new Habit { Done = [HabitRules.Day(Today.AddDays(-Habit.KeepDays - 10))] };
        HabitRules.Toggle(h, Today);
        Assert.Equal([HabitRules.Day(Today)], h.Done);
    }

    [Fact]
    public void Tempo_ClampIntervalAccent()
    {
        Assert.Equal(TempoRules.MinBpm, TempoRules.ClampBpm(1));
        Assert.Equal(TempoRules.MaxBpm, TempoRules.ClampBpm(999));
        Assert.Equal(500, TempoRules.Interval(120).TotalMilliseconds, 3);
        Assert.True(TempoRules.IsAccent(0, 4));
        Assert.False(TempoRules.IsAccent(1, 4));
        Assert.False(TempoRules.IsAccent(0, 1));
    }

    [Fact]
    public void TapTempo_AveragesTaps()
    {
        var t0 = new DateTime(2026, 1, 1);
        Assert.Null(TempoRules.TapTempo([t0]));
        var taps = Enumerable.Range(0, 4).Select(i => t0.AddMilliseconds(i * 500)).ToList();
        Assert.Equal(120, TempoRules.TapTempo(taps));
    }

    [Fact]
    public void ClickWav_IsRiffWave()
    {
        var wav = TempoRules.ClickWav(accent: true);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal(wav.Length - 8, BitConverter.ToInt32(wav, 4));
    }
}

public class TodoistAndHomeAssistantTests
{
    [Fact]
    public void ParseTasks_ResultsOrArray()
    {
        const string v1 = """{"results":[{"id":"6X7","content":"Pay bill","priority":4,"due":{"string":"today"}},{"id":"bad id!","content":"x"}]}""";
        var a = TodoistRules.ParseTasks(v1);
        var t = Assert.Single(a);
        Assert.Equal("Pay bill", t.Content);
        Assert.Single(TodoistRules.ParseTasks("""[{"id":"1","content":"Call"}]"""));
        Assert.Empty(TodoistRules.ParseTasks("oops"));
    }

    [Fact]
    public void Todoist_SafeIdAndBody()
    {
        Assert.True(TodoistRules.IsSafeId("6Xf8_a-1"));
        Assert.False(TodoistRules.IsSafeId("../etc"));
        Assert.Equal("""{"text":"Buy milk \u0022now\u0022"}""", TodoistRules.QuickAddBody("  Buy milk \"now\" "));
    }

    [Theory]
    [InlineData("https://ha.example.com", true)]
    [InlineData("http://192.168.1.10:8123", true)]
    [InlineData("http://homeassistant.local:8123", true)]
    [InlineData("http://10.0.0.5", true)]
    [InlineData("http://example.com", false)]
    [InlineData("http://8.8.8.8", false)]
    [InlineData("https://user:pw@ha.example.com", false)]
    [InlineData("https://ha.example.com/api/states", false)]
    [InlineData("ftp://192.168.1.2", false)]
    [InlineData("", false)]
    public void IsAllowedBase(string url, bool ok) => Assert.Equal(ok, HomeAssistantRules.IsAllowedBase(url, out _));

    [Fact]
    public void Entities_ParseAndServices()
    {
        Assert.True(HomeAssistantRules.IsEntityId("light.living_room"));
        Assert.False(HomeAssistantRules.IsEntityId("light/../x"));
        var e = HomeAssistantRules.ParseState("""{"entity_id":"lock.front","state":"locked","attributes":{"friendly_name":"Front door"}}""")!;
        Assert.Equal("Front door", e.Name);
        Assert.True(HomeAssistantRules.NeedsConfirmation(e.Domain));
        Assert.False(HomeAssistantRules.IsOn(e));
        Assert.False(string.IsNullOrEmpty(HomeAssistantRules.Service(e)));
        Assert.Null(HomeAssistantRules.ParseState("""{"entity_id":"nope","state":"on"}"""));
    }

    [Fact]
    public void Redact_RemovesUserAndTokens()
    {
        string text = @"C:\Users\Joao\AppData\x.log user Joao token ghp_abcdefghijklmnopqrstuvwxyz123456 Authorization: Bearer abc.def.ghijklmnop {""token"":""s3cr3t""}";
        string r = DiagnosticsRules.Redact(text, @"C:\Users\Joao", "Joao");
        Assert.DoesNotContain("Joao", r);
        Assert.DoesNotContain("ghp_", r);
        Assert.DoesNotContain("abc.def", r);
        Assert.DoesNotContain("s3cr3t", r);
        Assert.Contains("%USERPROFILE%", r);
    }
}

public class AiProvidersTests
{
    [Fact]
    public void ParseCopilot_PremiumAndChat()
    {
        const string json = """{"quota_reset_date":"2027-01-01","quota_snapshots":{"premium_interactions":{"percent_remaining":70,"unlimited":false},"chat":{"unlimited":true}}}""";
        var u = AiUsageParser.ParseCopilot(json);
        Assert.True(u.Ok);
        Assert.Equal(30, u.Session!.Value.Percent, 3);
        Assert.Null(u.Week);
        Assert.False(AiUsageParser.ParseCopilot("{}").Ok);
    }

    [Fact]
    public void Gemini_TokenExpiryAndQuota()
    {
        var now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);
        Assert.Equal("ya29", AiUsageParser.GeminiToken("""{"access_token":"ya29","expiry_date":1800000600000}""", now));
        Assert.Null(AiUsageParser.GeminiToken("""{"access_token":"ya29","expiry_date":1799999999000}""", now));
        Assert.Equal("my-proj", AiUsageParser.GeminiProject("""{"cloudaicompanionProject":{"id":"my-proj"}}"""));
        Assert.Null(AiUsageParser.GeminiProject("""{"cloudaicompanionProject":"bad\"proj"}"""));
        Assert.Equal("{}", AiUsageParser.GeminiQuotaBody(null));

        var u = AiUsageParser.ParseGemini("""{"buckets":[{"modelId":"gemini-2.5-pro","remainingFraction":0.25},{"modelId":"gemini-2.5-flash","remainingFraction":0.9}]}""");
        Assert.Equal(75, u.Session!.Value.Percent, 3);
        Assert.Equal(10, u.Week!.Value.Percent, 3);
    }
}

public class FolderIconTests
{
    [Fact]
    public void Compose_ReturnsSquareBgra_AndDrawsBackground()
    {
        var icon = (Enumerable.Repeat((byte)255, 8 * 8 * 4).ToArray(), 8, 8);
        var big = (Enumerable.Repeat((byte)255, 48 * 48 * 4).ToArray(), 48, 48);
        var px = FolderIcon.Compose(64, 94, 129, 172, 0.8, [icon, big]); // pequeno (amplia) e grande (reduz)
        Assert.Equal(64 * 64 * 4, px.Length);
        Assert.True(px[(32 * 64 + 2) * 4 + 3] > 0); // borda esquerda no meio: fundo
        Assert.Equal(0, px[3]);                     // canto arredondado: transparente
    }
}

public class McpServerTests
{
    private sealed class FakeHost : IDockAssistantHost
    {
        public bool AllowChanges { get; set; }
        public List<string> Calls { get; } = new();
        public JsonObject Snapshot() => new() { ["profile"] = "Main" };
        public string? PinApp(string path) { Calls.Add("pin " + path); return null; }
        public string? UnpinApp(string name) { Calls.Add("unpin " + name); return null; }
        public string? SetWidget(string kind, bool enabled) { Calls.Add($"widget {kind} {enabled}"); return null; }
        public string? SwitchProfile(string name) => "No such profile";
        public string? SetAppearance(JsonObject changes) => null;
    }

    private static JsonObject Call(McpServer s, string json) => JsonNode.Parse(s.Handle(json)!)!.AsObject();

    [Fact]
    public void Initialize_And_ListTools()
    {
        var s = new McpServer(new FakeHost(), "1.0");
        var init = Call(s, """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}""");
        Assert.Equal("cleanwinvista", (string?)init["result"]!["serverInfo"]!["name"]);
        Assert.Null(s.Handle("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));
        var tools = Call(s, """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""")["result"]!["tools"]!.AsArray();
        Assert.Contains(tools, t => (string?)t!["name"] == "get_dock");
        Assert.True((bool)tools.First(t => (string?)t!["name"] == "get_dock")!["annotations"]!["readOnlyHint"]!);
    }

    [Fact]
    public void Changes_RefusedUntilAllowed()
    {
        var host = new FakeHost();
        var s = new McpServer(host, "1.0");
        const string pin = """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"pin_app","arguments":{"path":"C:\\x.exe"}}}""";
        Assert.True((bool)Call(s, pin)["result"]!["isError"]!);
        Assert.Empty(host.Calls);
        host.AllowChanges = true;
        Assert.False((bool)Call(s, pin)["result"]!["isError"]!);
        Assert.Equal(@"pin C:\x.exe", Assert.Single(host.Calls));
    }

    [Fact]
    public void GetDock_WorksReadOnly_AndHostErrorsSurface()
    {
        var host = new FakeHost();
        var s = new McpServer(host, "1.0");
        var r = Call(s, """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"get_dock"}}""");
        Assert.Contains("Main", (string?)r["result"]!["content"]![0]!["text"]);
        host.AllowChanges = true;
        var p = Call(s, """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"switch_profile","arguments":{"name":"X"}}}""");
        Assert.True((bool)p["result"]!["isError"]!);
    }

    [Fact]
    public void Errors_ParseUnknownMethodToolAndSize()
    {
        var s = new McpServer(new FakeHost(), "1.0");
        Assert.Equal(-32700, (int)Call(s, "{oops")["error"]!["code"]!);
        Assert.Equal(-32601, (int)Call(s, """{"jsonrpc":"2.0","id":6,"method":"shell/exec"}""")["error"]!["code"]!);
        Assert.Equal(-32602, (int)Call(s, """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"rm"}}""")["error"]!["code"]!);
        Assert.Equal(-32600, (int)Call(s, new string(' ', McpServer.MaxLineLength + 1))["error"]!["code"]!);
    }
}
