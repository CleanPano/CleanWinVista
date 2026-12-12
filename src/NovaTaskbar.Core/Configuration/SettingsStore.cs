using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NovaTaskbar.Core.Configuration;

public sealed record SettingsLoadResult(DockSettings Settings, IReadOnlyList<string> Issues, bool RecoveredFromCorruption, bool CreatedNew);

/// <summary>
/// Persistência JSON versionada: escrita atômica (arquivo temporário + substituição),
/// cópia .bak da última versão boa, migração de esquema e recuperação de arquivo corrompido.
/// </summary>
public sealed class SettingsStore
{
    public const long MaxFileBytes = 1024 * 1024; // 1 MB: configuração legítima é muito menor

    private readonly object _gate = new();

    public SettingsStore(string filePath)
    {
        FilePath = filePath;
    }

    public string FilePath { get; }
    public string BackupPath => FilePath + ".bak";

    public SettingsLoadResult Load()
    {
        lock (_gate)
        {
            if (!File.Exists(FilePath))
            {
                // Tenta o backup antes de criar padrões (ex.: queda de energia durante a troca de arquivos).
                if (File.Exists(BackupPath) && TryRead(BackupPath, out var fromBak, out var bakIssues))
                    return new SettingsLoadResult(fromBak!, [.. bakIssues, "restaurado do backup"], true, false);
                return new SettingsLoadResult(new DockSettings(), [], false, true);
            }

            if (TryRead(FilePath, out var s, out var issues))
                return new SettingsLoadResult(s!, issues, false, false);

            // Arquivo principal corrompido: preserva uma cópia para diagnóstico e tenta o backup.
            PreserveCorrupt(FilePath);
            if (File.Exists(BackupPath) && TryRead(BackupPath, out var fromBak2, out var bakIssues2))
                return new SettingsLoadResult(fromBak2!, [.. issues, .. bakIssues2, "restaurado do backup"], true, false);

            return new SettingsLoadResult(new DockSettings(), [.. issues, "padrões restaurados"], true, false);
        }
    }

