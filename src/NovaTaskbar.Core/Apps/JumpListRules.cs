using System.Text.Json;
using System.Text.RegularExpressions;

namespace NovaTaskbar.Core.Apps;

/// <summary>Navegador conhecido: onde ficam os perfis e qual argumento abre a janela anônima.</summary>
public sealed record BrowserInfo(string Name, string UserDataRelative, string PrivateArg, string PrivateLabel, bool HasProfiles);

/// <summary>Perfil de um navegador baseado no Chromium (pasta + nome que o usuário vê).</summary>
public sealed record BrowserProfile(string Directory, string Name);

/// <summary>
/// Regras do menu do app com ações próprias (ideia do CoolDock; implementação própria): recentes da Jump List do Windows,
/// janela anônima e "nova janela com perfil" nos navegadores. Puras e testáveis; a parte do Windows fica na camada Windows.
/// </summary>
public static partial class JumpListRules
{
    /// <summary>Pastas conhecidas do Windows usadas no AppID implícito ({GUID}\resto\do\caminho.exe).</summary>
    public static readonly (string Env, string Guid)[] KnownFolders =
    [
        ("ProgramFiles", "{6D809377-6AF0-444B-8957-A3773F02200E}"),
        ("ProgramFiles(x86)", "{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}"),
        ("System", "{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}"),
        ("SystemX86", "{D65231B0-B2F1-4857-A4CE-A8E7C6EA7D27}"),
        ("Windows", "{F38BF404-1D43-42F2-9305-67DE0B28FC23}"),
        ("LocalAppData", "{F1B32785-6FBA-4FCF-9D55-7B8E7F157091}"),
        ("AppData", "{3EB685DB-65F9-4CF6-A03A-E3EF65729F3D}"),
    ];

    /// <summary>
    /// Candidatos de AppUserModelID para ler a Jump List de um app de desktop sem AUMID explícito: o Windows usa o caminho do
    /// .exe com a pasta conhecida trocada pelo GUID dela. <paramref name="folders"/> = (caminho real da pasta, GUID).
    /// </summary>
    public static IReadOnlyList<string> ImplicitAppIds(string exePath, IEnumerable<(string Path, string Guid)> folders)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(exePath)) return list;
        string full = exePath.Trim();
        // As pastas mais longas primeiro (ex.: "C:\Windows\System32" antes de "C:\Windows").
        foreach (var (path, guid) in folders.Where(f => !string.IsNullOrEmpty(f.Path)).OrderByDescending(f => f.Path.Length))
        {
            string root = path.TrimEnd('\\') + "\\";
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                list.Add(guid + "\\" + full[root.Length..]);
                break;
            }
        }
        list.Add(full);
        return list;
    }

    private static readonly Dictionary<string, BrowserInfo> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome.exe"] = new("Chrome", @"Google\Chrome\User Data", "--incognito", "New incognito window", true),
        ["msedge.exe"] = new("Edge", @"Microsoft\Edge\User Data", "--inprivate", "New InPrivate window", true),
        ["brave.exe"] = new("Brave", @"BraveSoftware\Brave-Browser\User Data", "--incognito", "New private window", true),
        ["vivaldi.exe"] = new("Vivaldi", @"Vivaldi\User Data", "--incognito", "New private window", true),
        ["chromium.exe"] = new("Chromium", @"Chromium\User Data", "--incognito", "New incognito window", true),
        ["firefox.exe"] = new("Firefox", "", "-private-window", "New private window", false),
    };

    /// <summary>Navegador pelo nome do executável (null se não é um dos conhecidos).</summary>
    public static BrowserInfo? Browser(string? exePath) =>
        exePath is { Length: > 0 } && Browsers.TryGetValue(exePath.Trim().Split('\\', '/')[^1], out var b) ? b : null;

    [GeneratedRegex(@"^(Default|Profile \d{1,3}|Guest Profile|System Profile)$")]
    private static partial Regex SafeDir();

    /// <summary>
    /// Lê os perfis do arquivo "Local State" do Chromium (<c>profile.info_cache</c>). Só pastas com nome seguro (Default,
    /// Profile N), porque o nome vira argumento de linha de comando; nomes de exibição limpos e curtos.
    /// </summary>
    public static IReadOnlyList<BrowserProfile> ParseProfiles(string localStateJson)
    {
        var list = new List<BrowserProfile>();
        try
        {
            using var doc = JsonDocument.Parse(localStateJson, new JsonDocumentOptions { MaxDepth = 64 });
            if (!doc.RootElement.TryGetProperty("profile", out var p) || p.ValueKind != JsonValueKind.Object) return list;
            if (!p.TryGetProperty("info_cache", out var cache) || cache.ValueKind != JsonValueKind.Object) return list;
            foreach (var prop in cache.EnumerateObject())
            {
                if (!SafeDir().IsMatch(prop.Name) || prop.Name is "Guest Profile" or "System Profile") continue;
                string name = prop.Value.ValueKind == JsonValueKind.Object && prop.Value.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                    ? n.GetString() ?? prop.Name : prop.Name;
                name = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
                if (name.Length == 0) name = prop.Name;
                if (name.Length > 40) name = name[..40];
                list.Add(new BrowserProfile(prop.Name, name));
                if (list.Count >= 20) break;
            }
        }
        catch (JsonException) { }
        return list.OrderBy(x => x.Directory == "Default" ? 0 : 1).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Argumento seguro para abrir um perfil (null se a pasta não é das permitidas).</summary>
    public static string? ProfileArgument(string directory) =>
        SafeDir().IsMatch(directory) && directory is not ("Guest Profile" or "System Profile") ? $"--profile-directory={directory}" : null;

    /// <summary>Recentes: só arquivos/pastas locais (nada de rede), sem repetidos, no máximo <paramref name="max"/>.</summary>
    public static IReadOnlyList<string> CleanRecent(IEnumerable<string?> paths, int max = 10)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        foreach (var p in paths)
        {
            if (string.IsNullOrWhiteSpace(p) || p.StartsWith(@"\\", StringComparison.Ordinal) || p.Contains("://", StringComparison.Ordinal)) continue;
            if (p.Length < 3 || !char.IsAsciiLetter(p[0]) || p[1] != ':' || p[2] != '\\') continue;
            if (!seen.Add(p)) continue;
            list.Add(p);
            if (list.Count >= max) break;
        }
        return list;
    }
}
