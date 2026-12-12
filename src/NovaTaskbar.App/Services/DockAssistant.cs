using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using NovaTaskbar.Core.Assistant;
using NovaTaskbar.Core.Configuration;
using NovaTaskbar.Core.Widgets;

namespace NovaTaskbar.App.Services;

/// <summary>
/// O que o assistente (MCP) vê e pode mudar no Dock — sempre no UI thread, sempre passando pelo validador das
/// configurações. Nada de arquivos, comandos ou rede: só as ações abaixo.
/// </summary>
internal sealed class DockAssistant(SettingsService settings, Func<string, string?> pin, ILogger log) : IDockAssistantHost
{
    public bool AllowChanges => settings.Current.Assistant.Enabled && settings.Current.Assistant.AllowChanges;

    public JsonObject Snapshot()
    {
        var s = settings.Current;
        var pins = new JsonArray();
        foreach (var p in s.PinnedApps)
        {
            if (p.Folder is { } f)
                pins.Add(new JsonObject
                {
                    ["type"] = "folder", ["name"] = f.Name, ["color"] = f.Color,
                    ["apps"] = new JsonArray(f.Apps.Select(a => (JsonNode)new JsonObject { ["name"] = a.DisplayName, ["path"] = a.Path }).ToArray()),
                });
            else pins.Add(new JsonObject { ["type"] = "app", ["name"] = p.DisplayName, ["path"] = p.Path });
        }
        var widgets = new JsonArray();
        foreach (var w in s.Widgets.Items)
            widgets.Add(new JsonObject { ["kind"] = w.Kind.ToString(), ["enabled"] = w.Enabled, ["side"] = w.Side.ToString() });
        return new JsonObject
        {
            ["app"] = "CleanWinVista",
            ["changesAllowed"] = AllowChanges,
            ["mode"] = s.Mode.ToString(),
            ["activeProfile"] = s.ActiveProfile,
            ["profiles"] = new JsonArray(s.Profiles.Select(p => (JsonNode)JsonValue.Create(p.Name)!).ToArray()),
            ["pinned"] = pins,
            ["widgets"] = widgets,
            ["appearance"] = new JsonObject
            {
                ["material"] = s.Appearance.Material.ToString(), ["theme"] = s.Appearance.Theme.ToString(),
                ["cornerRadius"] = s.Appearance.CornerRadius, ["tintOpacity"] = s.Appearance.TintOpacity, ["tintColor"] = s.Appearance.TintColor,
                ["iconSize"] = s.Layout.IconSize, ["edge"] = s.Layout.Edge.ToString(),
            },
        };
    }

    private string? Change(string what, Action<DockSettings> change)
    {
        settings.Update(change);
        log.LogInformation("Assistente (MCP): {What}", what);
        return null;
    }

    public string? PinApp(string path)
    {
        string? error = pin(path.Trim());
        if (error is null) log.LogInformation("Assistente (MCP): fixou um app");
        return error;
    }

    public string? UnpinApp(string name)
    {
        var app = settings.Current.PinnedApps.FirstOrDefault(p => string.Equals(p.DisplayName, name.Trim(), StringComparison.CurrentCultureIgnoreCase));
        if (app is null) return "No pinned app or folder with that name";
        return Change("removeu um app", s => s.PinnedApps.RemoveAll(p => p.Id == app.Id));
    }

    public string? SetWidget(string kind, bool enabled)
    {
        if (!Enum.TryParse<WidgetKind>(kind.Trim(), ignoreCase: true, out var k) || !Enum.IsDefined(k)) return "Unknown widget";
        return Change($"widget {k} = {enabled}", s =>
        {
            var w = s.Widgets.Items.FirstOrDefault(x => x.Kind == k);
            if (w != null) w.Enabled = enabled;
        });
    }

    public string? SwitchProfile(string name)
    {
        if (!settings.Current.Profiles.Any(p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))) return "No profile with that name";
        bool ok = false;
        settings.Update(s => ok = DockProfiles.Switch(s, name.Trim()));
        if (ok) log.LogInformation("Assistente (MCP): trocou de perfil");
        return ok ? null : "Already the active profile";
    }

    public string? SetAppearance(JsonObject a)
    {
        GlassMaterial? material = null; ThemePreference? theme = null; DockEdge? edge = null;
        double? radius = null, opacity = null, icon = null; string? tint = null;
        foreach (var (key, node) in a)
        {
            if (node is not JsonValue v) return $"Invalid value for {key}";
            switch (key)
            {
                case "material" when v.TryGetValue(out string? m) && Enum.TryParse<GlassMaterial>(m, true, out var gm) && Enum.IsDefined(gm): material = gm; break;
                case "theme" when v.TryGetValue(out string? t) && Enum.TryParse<ThemePreference>(t, true, out var tp) && Enum.IsDefined(tp): theme = tp; break;
                case "edge" when v.TryGetValue(out string? e) && Enum.TryParse<DockEdge>(e, true, out var de) && Enum.IsDefined(de): edge = de; break;
                case "cornerRadius" when v.TryGetValue(out double r) && r is >= 0 and <= 40: radius = r; break;
                case "tintOpacity" when v.TryGetValue(out double o) && o is >= 0 and <= 1: opacity = o; break;
                case "iconSize" when v.TryGetValue(out double i) && i is >= 24 and <= 96: icon = i; break;
                case "tintColor" when v.TryGetValue(out string? c) && (c.Length == 0 || SettingsValidator.TryParseHexColor(c, out _, out _, out _)): tint = c; break;
                default: return $"Invalid value for {key}";
            }
        }
        if (a.Count == 0) return "Nothing to change";
        return Change("mudou a aparência", s =>
        {
            if (material is { } m) s.Appearance.Material = m;
            if (theme is { } t) s.Appearance.Theme = t;
            if (edge is { } e) s.Layout.Edge = e;
            if (radius is { } r) s.Appearance.CornerRadius = r;
            if (opacity is { } o) s.Appearance.TintOpacity = o;
            if (icon is { } i) s.Layout.IconSize = i;
            if (tint is { } c) s.Appearance.TintColor = c;
        });
    }
}
