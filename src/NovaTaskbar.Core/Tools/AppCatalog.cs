namespace NovaTaskbar.Core.Tools;

/// <summary>
/// Categorias do painel "Todos os apps". A ordem do enum é a ordem das seções: aplicativos em cima;
/// Painel de Controle e ferramentas do Windows por último (pedido do dono, 10/12/2026).
/// </summary>
public enum AppCategory { Recent, Internet, Productivity, Development, Creative, Media, Games, Other, System }

/// <summary>App do menu Iniciar: nome, atalho, pasta do menu (ex.: "Adobe"), executável de destino e data em que o atalho apareceu.</summary>
public sealed record CatalogApp(string Name, string Path, string? Folder, string? TargetExe, DateTime Installed);

/// <summary>
/// Organização do "Todos os apps": 1ª seção = instalados ou usados por último; depois categorias por palavras-chave
/// do nome, do executável e da pasta do menu Iniciar. Regras puras (testáveis).
/// </summary>
public static class AppCatalog
{
    /// <summary>Instalado há menos que isso conta como "recente" mesmo sem uso.</summary>
    public static readonly TimeSpan InstallWindow = TimeSpan.FromDays(30);
    public const int MaxRecent = 12;
    public const int MaxUsageEntries = 400;

    private static readonly (AppCategory Category, string[] Keys)[] Rules =
    [
        // Painel de Controle e derivados (ferramentas administrativas e do SDK do Windows): sempre na última seção.
        (AppCategory.System, ["control panel", "painel de controle", "windows tools", "ferramentas do windows", "administrative tools", "ferramentas administrativas",
            "computer management", "gerenciamento do computador", "event viewer", "visualizador de eventos", "task scheduler", "agendador de tarefas",
            "services", "serviços", "registry editor", "regedit", "editor do registro", "disk cleanup", "limpeza de disco", "defragment", "desfragmentar",
            "component services", "serviços de componentes", "odbc", "iscsi", "system information", "informações do sistema", "system configuration",
            "configuração do sistema", "resource monitor", "monitor de recursos", "performance monitor", "monitor de desempenho", "memory diagnostic",
            "diagnóstico de memória", "print management", "gerenciamento de impressão", "local security policy", "política de segurança local",
            "recovery drive", "unidade de recuperação", "windows defender firewall", "firewall", "application verifier", "debuggable package manager",
            "documentation for", "character map", "mapa de caracteres", "steps recorder", "windows fax", "xps viewer", "dfrgui", "msconfig",
            "command prompt for vctl", "developer command prompt", "developer powershell", "x64 native tools", "x86 native tools", "cross tools command prompt"]),
        (AppCategory.Games, ["steam", "epic games", "xbox", "gog galaxy", "battle.net", "ubisoft", "ea app", "riot", "minecraft", "roblox", "game", "jogo", "godot", "unity hub", "unreal"]),
        (AppCategory.Development, ["visual studio", "vs code", "code.exe", "vscode", "git ", "git bash", "github", "python", "node.js", "powershell", "terminal", "jetbrains", "intellij", "pycharm", "rider", "webstorm", "android studio", "docker", "wsl", "ubuntu", "command prompt", "prompt de comando", "developer", "sdk", "postman", "dbeaver", "sql", "cursor", "claude", "ollama", "rust", "cmake", "debug"]),
        (AppCategory.Creative, ["blender", "adobe", "photoshop", "illustrator", "premiere", "after effects", "lightroom", "corel", "gimp", "inkscape", "figma", "krita", "davinci", "obs studio", "audacity", "capcut", "canva", "affinity", "paint", "clipchamp", "hunyuan", "fl studio", "ableton", "reaper"]),
        (AppCategory.Internet, ["chrome", "edge", "firefox", "brave", "opera", "vivaldi", "discord", "telegram", "whatsapp", "slack", "teams", "zoom", "outlook", "thunderbird", "skype", "signal", "mail", "browser", "navegador", "filezilla", "putty", "anydesk", "teamviewer", "vpn"]),
        (AppCategory.Productivity, ["word", "excel", "powerpoint", "onenote", "office", "acrobat", "pdf", "libreoffice", "notepad", "bloco de notas", "notion", "obsidian", "evernote", "calendar", "calendário", "todo", "calculator", "calculadora", "sticky", "onedrive", "dropbox", "google drive"]),
        (AppCategory.Media, ["spotify", "vlc", "media player", "music", "música", "photos", "fotos", "itunes", "netflix", "plex", "kodi", "foobar", "winamp", "movies", "filmes", "camera", "câmera", "video", "vídeo"]),
        (AppCategory.System, ["control panel", "painel de controle", "settings", "configurações", "task manager", "gerenciador", "disk", "defrag", "computer management", "services", "registry", "regedit", "event viewer", "performance", "resource monitor", "system", "sistema", "recovery", "backup", "driver", "nvidia", "amd", "intel", "msi", "uninstall", "windows tools", "administrative", "accessibility", "acessibilidade", "magnifier", "narrator", "on-screen keyboard", "snipping", "remote desktop", "quick assist", "assistência rápida", "verifier", "component services", "odbc", "iscsi", "windows"]),
    ];

