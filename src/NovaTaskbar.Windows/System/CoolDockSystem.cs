using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging;
using NovaTaskbar.Core.Apps;
using NovaTaskbar.Windows.Interop;

namespace NovaTaskbar.Windows.SystemInfo;

// Ideias do CoolDock (cooldock.app, 12/12/2026) — implementação própria.

/// <summary>Esconde janelas do Dock de capturas, gravações e compartilhamento de tela (WDA_EXCLUDEFROMCAPTURE, Windows 10 2004+).</summary>
public static class CaptureExclusion
{
    private const uint WDA_NONE = 0, WDA_EXCLUDEFROMCAPTURE = 0x11;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);

    public static bool Apply(IntPtr hwnd, bool hide) =>
        hwnd != IntPtr.Zero && SetWindowDisplayAffinity(hwnd, hide ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);

    /// <summary>Aplica em todas as janelas de topo deste processo (Dock, vidros, painéis, miniaturas, Ilha).</summary>
    public static int ApplyToProcess(bool hide)
    {
        int pid = Environment.ProcessId, n = 0;
        NativeMethods.EnumWindows((h, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(h, out uint owner);
            if (owner == pid && Apply(h, hide)) n++;
            return true;
        }, IntPtr.Zero);
        return n;
    }
}

/// <summary>Recentes da Jump List do Windows de um app (IApplicationDocumentLists), só leitura.</summary>
public static class JumpLists
{
    [ComImport, Guid("3c594f9f-9f30-47a1-979a-c9e83d3d0a06"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationDocumentLists
    {
        [PreserveSig] int SetAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
        [PreserveSig] int GetList(int listType, uint itemsDesired, ref Guid riid, out IntPtr ppv);
    }

    [ComImport, Guid("86bec222-30f2-47e0-9f25-60d11cd75c28")]
    private class ApplicationDocumentLists { }

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);
        void GetPropertyDescriptionList(IntPtr keyType, ref Guid riid, out IntPtr ppv);
        void GetAttributes(int attribFlags, uint sfgaoMask, out uint psfgaoAttribs);
        void GetCount(out uint pdwNumItems);
        void GetItemAt(uint dwIndex, [MarshalAs(UnmanagedType.Interface)] out IShellItem ppsi);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    private const int ADLT_RECENT = 0, ADLT_FREQUENT = 1;
    private const uint SIGDN_FILESYSPATH = 0x80058000;

    private static readonly Lazy<(string Path, string Guid)[]> s_folders = new(() =>
    [
        .. JumpListRules.KnownFolders.Select(f => (Path: f.Env switch
        {
            "ProgramFiles" => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "ProgramFiles(x86)" => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "System" => Environment.GetFolderPath(Environment.SpecialFolder.System),
            "SystemX86" => Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),
            "Windows" => Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "LocalAppData" => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AppData" => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            _ => "",
        }, f.Guid)),
    ]);

    /// <summary>Arquivos recentes do app (até <paramref name="max"/>). Tenta o AUMID explícito e depois o AppID implícito do .exe.</summary>
    public static IReadOnlyList<string> Recent(string? aumid, string? exePath, int max = 10)
    {
        var ids = new List<string>();
        if (!string.IsNullOrWhiteSpace(aumid)) ids.Add(aumid);
        if (!string.IsNullOrWhiteSpace(exePath)) ids.AddRange(JumpListRules.ImplicitAppIds(exePath, s_folders.Value));
        foreach (var id in ids.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var list = Read(id, ADLT_RECENT, max);
            if (list.Count == 0) list = Read(id, ADLT_FREQUENT, max);
            if (list.Count > 0) return JumpListRules.CleanRecent(list, max);
        }
        return [];
    }

