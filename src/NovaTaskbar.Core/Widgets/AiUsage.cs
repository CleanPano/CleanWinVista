using System.Globalization;
using System.Text.Json;

namespace NovaTaskbar.Core.Widgets;

/// <summary>Provedores de IA com limite de assinatura (anéis do widget "Limites de IA").</summary>
public enum AiProvider { Claude, Codex, Copilot, Gemini }

/// <summary>Uma janela de limite: quanto foi usado (0–100 %) e quando renova.</summary>
public readonly record struct UsageWindow(double Percent, DateTimeOffset? ResetsAt);

/// <summary>Uso de um provedor. <see cref="Error"/> explica por que não há números (sem login, rede desligada…).</summary>
public sealed record ProviderUsage(AiProvider Provider, UsageWindow? Session, UsageWindow? Week, string? Error = null)
{
    public bool Ok => Error is null && (Session is not null || Week is not null);
    public static ProviderUsage Fail(AiProvider p, string error) => new(p, null, null, error);
}

/// <summary>
/// Leitura tolerante das credenciais locais dos CLIs (só leitura, o token nunca é gravado nem registrado em log)
/// e das respostas de uso. Regras puras (testáveis); a rede fica na camada do app.
/// </summary>
public static class AiUsageParser
{
    public const string ClaudeUsageUrl = "https://api.anthropic.com/api/oauth/usage";
    public const string CodexUsageUrl = "https://chatgpt.com/backend-api/wham/usage";

