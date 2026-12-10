using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using NovaTaskbar.Core.Widgets;
using NovaTaskbar.Windows.SystemInfo;

namespace NovaTaskbar.Windows.Agents;

/// <summary>
/// Canal local dos selos de agentes (ideia do Spaces Dock). Pipe nomeado restrito ao usuário atual
/// (<see cref="PipeOptions.CurrentUserOnly"/>), mensagens curtas validadas por <see cref="AgentMessage.TryParse"/>.
/// </summary>
public sealed class AgentPipeServer : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Action<AgentMessage> _onMessage;
    private readonly ILogger _log;

    public AgentPipeServer(Action<AgentMessage> onMessage, ILogger log)
    {
        _onMessage = onMessage;
        _log = log;
        _ = Task.Run(LoopAsync);
    }

    public static string PipeName => $"CleanWinVista.Agents.{System.Diagnostics.Process.GetCurrentProcess().SessionId}";

    private async Task LoopAsync()
    {
        int failures = 0;
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 4, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(_cts.Token);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                var buf = new byte[AgentMessage.MaxLength + 2];
                int total = 0;
                while (total < buf.Length)
                {
                    int n = await server.ReadAsync(buf.AsMemory(total), timeout.Token);
                    if (n == 0) break;
                    total += n;
                    if (Array.IndexOf(buf, (byte)'\n', 0, total) >= 0) break;
                }
                string text = Encoding.UTF8.GetString(buf, 0, total);
                int nl = text.IndexOf('\n');
                if (nl >= 0) text = text[..nl];
                if (AgentMessage.TryParse(text, out var m)) _onMessage(m);
                else _log.LogInformation("Agentes: mensagem inválida ignorada");
                failures = 0;
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                // Inclui o caso de outro processo já ocupar o nome do pipe: espera cada vez mais (até 30 s) em vez de girar.
                failures = Math.Min(failures + 1, 8);
                _log.LogInformation("Agentes: conexão descartada ({Error})", ex.GetType().Name);
                try { await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(30000, 200 * (1 << failures))), _cts.Token); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    public void Dispose() => _cts.Cancel();
}

/// <summary>
/// Lado do hook: <c>NovaTaskbar.exe agent &lt;working|waiting|done|end&gt;</c>. Lê o JSON do Claude Code na entrada padrão
/// (só o <c>session_id</c>), junta os PIDs ancestrais (o terminal) e entrega ao Dock. Nunca falha o hook: sai sempre com 0.
/// </summary>
public static class AgentCli
{
    public static int Run(string[] argv)
    {
        try
        {
            int i = Array.IndexOf(argv, "agent");
            if (i < 0 || i + 1 >= argv.Length || !AgentBoard.IsKnownState(argv[i + 1])) return 0;
            string state = argv[i + 1];
            int me = Environment.ProcessId;
            var pids = ProcessTree.Ancestors(me);
            string session = ReadSession() ?? "pid" + (pids.Count > 0 ? pids[0] : me);
            var msg = new AgentMessage(session, state, pids.Take(AgentMessage.MaxPids).ToList());
            using var client = new NamedPipeClientStream(".", AgentPipeServer.PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(800);
            var bytes = Encoding.UTF8.GetBytes(msg.Format() + "\n");
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or InvalidOperationException) { }
        return 0;
    }

    private static string? ReadSession()
    {
        try
        {
            if (!Console.IsInputRedirected) return null;
            var read = Task.Run(() =>
            {
                var sb = new StringBuilder();
                var chunk = new char[4096];
                int n;
                while (sb.Length < 256 * 1024 && (n = Console.In.Read(chunk, 0, chunk.Length)) > 0) sb.Append(chunk, 0, n);
                return sb.ToString();
            });
            if (!read.Wait(700)) return null;
            using var doc = JsonDocument.Parse(read.Result);
            return doc.RootElement.TryGetProperty("session_id", out var s) && s.ValueKind == JsonValueKind.String
                && s.GetString() is { } id && AgentMessage.IsValidSession(id) ? id : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or AggregateException or InvalidOperationException) { return null; }
    }
}

/// <summary>
/// Instala/remove os hooks do Claude Code em ~/.claude/settings.json (só com o clique do usuário em Configurações).
/// Faz cópia de segurança antes, mexe apenas nas entradas do CleanWinVista e preserva todo o resto.
/// </summary>
public static class ClaudeHooks
{
    private static readonly (string Event, string State)[] Events =
    [
        ("UserPromptSubmit", "working"), ("PostToolUse", "working"), ("Notification", "waiting"), ("Stop", "done"), ("SessionEnd", "end"),
    ];
    private const string Marker = "NovaTaskbar.exe";

