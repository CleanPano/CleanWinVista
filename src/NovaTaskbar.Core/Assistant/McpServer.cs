using System.Text.Json;
using System.Text.Json.Nodes;

namespace NovaTaskbar.Core.Assistant;

/// <summary>O que o assistente pode ver e fazer no Dock (implementado pelo app, no UI thread).</summary>
public interface IDockAssistantHost
{
    /// <summary>"Permitir mudanças" ligado nas Configurações.</summary>
    bool AllowChanges { get; }
    /// <summary>Estado atual do Dock (perfil, apps, widgets, aparência). Sem caminhos de arquivos de dados nem segredos.</summary>
    JsonObject Snapshot();
    /// <summary>Cada ação devolve null se deu certo, ou o motivo da recusa.</summary>
    string? PinApp(string path);
    string? UnpinApp(string name);
    string? SetWidget(string kind, bool enabled);
    string? SwitchProfile(string name);
    string? SetAppearance(JsonObject changes);
}

/// <summary>
/// Servidor MCP (Model Context Protocol, JSON-RPC 2.0 por linhas) do Dock — ideia do CoolDock ("assistentes podem ler e
/// configurar"); implementação própria. Começa só leitura: as ferramentas que mudam algo só funcionam com "Permitir mudanças".
/// Sem acesso a arquivos, comandos ou rede: só as ferramentas abaixo, com argumentos validados.
/// </summary>
public sealed class McpServer(IDockAssistantHost host, string version)
{
    public const int MaxLineLength = 64 * 1024;
    public const string ProtocolVersion = "2025-06-18";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private sealed record Tool(string Name, string Description, JsonObject Schema, bool Changes);

    private static JsonObject Schema(params (string Name, string Type, string Description, bool Required)[] props)
    {
        var p = new JsonObject();
        var req = new JsonArray();
        foreach (var (name, type, desc, required) in props)
        {
            p[name] = new JsonObject { ["type"] = type, ["description"] = desc };
            if (required) req.Add(name);
        }
        var o = new JsonObject { ["type"] = "object", ["properties"] = p, ["additionalProperties"] = false };
        if (req.Count > 0) o["required"] = req;
        return o;
    }

    private static readonly Tool[] Tools =
    [
        new("get_dock", "Read the current CleanWinVista Dock: active profile, pinned apps and folders, widgets (on/off, side) and appearance.", Schema(), false),
        new("pin_app", "Pin an app to the Dock. Path must be a local .exe, .lnk, folder or shell:AppsFolder\\<AUMID>.", Schema(("path", "string", "Absolute local path or shell:AppsFolder\\<AUMID>", true)), true),
        new("unpin_app", "Remove an app or folder from the Dock by its display name.", Schema(("name", "string", "Display name as shown by get_dock", true)), true),
        new("set_widget", "Turn a widget on or off (names as listed by get_dock, e.g. Weather, Clock, Habits).", Schema(("kind", "string", "Widget name", true), ("enabled", "boolean", "true = show", true)), true),
        new("switch_profile", "Switch to another saved Dock profile.", Schema(("name", "string", "Profile name", true)), true),
        new("set_appearance", "Change the Dock look. Any subset of: material (Acrylic, AcrylicThin, Mica, Tint), theme (System, Light, Dark), cornerRadius (0-40), tintOpacity (0-1), tintColor (#RRGGBB or empty), iconSize (24-96), edge (Bottom, Top, Left, Right).",
            Schema(("material", "string", "Acrylic | AcrylicThin | Mica | Tint", false), ("theme", "string", "System | Light | Dark", false),
                ("cornerRadius", "number", "0-40", false), ("tintOpacity", "number", "0-1", false), ("tintColor", "string", "#RRGGBB or empty for automatic", false),
                ("iconSize", "number", "24-96", false), ("edge", "string", "Bottom | Top | Left | Right", false)), true),
    ];

