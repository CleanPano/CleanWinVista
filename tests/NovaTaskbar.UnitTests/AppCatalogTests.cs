using NovaTaskbar.Core.Tools;

namespace NovaTaskbar.UnitTests;

public class AppCatalogTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 20, 0, 0);
    private static CatalogApp App(string name, string exe, int installedDaysAgo = 400, string? folder = null) =>
        new(name, $@"C:\Start\{name}.lnk", folder, exe, Now.AddDays(-installedDaysAgo));

    [Theory]
    [InlineData("Google Chrome", null, @"C:\chrome.exe", AppCategory.Internet)]
    [InlineData("Visual Studio Code", null, @"C:\Code.exe", AppCategory.Development)]
    [InlineData("Blender 5.3", "Blender Foundation", @"C:\blender.exe", AppCategory.Creative)]
    [InlineData("Excel", null, @"C:\EXCEL.EXE", AppCategory.Productivity)]
    [InlineData("Spotify", null, @"C:\Spotify.exe", AppCategory.Media)]
    [InlineData("Steam", null, @"C:\steam.exe", AppCategory.Games)]
    [InlineData("Disk Cleanup", "Windows Tools", @"C:\cleanmgr.exe", AppCategory.System)]
    [InlineData("Windows Media Player", null, @"C:\wmplayer.exe", AppCategory.Media)]
    [InlineData("Zebra Label", null, @"C:\zebra.exe", AppCategory.Other)]
    [InlineData("Control Panel", "Windows Tools", @"C:\control.exe", AppCategory.System)]
    [InlineData("Developer Command Prompt for VS 2022", "Visual Studio 2022", @"C:\cmd.exe", AppCategory.System)]
    [InlineData("Event Viewer", "Windows Tools", @"C:\eventvwr.exe", AppCategory.System)]
    public void Categorize_ByNameFolderAndExe(string name, string? folder, string exe, AppCategory expected) =>
        Assert.Equal(expected, AppCatalog.Categorize(name, folder, exe));

    [Fact]
    public void Recent_MixesNewInstallsAndLastUsed_NewestFirst()
    {
        var apps = new[]
        {
            App("Old unused", @"C:\a.exe"),
            App("Installed yesterday", @"C:\b.exe", installedDaysAgo: 1),
            App("Used an hour ago", @"C:\C.exe"),
            App("Installed long ago", @"C:\d.exe", installedDaysAgo: 90),
        };
        var used = new Dictionary<string, DateTime> { [AppCatalog.Key(@"C:\c.exe")] = Now.AddHours(-1) };
        var recent = AppCatalog.Recent(apps, used, Now);
        Assert.Equal(new[] { "Used an hour ago", "Installed yesterday" }, recent.Select(a => a.Name));
    }

    [Fact]
    public void Sections_RecentFirst_ThenCategoriesInOrder()
    {
        var apps = new[] { App("Steam", @"C:\steam.exe", 2), App("Chrome", @"C:\chrome.exe"), App("Zebra", @"C:\z.exe") };
        var sections = AppCatalog.Sections(apps, new Dictionary<string, DateTime>(), Now);
        Assert.Equal(new[] { AppCategory.Recent, AppCategory.Internet, AppCategory.Games, AppCategory.Other }, sections.Select(s => s.Category));
        Assert.Equal("Steam", sections[0].Apps.Single().Name);
    }

    [Fact]
    public void Sections_ControlPanelToolsComeLast()
    {
        var apps = new[] { App("Control Panel", @"C:\control.exe", folder: "Windows Tools"), App("Zebra", @"C:\z.exe"), App("Chrome", @"C:\chrome.exe") };
        var sections = AppCatalog.Sections(apps, new Dictionary<string, DateTime>(), Now);
        Assert.Equal(AppCategory.System, sections[^1].Category);
        Assert.Equal(AppCategory.Internet, sections[0].Category);
    }

    [Fact]
    public void Touch_Throttles_AndCaps()
    {
        var used = new Dictionary<string, DateTime>();
        Assert.True(AppCatalog.Touch(used, @"C:\X.exe", Now));
        Assert.False(AppCatalog.Touch(used, @"c:\x.exe", Now.AddMinutes(1)));
        Assert.True(AppCatalog.Touch(used, @"C:\X.exe", Now.AddMinutes(10)));
        Assert.False(AppCatalog.Touch(used, null, Now));
        for (int i = 0; i < AppCatalog.MaxUsageEntries + 20; i++) AppCatalog.Touch(used, $@"C:\{i}.exe", Now.AddSeconds(i));
        Assert.Equal(AppCatalog.MaxUsageEntries, used.Count);
    }
}