    /// <summary>Categoria do app. A pasta do menu Iniciar ("Windows Tools", "Accessibility"…) pesa junto com o nome e o executável.</summary>
    public static AppCategory Categorize(string name, string? folder, string? targetExe)
    {
        string text = $" {name} | {folder} | {System.IO.Path.GetFileName(targetExe ?? "")} ".ToLowerInvariant();
        foreach (var (category, keys) in Rules)
            foreach (var k in keys)
                if (text.Contains(k, StringComparison.Ordinal)) return category;
        return AppCategory.Other;
    }

    /// <summary>Chave de uso de um executável (caminho normalizado).</summary>
    public static string Key(string? exe) => (exe ?? "").Trim().Replace('/', '\\').ToLowerInvariant();

    /// <summary>Quando o app foi instalado ou usado por último (o mais recente dos dois); null = nenhum dos dois é recente.</summary>
    public static DateTime? LastActivity(CatalogApp app, IReadOnlyDictionary<string, DateTime> lastUsed, DateTime now)
    {
        DateTime? used = app.TargetExe is { Length: > 0 } exe && lastUsed.TryGetValue(Key(exe), out var u) ? u : null;
        DateTime? installed = now - app.Installed <= InstallWindow && app.Installed <= now ? app.Installed : null;
        if (used is null) return installed;
        if (installed is null) return used;
        return used > installed ? used : installed;
    }

    /// <summary>1ª seção: os apps instalados ou usados por último, do mais recente para o mais antigo.</summary>
    public static IReadOnlyList<CatalogApp> Recent(IEnumerable<CatalogApp> apps, IReadOnlyDictionary<string, DateTime> lastUsed, DateTime now, int max = MaxRecent) =>
        apps.Select(a => (App: a, At: LastActivity(a, lastUsed, now)))
            .Where(x => x.At is not null)
            .OrderByDescending(x => x.At)
            .ThenBy(x => x.App.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(max)
            .Select(x => x.App)
            .ToList();

    /// <summary>Seções: Recentes primeiro, depois as categorias na ordem do enum, cada uma em ordem alfabética. Seções vazias saem.</summary>
    public static IReadOnlyList<(AppCategory Category, IReadOnlyList<CatalogApp> Apps)> Sections(
        IReadOnlyList<CatalogApp> apps, IReadOnlyDictionary<string, DateTime> lastUsed, DateTime now)
    {
        var result = new List<(AppCategory, IReadOnlyList<CatalogApp>)>();
        var recent = Recent(apps, lastUsed, now);
        if (recent.Count > 0) result.Add((AppCategory.Recent, recent));
        foreach (var g in apps.GroupBy(a => Categorize(a.Name, a.Folder, a.TargetExe)).OrderBy(g => g.Key))
            result.Add((g.Key, g.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList()));
        return result;
    }

    /// <summary>Registra uso; devolve false se já foi registrado há pouco (evita gravar o arquivo a cada troca de janela).</summary>
    public static bool Touch(IDictionary<string, DateTime> lastUsed, string? exe, DateTime now, TimeSpan? throttle = null)
    {
        if (string.IsNullOrWhiteSpace(exe)) return false;
        string key = Key(exe);
        if (lastUsed.TryGetValue(key, out var prev) && now - prev < (throttle ?? TimeSpan.FromMinutes(5))) return false;
        lastUsed[key] = now;
        if (lastUsed.Count > MaxUsageEntries)
            foreach (var old in lastUsed.OrderBy(kv => kv.Value).Take(lastUsed.Count - MaxUsageEntries).Select(kv => kv.Key).ToList())
                lastUsed.Remove(old);
        return true;
    }
}