    /// <summary>Processa uma linha JSON-RPC. Devolve a resposta (uma linha) ou null para notificações.</summary>
    public string? Handle(string line)
    {
        if (line.Length > MaxLineLength) return Error(null, -32600, "Request too large");
        JsonNode? node;
        try { node = JsonNode.Parse(line, documentOptions: new JsonDocumentOptions { MaxDepth = 32 }); }
        catch (JsonException) { return Error(null, -32700, "Parse error"); }
        if (node is not JsonObject req) return Error(null, -32600, "Invalid request");

        JsonNode? id = req["id"]?.DeepClone();
        string? method = req["method"] is JsonValue mv && mv.TryGetValue(out string? m) ? m : null;
        if (method is null) return id is null ? null : Error(id, -32600, "Invalid request");
        bool notification = !req.ContainsKey("id");

        try
        {
            JsonNode? result = method switch
            {
                "initialize" => Initialize(req["params"] as JsonObject),
                "ping" => new JsonObject(),
                "tools/list" => ListTools(),
                "tools/call" => CallTool(req["params"] as JsonObject),
                "notifications/initialized" or "notifications/cancelled" => null,
                _ => throw new McpError(-32601, "Method not found"),
            };
            if (notification) return null;
            return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result ?? new JsonObject() }.ToJsonString(Json);
        }
        catch (McpError e) { return notification ? null : Error(id, e.Code, e.Message); }
    }

    private JsonObject Initialize(JsonObject? p)
    {
        string requested = p?["protocolVersion"] is JsonValue v && v.TryGetValue(out string? s) && s.Length is > 0 and < 20 ? s : ProtocolVersion;
        return new JsonObject
        {
            ["protocolVersion"] = requested,
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
            ["serverInfo"] = new JsonObject { ["name"] = "cleanwinvista", ["version"] = version },
            ["instructions"] = host.AllowChanges
                ? "CleanWinVista Dock. Read with get_dock; changes are allowed by the user."
                : "CleanWinVista Dock. Read-only: the user has not allowed changes (Settings > Assistants > Allow changes).",
        };
    }

    private static JsonObject ListTools()
    {
        var arr = new JsonArray();
        foreach (var t in Tools)
            arr.Add(new JsonObject
            {
                ["name"] = t.Name,
                ["description"] = t.Description,
                ["inputSchema"] = t.Schema.DeepClone(),
                ["annotations"] = new JsonObject { ["readOnlyHint"] = !t.Changes, ["destructiveHint"] = false, ["openWorldHint"] = false },
            });
        return new JsonObject { ["tools"] = arr };
    }

    private JsonObject CallTool(JsonObject? p)
    {
        string? name = p?["name"] is JsonValue nv && nv.TryGetValue(out string? n) ? n : null;
        var tool = Tools.FirstOrDefault(t => t.Name == name) ?? throw new McpError(-32602, "Unknown tool");
        var args = p?["arguments"] as JsonObject ?? new JsonObject();
        if (tool.Changes && !host.AllowChanges)
            return Text("Changes are off. Ask the user to turn on “Allow changes” in CleanWinVista Settings > Assistants.", isError: true);

        string? Str(string key, int max = 1024)
        {
            if (args[key] is not JsonValue v || !v.TryGetValue(out string? s)) return null;
            return s.Length > max ? null : s;
        }

        string? error = tool.Name switch
        {
            "get_dock" => null,
            "pin_app" => Str("path") is { } path ? host.PinApp(path) : "Missing path",
            "unpin_app" => Str("name", 128) is { } un ? host.UnpinApp(un) : "Missing name",
            "set_widget" => Str("kind", 40) is { } k && args["enabled"] is JsonValue ev && ev.TryGetValue(out bool en) ? host.SetWidget(k, en) : "Missing kind or enabled",
            "switch_profile" => Str("name", 40) is { } pn ? host.SwitchProfile(pn) : "Missing name",
            "set_appearance" => host.SetAppearance(args),
            _ => "Unknown tool",
        };
        if (error != null) return Text(error, isError: true);
        return tool.Name == "get_dock" ? Text(host.Snapshot().ToJsonString(new JsonSerializerOptions { WriteIndented = true })) : Text("Done.");
    }

    private static JsonObject Text(string text, bool isError = false) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        ["isError"] = isError,
    };

    private static string Error(JsonNode? id, int code, string message) =>
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } }.ToJsonString(Json);

    private sealed class McpError(int code, string message) : Exception(message)
    {
        public int Code { get; } = code;
    }
}