    public void Save(DockSettings settings)
    {
        lock (_gate)
        {
            string? dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string json = JsonSerializer.Serialize(settings, SettingsJson.Options);
            string tmp = FilePath + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var w = new StreamWriter(fs, new UTF8Encoding(false)))
            {
                w.Write(json);
                w.Flush();
                fs.Flush(flushToDisk: true);
            }

            if (File.Exists(FilePath))
                File.Replace(tmp, FilePath, BackupPath, ignoreMetadataErrors: true);
            else
                File.Move(tmp, FilePath);
            TryDatedBackup(json, DateTime.Now, force: false);
        }
    }

    // ---------------- Cópias com data (ideia do CoolDock: "restaurar backup com prévia"; implementação própria)

    public const int MaxDatedBackups = 15;
    public static readonly TimeSpan DatedBackupEvery = TimeSpan.FromHours(6);
    private const string BackupPrefix = "settings-";

    public string BackupDirectory => Path.Combine(Path.GetDirectoryName(FilePath) ?? ".", "backups");

    /// <summary>Guarda uma cópia com data (no máximo uma a cada 6 h, salvo <paramref name="force"/>) e mantém só as 15 mais novas.</summary>
    public string? SaveDatedBackup(DockSettings settings, bool force = true)
    {
        lock (_gate) return TryDatedBackup(JsonSerializer.Serialize(settings, SettingsJson.Options), DateTime.Now, force);
    }

    private string? TryDatedBackup(string json, DateTime now, bool force)
    {
        try
        {
            Directory.CreateDirectory(BackupDirectory);
            var existing = ListBackups();
            if (!force && existing.Count > 0 && now - existing[0].Time < DatedBackupEvery) return null;
            string name = BackupName(now);
            string path = Path.Combine(BackupDirectory, name);
            for (int i = 2; File.Exists(path); i++) path = Path.Combine(BackupDirectory, Path.GetFileNameWithoutExtension(name) + "-" + i + ".json");
            File.WriteAllText(path, json, new UTF8Encoding(false));
            foreach (var old in ListBackups().Skip(MaxDatedBackups))
                try { File.Delete(old.Path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return path;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public static string BackupName(DateTime time) => $"{BackupPrefix}{time:yyyyMMdd-HHmmss}.json";

    /// <summary>Data de uma cópia pelo nome do arquivo (null se o nome não é de backup).</summary>
    public static DateTime? ParseBackupTime(string fileName)
    {
        string n = Path.GetFileNameWithoutExtension(fileName);
        if (!n.StartsWith(BackupPrefix, StringComparison.Ordinal) || n.Length < BackupPrefix.Length + 15) return null;
        return DateTime.TryParseExact(n.Substring(BackupPrefix.Length, 15), "yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var t) ? t : null;
    }

    /// <summary>Cópias com data, a mais nova primeiro.</summary>
    public IReadOnlyList<(string Path, DateTime Time)> ListBackups()
    {
        if (!Directory.Exists(BackupDirectory)) return [];
        return Directory.EnumerateFiles(BackupDirectory, BackupPrefix + "*.json")
            .Select(p => (Path: p, Time: ParseBackupTime(p)))
            .Where(x => x.Time is not null)
            .Select(x => (x.Path, Time: x.Time!.Value))
            .OrderByDescending(x => x.Time).ThenByDescending(x => x.Path, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Lê um arquivo exportado ou uma cópia com data (validado como qualquer configuração).</summary>
    public static bool TryReadFile(string path, out DockSettings? settings, out List<string> issues) => TryRead(path, out settings, out issues);

    /// <summary>Exporta a configuração atual para um arquivo escolhido pelo usuário (escrita atômica).</summary>
    public static void Export(DockSettings settings, string path)
    {
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, SettingsJson.Options), new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Resumo de uma configuração para a prévia antes de restaurar ("12 apps, 2 pastas, 9 widgets…").</summary>
    public static (int Apps, int Folders, int Widgets, IReadOnlyList<string> Profiles) Summarize(DockSettings s) =>
        (s.PinnedApps.Count(p => !p.IsFolder) + s.PinnedApps.Where(p => p.IsFolder).Sum(p => p.Folder!.Apps.Count),
         s.PinnedApps.Count(p => p.IsFolder),
         s.Widgets.Items.Count(w => w.Enabled),
         s.Profiles.Select(p => p.Name).ToList());

    /// <summary>Lê e valida um JSON de qualquer origem (inclusive importação). Nunca lança por conteúdo inválido.</summary>
    public static bool TryParse(string json, out DockSettings? settings, out List<string> issues)
    {
        issues = new List<string>();
        settings = null;
        try
        {
            var node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
                MaxDepth = 16,
            });
            if (node is not JsonObject obj) { issues.Add("raiz do JSON não é um objeto"); return false; }

            int version = obj.TryGetPropertyValue("schemaVersion", out var v) && v is JsonValue jv && jv.TryGetValue(out int iv) ? iv : 0;
            if (version > DockSettings.CurrentSchemaVersion)
            {
                issues.Add($"schemaVersion {version} é mais nova que a suportada ({DockSettings.CurrentSchemaVersion})");
                return false;
            }
            SettingsMigrations.Migrate(obj, version, issues);

            settings = obj.Deserialize<DockSettings>(SettingsJson.Options);
            if (settings is null) { issues.Add("conteúdo vazio"); return false; }
            issues.AddRange(SettingsValidator.Sanitize(settings));
            return true;
        }
        catch (JsonException ex)
        {
            issues.Add("JSON inválido: " + ex.Message);
            return false;
        }
        catch (InvalidOperationException ex)
        {
            issues.Add("JSON inválido: " + ex.Message);
            return false;
        }
    }

    private static bool TryRead(string path, out DockSettings? settings, out List<string> issues)
    {
        settings = null;
        try
        {
            var info = new FileInfo(path);
            if (info.Length > MaxFileBytes) { issues = ["arquivo de configuração grande demais"]; return false; }
            return TryParse(File.ReadAllText(path, Encoding.UTF8), out settings, out issues);
        }
        catch (IOException ex) { issues = ["erro de leitura: " + ex.Message]; return false; }
        catch (UnauthorizedAccessException ex) { issues = ["sem permissão: " + ex.Message]; return false; }
    }

    private static void PreserveCorrupt(string path)
    {
        try
        {
            string dest = $"{path}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Copy(path, dest, overwrite: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Migrações de esquema em JSON bruto (antes da desserialização).</summary>
public static class SettingsMigrations
{
    public static void Migrate(JsonObject obj, int fromVersion, List<string> issues)
    {
        if (fromVersion < 1)
        {
            // v0 = arquivo sem schemaVersion (pré-lançamento). Nada a renomear; apenas carimba a versão.
            issues.Add("migrado de esquema 0 para 1");
        }
        obj["schemaVersion"] = DockSettings.CurrentSchemaVersion;
    }
}