    /// <summary>~/.claude/.credentials.json → token OAuth do Claude Code (null se ausente ou vencido).</summary>
    public static string? ClaudeToken(string credentialsJson, DateTimeOffset now)
    {
        try
        {
            using var doc = JsonDocument.Parse(credentialsJson);
            if (!doc.RootElement.TryGetProperty("claudeAiOauth", out var o) || o.ValueKind != JsonValueKind.Object) return null;
            string? token = Str(o, "accessToken");
            if (string.IsNullOrWhiteSpace(token)) return null;
            if (o.TryGetProperty("expiresAt", out var exp) && exp.TryGetInt64(out long ms) && ms > 0
                && DateTimeOffset.FromUnixTimeMilliseconds(ms) <= now) return null;
            return token;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>~/.codex/auth.json → (token, conta) do Codex CLI.</summary>
    public static (string Token, string? Account)? CodexToken(string authJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(authJson);
            if (!doc.RootElement.TryGetProperty("tokens", out var t) || t.ValueKind != JsonValueKind.Object) return null;
            string? token = Str(t, "access_token");
            if (string.IsNullOrWhiteSpace(token)) return null;
            return (token, Str(t, "account_id"));
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Resposta do Claude: <c>{"five_hour":{"utilization":23,"resets_at":"…"},"seven_day":{…}}</c>.</summary>
    public static ProviderUsage ParseClaude(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var session = ClaudeWindow(root, "five_hour");
            var week = ClaudeWindow(root, "seven_day");
            return session is null && week is null
                ? ProviderUsage.Fail(AiProvider.Claude, "No limits in the answer")
                : new ProviderUsage(AiProvider.Claude, session, week);
        }
        catch (JsonException) { return ProviderUsage.Fail(AiProvider.Claude, "Unexpected answer"); }
    }

    /// <summary>
    /// Resposta do Codex: <c>{"rate_limit":{"primary_window":{"used_percent":12,"reset_at":1733…|"reset_after_seconds":…},"secondary_window":{…}}}</c>.
    /// </summary>
    public static ProviderUsage ParseCodex(string json, DateTimeOffset now)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("rate_limit", out var rl) && rl.ValueKind == JsonValueKind.Object) root = rl;
            var session = CodexWindow(root, "primary_window", now);
            var week = CodexWindow(root, "secondary_window", now);
            return session is null && week is null
                ? ProviderUsage.Fail(AiProvider.Codex, "No limits in the answer")
                : new ProviderUsage(AiProvider.Codex, session, week);
        }
        catch (JsonException) { return ProviderUsage.Fail(AiProvider.Codex, "Unexpected answer"); }
    }

    // ---- Mais provedores (ideia do CoolDock, 12/12/2026). Endpoints não oficiais: podem mudar sem aviso.
    public const string CopilotUsageUrl = "https://api.github.com/copilot_internal/user";
    public const string GeminiLoadUrl = "https://cloudcode-pa.googleapis.com/v1internal:loadCodeAssist";
    public const string GeminiQuotaUrl = "https://cloudcode-pa.googleapis.com/v1internal:retrieveUserQuota";
    public const string GeminiLoadBody = "{\"metadata\":{\"ideType\":\"GEMINI_CLI\",\"pluginType\":\"GEMINI\"}}";

    /// <summary>
    /// Copilot: <c>{"quota_reset_date":"2026-01-01","quota_snapshots":{"premium_interactions":{"percent_remaining":70,"unlimited":false},"chat":{…}}}</c>.
    /// Anel de fora = pedidos premium do mês; de dentro = chat (quando não é ilimitado).
    /// </summary>
    public static ProviderUsage ParseCopilot(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("quota_snapshots", out var q) || q.ValueKind != JsonValueKind.Object)
                return ProviderUsage.Fail(AiProvider.Copilot, "No limits in the answer");
            DateTimeOffset? reset = Str(root, "quota_reset_date") is { } d && DateTimeOffset.TryParse(d, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var r) ? r : null;
            UsageWindow? Snap(string name)
            {
                if (!q.TryGetProperty(name, out var x) || x.ValueKind != JsonValueKind.Object) return null;
                if (x.TryGetProperty("unlimited", out var u) && u.ValueKind == JsonValueKind.True) return null;
                return TryNumber(x, "percent_remaining", out double left) ? new UsageWindow(Math.Clamp(100 - left, 0, 100), reset) : null;
            }
            var premium = Snap("premium_interactions");
            var chat = Snap("chat");
            return premium is null && chat is null
                ? new ProviderUsage(AiProvider.Copilot, new UsageWindow(0, reset), null) // tudo ilimitado
                : new ProviderUsage(AiProvider.Copilot, premium, chat);
        }
        catch (JsonException) { return ProviderUsage.Fail(AiProvider.Copilot, "Unexpected answer"); }
    }

    /// <summary>~/.gemini/oauth_creds.json → token de acesso do Gemini CLI (null se ausente ou vencido; o Dock não renova).</summary>
    public static string? GeminiToken(string credsJson, DateTimeOffset now)
    {
        try
        {
            using var doc = JsonDocument.Parse(credsJson);
            string? token = Str(doc.RootElement, "access_token");
            if (string.IsNullOrWhiteSpace(token)) return null;
            if (TryNumber(doc.RootElement, "expiry_date", out double ms) && ms > 0 && DateTimeOffset.FromUnixTimeMilliseconds((long)ms) <= now.AddMinutes(1)) return null;
            return token;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Projeto do Code Assist na resposta do loadCodeAssist (<c>cloudaicompanionProject</c>: texto ou {id}).</summary>
    public static string? GeminiProject(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("cloudaicompanionProject", out var p)) return null;
            string? id = p.ValueKind == JsonValueKind.String ? p.GetString() : p.ValueKind == JsonValueKind.Object ? Str(p, "id") : null;
            return id is { Length: > 0 and <= 100 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':') ? id : null;
        }
        catch (JsonException) { return null; }
    }

    public static string GeminiQuotaBody(string? project) =>
        project is null ? "{}" : JsonSerializer.Serialize(new { project });

    /// <summary>
    /// Cotas do Gemini: <c>{"buckets":[{"modelId":"gemini-2.5-pro","remainingFraction":0.8,"resetTime":"…"}]}</c>.
    /// Anel de fora = modelos Pro (o mais usado); de dentro = Flash.
    /// </summary>
    public static ProviderUsage ParseGemini(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("buckets", out var b) || b.ValueKind != JsonValueKind.Array)
                return ProviderUsage.Fail(AiProvider.Gemini, "No limits in the answer");
            UsageWindow? pro = null, flash = null;
            foreach (var x in b.EnumerateArray())
            {
                if (x.ValueKind != JsonValueKind.Object || !TryNumber(x, "remainingFraction", out double left)) continue;
                string model = Str(x, "modelId") ?? "";
                DateTimeOffset? reset = Str(x, "resetTime") is { } t && DateTimeOffset.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var r) ? r : null;
                var w = new UsageWindow(Math.Clamp((1 - left) * 100, 0, 100), reset);
                if (model.Contains("flash", StringComparison.OrdinalIgnoreCase)) { if (flash is null || w.Percent > flash.Value.Percent) flash = w; }
                else if (pro is null || w.Percent > pro.Value.Percent) pro = w;
            }
            return pro is null && flash is null ? ProviderUsage.Fail(AiProvider.Gemini, "No limits in the answer") : new ProviderUsage(AiProvider.Gemini, pro, flash);
        }
        catch (JsonException) { return ProviderUsage.Fail(AiProvider.Gemini, "Unexpected answer"); }
    }

    /// <summary>"em 2 h 05 min" / "em 3 d" — tempo até renovar (texto curto, sem cultura).</summary>
    public static string Until(DateTimeOffset? at, DateTimeOffset now)
    {
        if (at is not { } t) return "";
        var d = t - now;
        if (d <= TimeSpan.Zero) return "0 min";
        if (d.TotalDays >= 1) return $"{(int)d.TotalDays} d {d.Hours} h";
        if (d.TotalHours >= 1) return $"{(int)d.TotalHours} h {d.Minutes:00} min";
        return $"{Math.Max(1, (int)Math.Ceiling(d.TotalMinutes))} min";
    }

    private static UsageWindow? ClaudeWindow(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var w) || w.ValueKind != JsonValueKind.Object) return null;
        if (!TryNumber(w, "utilization", out double pct)) return null;
        DateTimeOffset? reset = null;
        if (Str(w, "resets_at") is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var r)) reset = r;
        return new UsageWindow(Math.Clamp(pct, 0, 100), reset);
    }

    private static UsageWindow? CodexWindow(JsonElement root, string name, DateTimeOffset now)
    {
        if (!root.TryGetProperty(name, out var w) || w.ValueKind != JsonValueKind.Object) return null;
        if (!TryNumber(w, "used_percent", out double pct)) return null;
        DateTimeOffset? reset = null;
        if (TryNumber(w, "reset_at", out double at) && at > 0) reset = DateTimeOffset.FromUnixTimeSeconds((long)at);
        else if (TryNumber(w, "reset_after_seconds", out double after) && after >= 0) reset = now.AddSeconds(after);
        return new UsageWindow(Math.Clamp(pct, 0, 100), reset);
    }

    private static bool TryNumber(JsonElement o, string name, out double value)
    {
        value = 0;
        if (!o.TryGetProperty(name, out var p)) return false;
        if (p.ValueKind == JsonValueKind.Number) return p.TryGetDouble(out value) && !double.IsNaN(value);
        return p.ValueKind == JsonValueKind.String && double.TryParse(p.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static string? Str(JsonElement o, string name) =>
        o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
}
