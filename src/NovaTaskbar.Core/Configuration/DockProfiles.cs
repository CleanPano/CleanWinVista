using System.Text.Json;
using NovaTaskbar.Core.Widgets;

namespace NovaTaskbar.Core.Configuration;

/// <summary>
/// Perfis do Dock (ideia do CoolDock; implementação própria): cada perfil guarda os apps fixados (com pastas) e os widgets.
/// Trocar de perfil guarda o Dock atual no perfil ativo e carrega o outro. Regras puras, testáveis.
/// </summary>
public static class DockProfiles
{
    public const string DefaultName = "Main";

    private static T Copy<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, SettingsJson.Options), SettingsJson.Options)!;

    /// <summary>Primeiro uso: o Dock atual vira o perfil "Principal".</summary>
    public static void EnsureInitialized(DockSettings s, string defaultName = DefaultName)
    {
        if (s.Profiles.Count > 0 && s.Profiles.Any(p => p.Name == s.ActiveProfile)) return;
        if (s.Profiles.Count == 0)
            s.Profiles.Add(new DockProfile { Name = defaultName, PinnedApps = Copy(s.PinnedApps), Widgets = Copy(s.Widgets) });
        s.ActiveProfile = s.Profiles[0].Name;
    }

    /// <summary>Guarda o estado atual do Dock no perfil ativo.</summary>
    public static void SaveCurrent(DockSettings s)
    {
        EnsureInitialized(s);
        var p = s.Profiles.First(x => x.Name == s.ActiveProfile);
        p.PinnedApps = Copy(s.PinnedApps);
        p.Widgets = Copy(s.Widgets);
    }

    /// <summary>Troca para o perfil <paramref name="name"/>. false se não existe ou já é o ativo.</summary>
    public static bool Switch(DockSettings s, string name)
    {
        EnsureInitialized(s);
        var target = s.Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (target is null || target.Name == s.ActiveProfile) return false;
        SaveCurrent(s);
        s.PinnedApps = Copy(target.PinnedApps);
        if (target.Widgets != null) s.Widgets = Copy(target.Widgets);
        s.ActiveProfile = target.Name;
        return true;
    }

    /// <summary>Próximo (+1) ou anterior (−1) perfil, em volta. Null se houver só um.</summary>
    public static string? Neighbor(DockSettings s, int direction)
    {
        if (s.Profiles.Count < 2) return null;
        int i = Math.Max(0, s.Profiles.FindIndex(p => p.Name == s.ActiveProfile));
        int n = s.Profiles.Count;
        return s.Profiles[((i + Math.Sign(direction)) % n + n) % n].Name;
    }

    /// <summary>Cria um perfil novo, cópia do Dock atual, e passa a usá-lo. Devolve o nome final (único) ou null no limite.</summary>
    public static string? Create(DockSettings s, string name)
    {
        EnsureInitialized(s);
        if (s.Profiles.Count >= DockProfile.MaxProfiles) return null;
        string clean = UniqueName(s, SettingsValidator.CleanName(name, 40));
        SaveCurrent(s);
        s.Profiles.Add(new DockProfile { Name = clean, PinnedApps = Copy(s.PinnedApps), Widgets = Copy(s.Widgets) });
        s.ActiveProfile = clean;
        return clean;
    }

    public static bool Rename(DockSettings s, string oldName, string newName)
    {
        var p = s.Profiles.FirstOrDefault(x => x.Name == oldName);
        string clean = SettingsValidator.CleanName(newName, 40);
        if (p is null || clean.Length == 0) return false;
        if (s.Profiles.Any(x => x != p && string.Equals(x.Name, clean, StringComparison.OrdinalIgnoreCase))) return false;
        bool active = s.ActiveProfile == p.Name;
        p.Name = clean;
        if (active) s.ActiveProfile = clean;
        return true;
    }

    /// <summary>Apaga um perfil (nunca o último). Se era o ativo, passa para o primeiro que sobrou.</summary>
    public static bool Delete(DockSettings s, string name)
    {
        if (s.Profiles.Count < 2) return false;
        var p = s.Profiles.FirstOrDefault(x => x.Name == name);
        if (p is null) return false;
        bool active = s.ActiveProfile == p.Name;
        s.Profiles.Remove(p);
        if (active)
        {
            var next = s.Profiles[0];
            s.PinnedApps = Copy(next.PinnedApps);
            if (next.Widgets != null) s.Widgets = Copy(next.Widgets);
            s.ActiveProfile = next.Name;
        }
        return true;
    }

    private static string UniqueName(DockSettings s, string name)
    {
        if (name.Length == 0) name = "Profile";
        string candidate = name;
        for (int i = 2; s.Profiles.Any(p => string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase)); i++)
            candidate = $"{name} {i}";
        return candidate;
    }
}