    private static List<string> Read(string appId, int type, int max)
    {
        var result = new List<string>();
        IApplicationDocumentLists? lists = null;
        try
        {
            lists = (IApplicationDocumentLists)new ApplicationDocumentLists();
            if (lists.SetAppID(appId) < 0) return result;
            var iid = typeof(IShellItemArray).GUID;
            if (lists.GetList(type, (uint)max, ref iid, out var ptr) < 0 || ptr == IntPtr.Zero) return result;
            var arr = (IShellItemArray)Marshal.GetObjectForIUnknown(ptr);
            Marshal.Release(ptr);
            arr.GetCount(out uint count);
            for (uint i = 0; i < count && result.Count < max; i++)
            {
                try
                {
                    arr.GetItemAt(i, out var item);
                    item.GetDisplayName(SIGDN_FILESYSPATH, out string path);
                    if (!string.IsNullOrEmpty(path)) result.Add(path);
                    Marshal.ReleaseComObject(item);
                }
                catch (COMException) { } // item sem caminho de arquivo (ex.: URL)
                catch (ArgumentException) { }
            }
            Marshal.ReleaseComObject(arr);
        }
        catch (COMException) { }
        catch (InvalidCastException) { }
        finally { if (lists != null) Marshal.ReleaseComObject(lists); }
        return result;
    }
}

/// <summary>Perfis dos navegadores e janelas anônimas — só argumentos de uma lista fechada (nada vem da configuração).</summary>
public static class BrowserLauncher
{
    public static IReadOnlyList<BrowserProfile> Profiles(BrowserInfo browser)
    {
        if (!browser.HasProfiles || browser.UserDataRelative.Length == 0) return [];
        string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), browser.UserDataRelative, "Local State");
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > 8 * 1024 * 1024) return [];
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(fs, Encoding.UTF8);
            return JumpListRules.ParseProfiles(r.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Abre o navegador com a janela anônima (<paramref name="profile"/> null) ou com um perfil.</summary>
    public static bool Launch(string exePath, BrowserInfo browser, string? profileDirectory, bool privateWindow, ILogger log)
    {
        if (!File.Exists(exePath) || !exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || JumpListRules.Browser(exePath) is null) return false;
        var psi = new ProcessStartInfo(exePath) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exePath) ?? "" };
        if (profileDirectory != null)
        {
            if (JumpListRules.ProfileArgument(profileDirectory) is not { } arg) return false;
            psi.ArgumentList.Add(arg);
        }
        if (privateWindow) psi.ArgumentList.Add(browser.PrivateArg);
        else psi.ArgumentList.Add("--new-window");
        try
        {
            NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
            using var p = Process.Start(psi);
            log.LogInformation("{Browser}: nova janela ({Kind})", browser.Name, privateWindow ? "anônima" : "perfil");
            return p != null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            log.LogWarning(ex, "Falha ao abrir {Browser}", browser.Name);
            return false;
        }
    }
}

