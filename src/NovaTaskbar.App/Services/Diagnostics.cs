using System.IO.Compression;
using System.Text;
using NovaTaskbar.Core.Tools;

namespace NovaTaskbar.App.Services;

/// <summary>
/// "Exportar diagnóstico" (ideia do CoolDock; implementação própria): um .zip local com os logs dos últimos dias, a
/// configuração e um resumo do sistema, para anexar num relato de bug. Nada é enviado. Fica de fora: chaves (secrets.bin),
/// histórico do clipboard, notas, tarefas e o resto dos dados dos widgets; nome de usuário e tokens são apagados do texto.
/// </summary>
internal static class Diagnostics
{
    public static string Export(AppPaths paths, string destinationFolder)
    {
        Directory.CreateDirectory(destinationFolder);
        string zip = Path.Combine(destinationFolder, $"CleanWinVista-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string user = Environment.UserName;
        string Clean(string t) => DiagnosticsRules.Redact(t, profile, user);

        using (var fs = new FileStream(zip, FileMode.CreateNew, FileAccess.Write))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            void Add(string name, string text)
            {
                var e = archive.CreateEntry(name, CompressionLevel.Optimal);
                using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
                w.Write(text);
            }

            Add("system.txt", Clean(SystemSummary()));
            if (ReadShared(paths.SettingsFile, 1024 * 1024) is { } settings) Add("settings.json", Clean(settings));
            if (Directory.Exists(paths.LogDirectory))
                foreach (var log in new DirectoryInfo(paths.LogDirectory).GetFiles("*.log").OrderByDescending(f => f.LastWriteTimeUtc).Take(3))
                    if (ReadShared(log.FullName, 6 * 1024 * 1024) is { } text) Add("logs/" + log.Name, Clean(text));
            Add("README.txt", "CleanWinVista diagnostics. Logs, settings and a system summary only. User name, home folder and anything that looks like a token were removed. Nothing was uploaded.\n");
        }
        return zip;
    }

    private static string? ReadShared(string path, long max)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > max) return null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(fs, Encoding.UTF8);
            return r.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string SystemSummary()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"App: CleanWinVista {typeof(Diagnostics).Assembly.GetName().Version}");
        sb.AppendLine($"OS: {Environment.OSVersion.VersionString} ({System.Runtime.InteropServices.RuntimeInformation.OSArchitecture})");
        sb.AppendLine($".NET: {Environment.Version}");
        sb.AppendLine($"Process: {(Environment.Is64BitProcess ? "64-bit" : "32-bit")}, {Environment.ProcessorCount} logical CPUs");
        try
        {
            var monitors = NovaTaskbar.Windows.Interop.NativeMethods.MonitorsLeftToRight();
            sb.AppendLine($"Monitors: {monitors.Count}");
            foreach (var m in monitors)
            {
                var mi = new NovaTaskbar.Windows.Interop.NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NovaTaskbar.Windows.Interop.NativeMethods.MONITORINFO>() };
                NovaTaskbar.Windows.Interop.NativeMethods.GetMonitorInfo(m, ref mi);
                uint dpi = NovaTaskbar.Windows.Interop.NativeMethods.GetDpiForMonitor(m, NovaTaskbar.Windows.Interop.NativeMethods.MDT_EFFECTIVE_DPI, out uint x, out _) == 0 ? x : 96;
                sb.AppendLine($"  {mi.rcMonitor.Right - mi.rcMonitor.Left}x{mi.rcMonitor.Bottom - mi.rcMonitor.Top} at {mi.rcMonitor.Left},{mi.rcMonitor.Top} · {dpi * 100 / 96}%");
            }
        }
        catch (Exception ex) { sb.AppendLine("Monitors: unavailable (" + ex.GetType().Name + ")"); }
        sb.AppendLine($"Culture: {System.Globalization.CultureInfo.CurrentUICulture.Name}");
        sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss zzz}");
        return sb.ToString();
    }
}
