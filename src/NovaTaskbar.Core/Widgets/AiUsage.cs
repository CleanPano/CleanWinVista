using System.Globalization;
using System.Text.Json;

namespace NovaTaskbar.Core.Widgets;

/// <summary>Provedores de IA com limite de assinatura (anéis do widget "Limites de IA").</summary>
public enum AiProvider { Claude, Codex }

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