/// <summary>
/// Canal local do MCP: pipe nomeado só do usuário atual. Cada linha recebida é entregue a <c>handle</c> (que roda o
/// <see cref="NovaTaskbar.Core.Assistant.McpServer"/>) e a resposta volta na mesma conexão. Um cliente por vez.
/// </summary>
public sealed class AssistantPipeServer : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Func<string, Task<string?>> _handle;
    private readonly ILogger _log;

    public AssistantPipeServer(Func<string, Task<string?>> handle, ILogger log)
    {
        _handle = handle;
        _log = log;
        _ = Task.Run(LoopAsync);
    }

    public static string PipeName => $"CleanWinVista.Mcp.{Process.GetCurrentProcess().SessionId}";

    private async Task LoopAsync()
    {
        int failures = 0;
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(_cts.Token);
                _log.LogInformation("Assistente: cliente MCP conectado");
                using var reader = new StreamReader(server, new UTF8Encoding(false), false, 4096, leaveOpen: true);
                await using var writer = new StreamWriter(server, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
                while (!_cts.IsCancellationRequested && server.IsConnected)
                {
                    string? line = await ReadLineLimitedAsync(reader, NovaTaskbar.Core.Assistant.McpServer.MaxLineLength, _cts.Token);
                    if (line is null) break;
                    if (line.Length == 0) continue;
                    string? reply = await _handle(line);
                    if (reply != null) await writer.WriteLineAsync(reply.AsMemory(), _cts.Token);
                }
                failures = 0;
                _log.LogInformation("Assistente: cliente MCP saiu");
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                failures = Math.Min(failures + 1, 8);
                _log.LogInformation("Assistente: conexão descartada ({Error})", ex.GetType().Name);
                try { await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(30000, 200 * (1 << failures))), _cts.Token); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    /// <summary>Lê uma linha sem deixar crescer além do limite (uma linha gigante é descartada inteira).</summary>
    internal static async Task<string?> ReadLineLimitedAsync(StreamReader reader, int max, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var buf = new char[1];
        bool tooLong = false;
        while (true)
        {
            int n = await reader.ReadAsync(buf.AsMemory(), ct);
            if (n == 0) return sb.Length > 0 && !tooLong ? sb.ToString() : null;
            char c = buf[0];
            if (c == '\n') return tooLong ? "{\"jsonrpc\":\"2.0\",\"method\":\"__too_long__\"}" : sb.ToString().TrimEnd('\r');
            if (sb.Length < max) sb.Append(c); else tooLong = true;
        }
    }

    public void Dispose() => _cts.Cancel();
}

/// <summary>
/// Lado do assistente: <c>NovaTaskbar.exe --mcp</c> (o Claude Code/Codex inicia este comando). Repassa cada linha da entrada
/// padrão para o Dock pelo pipe e devolve a resposta na saída padrão. Sem Dock aberto ou com o acesso desligado, responde erro.
/// </summary>
public static class McpRelay
{
    public static int Run()
    {
        var stdin = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        NamedPipeClientStream? pipe = null;
        StreamReader? fromDock = null;
        StreamWriter? toDock = null;

        bool Connect()
        {
            if (pipe is { IsConnected: true }) return true;
            pipe?.Dispose();
            pipe = new NamedPipeClientStream(".", AssistantPipeServer.PipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            try { pipe.Connect(1500); }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException) { pipe.Dispose(); pipe = null; return false; }
            fromDock = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, leaveOpen: true);
            toDock = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
            return true;
        }

        string? line;
        while ((line = stdin.ReadLine()) != null)
        {
            if (line.Length == 0) continue;
            if (line.Length > NovaTaskbar.Core.Assistant.McpServer.MaxLineLength) { stdout.WriteLine(OfflineError(null, "Request too large")); continue; }
            string? id = IdOf(line);
            if (!Connect())
            {
                if (id != null) stdout.WriteLine(OfflineError(id, "CleanWinVista is not running, or assistant access is off (Settings > Assistants)."));
                continue;
            }
            try
            {
                toDock!.WriteLine(line);
                if (id == null) continue; // notificação: sem resposta
                string? reply = fromDock!.ReadLine();
                stdout.WriteLine(reply ?? OfflineError(id, "CleanWinVista closed the connection."));
            }
            catch (IOException)
            {
                pipe?.Dispose(); pipe = null;
                if (id != null) stdout.WriteLine(OfflineError(id, "CleanWinVista closed the connection."));
            }
        }
        pipe?.Dispose();
        return 0;
    }

    /// <summary>id JSON-RPC da linha (texto JSON cru) ou null se é notificação/inválida.</summary>
    private static string? IdOf(string line)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(line);
            return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object && doc.RootElement.TryGetProperty("id", out var id) ? id.GetRawText() : null;
        }
        catch (System.Text.Json.JsonException) { return "null"; }
    }

    private static string OfflineError(string? rawId, string message) =>
        $"{{\"jsonrpc\":\"2.0\",\"id\":{rawId ?? "null"},\"error\":{{\"code\":-32000,\"message\":{System.Text.Json.JsonSerializer.Serialize(message)}}}}}";
}