    public static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");

    public static bool IsInstalled()
    {
        try { return File.Exists(SettingsPath) && File.ReadAllText(SettingsPath).Contains(Marker + "\\\" agent", StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Caminho seguro para o comando do hook: absoluto, terminando no nosso exe e sem caracteres que o shell do Claude Code
    /// (bash ou cmd) expandiria dentro de aspas ($ ` " % ! ^ quebra de linha).
    /// </summary>
    public static bool IsSafeExePath(string exePath) =>
        Path.IsPathFullyQualified(exePath)
        && exePath.EndsWith("\\" + Marker, StringComparison.OrdinalIgnoreCase)
        && exePath.IndexOfAny(['$', '`', '"', '%', '!', '^', '\n', '\r']) < 0;

    /// <summary>Grava os hooks apontando para <paramref name="exePath"/>. Retorna null se deu certo, senão o motivo.</summary>
    public static string? Install(string exePath) => !IsSafeExePath(exePath)
        ? "unsupported characters in the install path"
        : Edit(root =>
    {
        var hooks = root["hooks"] as JsonObject ?? new JsonObject();
        root["hooks"] = hooks;
        foreach (var (ev, state) in Events)
        {
            var list = hooks[ev] as JsonArray ?? new JsonArray();
            hooks[ev] = list;
            RemoveOurs(list);
            list.Add(new JsonObject
            {
                ["hooks"] = new JsonArray(new JsonObject
                {
                    ["type"] = "command",
                    ["command"] = $"\"{exePath}\" agent {state}",
                    ["async"] = true,
                    ["timeout"] = 10,
                }),
            });
        }
    });

    public static string? Uninstall() => Edit(root =>
    {
        if (root["hooks"] is not JsonObject hooks) return;
        foreach (var (ev, _) in Events)
            if (hooks[ev] is JsonArray list) { RemoveOurs(list); if (list.Count == 0) hooks.Remove(ev); }
        if (hooks.Count == 0) root.Remove("hooks");
    });

    private static void RemoveOurs(JsonArray list)
    {
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (list[i] is not JsonObject group || group["hooks"] is not JsonArray inner) continue;
            for (int j = inner.Count - 1; j >= 0; j--)
                if (inner[j] is JsonObject h && h["command"]?.GetValue<string>() is { } cmd && cmd.Contains(Marker, StringComparison.OrdinalIgnoreCase) && cmd.Contains(" agent ", StringComparison.Ordinal))
                    inner.RemoveAt(j);
            if (inner.Count == 0) list.RemoveAt(i);
        }
    }

    private static string? Edit(Action<JsonObject> change)
    {
        try
        {
            string path = SettingsPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            JsonObject root;
            if (File.Exists(path))
            {
                string text = File.ReadAllText(path);
                root = string.IsNullOrWhiteSpace(text) ? new JsonObject()
                    : JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
                      ?? throw new JsonException("settings.json não é um objeto");
                File.Copy(path, path + $".cleanwinvista-{DateTime.Now:yyyyMMdd-HHmmss}.bak", overwrite: false);
            }
            else root = new JsonObject();
            change(root);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, path, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return ex.Message;
        }
    }
}