/// <summary>Pastas de apps no Dock (ideia do CoolDock; implementação própria). Regras puras, testáveis.</summary>
public static class DockFolders
{
    /// <summary>Cores das pastas: neutra (vazio) e tons sóbrios que combinam com o vidro.</summary>
    public static readonly string[] Colors = ["", "#8E8E93", "#5E81AC", "#6A9F7A", "#C9A227", "#C46A5A", "#9A7BB8"];

    public static PinnedApp? Find(DockSettings s, string folderId) =>
        s.PinnedApps.FirstOrDefault(p => p.Folder?.Id == folderId);

    /// <summary>Cria uma pasta com o app <paramref name="app"/> no lugar onde ele estava (ou no fim). Devolve o id da pasta.</summary>
    public static string? CreateWith(DockSettings s, PinnedApp app, string name)
    {
        if (app.IsFolder || s.PinnedApps.Count(p => p.IsFolder) >= AppFolder.MaxFolders) return null;
        int at = s.PinnedApps.FindIndex(p => p.Id == app.Id);
        var copy = new PinnedApp { Path = app.Path, DisplayName = app.DisplayName, Id = app.Id };
        if (at >= 0) s.PinnedApps.RemoveAt(at); else at = s.PinnedApps.Count;
        var folder = new AppFolder { Name = SettingsValidator.CleanName(name, 40) is { Length: > 0 } n ? n : "Folder", Apps = [copy] };
        s.PinnedApps.Insert(Math.Min(at, s.PinnedApps.Count), new PinnedApp { Folder = folder, DisplayName = folder.Name, Id = "folder:" + folder.Id });
        return folder.Id;
    }

    /// <summary>Põe um app na pasta (tira do Dock, se estava fixado solto). false se a pasta está cheia ou já tem o app.</summary>
    public static bool Add(DockSettings s, string folderId, PinnedApp app)
    {
        var f = Find(s, folderId)?.Folder;
        if (f is null || app.IsFolder || f.Apps.Count >= AppFolder.MaxApps) return false;
        string id = SettingsValidator.MakeId(app.Path);
        if (f.Apps.Any(a => a.Id == id)) return false;
        s.PinnedApps.RemoveAll(p => !p.IsFolder && p.Id == id);
        f.Apps.Add(new PinnedApp { Path = app.Path, DisplayName = app.DisplayName, Id = id });
        return true;
    }

    /// <summary>Tira um app da pasta e o devolve ao Dock, logo depois da pasta. Pasta vazia some.</summary>
    public static bool MoveOut(DockSettings s, string folderId, string appId)
    {
        int at = s.PinnedApps.FindIndex(p => p.Folder?.Id == folderId);
        if (at < 0) return false;
        var f = s.PinnedApps[at].Folder!;
        var app = f.Apps.FirstOrDefault(a => a.Id == appId);
        if (app is null) return false;
        f.Apps.Remove(app);
        if (!s.PinnedApps.Any(p => p.Id == app.Id)) s.PinnedApps.Insert(at + 1, app);
        if (f.Apps.Count == 0) s.PinnedApps.RemoveAt(at);
        return true;
    }

    /// <summary>Desfaz a pasta: os apps voltam soltos para o Dock no lugar dela.</summary>
    public static bool Ungroup(DockSettings s, string folderId)
    {
        int at = s.PinnedApps.FindIndex(p => p.Folder?.Id == folderId);
        if (at < 0) return false;
        var apps = s.PinnedApps[at].Folder!.Apps.Where(a => !s.PinnedApps.Any(p => p.Id == a.Id)).ToList();
        s.PinnedApps.RemoveAt(at);
        s.PinnedApps.InsertRange(at, apps);
        return true;
    }

    public static bool Rename(DockSettings s, string folderId, string name)
    {
        var pin = Find(s, folderId);
        string clean = SettingsValidator.CleanName(name, 40);
        if (pin?.Folder is null || clean.Length == 0) return false;
        pin.Folder.Name = clean;
        pin.DisplayName = clean;
        return true;
    }

    public static bool SetColor(DockSettings s, string folderId, string color)
    {
        var f = Find(s, folderId)?.Folder;
        if (f is null || (color.Length > 0 && !SettingsValidator.TryParseHexColor(color, out _, out _, out _))) return false;
        f.Color = color;
        return true;
    }

    /// <summary>Assinatura do desenho do ícone da pasta (muda com a cor ou com os 4 primeiros apps).</summary>
    public static string IconSignature(AppFolder f) =>
        "cwvfolder:" + f.Color + "|" + string.Join("|", f.Apps.Take(4).Select(a => a.Path));
}
