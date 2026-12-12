using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NovaTaskbar.Core.Tools;

// Ideias do CoolDock (cooldock.app, 12/12/2026) — só ideias de recurso; regras e código próprios.

/// <summary>Um hábito: nome e os dias (yyyy-MM-dd) em que foi feito.</summary>
public sealed class Habit
{
    public const int MaxHabits = 12;
    public const int KeepDays = 400;
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public List<string> Done { get; set; } = new();
}

/// <summary>Regras dos hábitos: marcar o dia, sequência (streak) e os últimos 7 dias.</summary>
public static class HabitRules
{
    public static string Day(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static bool IsDone(Habit h, DateTime day) => h.Done.Contains(Day(day));

    /// <summary>Marca ou desmarca o dia. Guarda só os últimos 400 dias.</summary>
    public static bool Toggle(Habit h, DateTime day)
    {
        string d = Day(day);
        bool now = !h.Done.Remove(d);
        if (now) h.Done.Add(d);
        string oldest = Day(day.AddDays(-Habit.KeepDays));
        h.Done.RemoveAll(x => string.CompareOrdinal(x, oldest) < 0);
        h.Done.Sort(StringComparer.Ordinal);
        return now;
    }

    /// <summary>Dias seguidos até hoje. Hoje ainda não feito não quebra a sequência (conta a partir de ontem).</summary>
    public static int Streak(Habit h, DateTime today)
    {
        var set = new HashSet<string>(h.Done);
        var d = today.Date;
        if (!set.Contains(Day(d))) d = d.AddDays(-1);
        int n = 0;
        while (set.Contains(Day(d)) && n <= Habit.KeepDays) { n++; d = d.AddDays(-1); }
        return n;
    }

    /// <summary>Feito ou não em cada um dos últimos 7 dias (o último é hoje).</summary>
    public static bool[] Week(Habit h, DateTime today) =>
        Enumerable.Range(0, 7).Select(i => IsDone(h, today.Date.AddDays(i - 6))).ToArray();

    /// <summary>Quantos hábitos já foram feitos hoje.</summary>
    public static int DoneToday(IEnumerable<Habit> habits, DateTime today) => habits.Count(h => IsDone(h, today));
}

/// <summary>Metrônomo e contador.</summary>
public static class TempoRules
{
    public const int MinBpm = 30, MaxBpm = 300;

    public static int ClampBpm(int bpm) => Math.Clamp(bpm, MinBpm, MaxBpm);

    public static TimeSpan Interval(int bpm) => TimeSpan.FromMilliseconds(60000.0 / ClampBpm(bpm));

    /// <summary>BPM pelas batidas tocadas (toque no ritmo): média dos intervalos recentes; null com menos de 2 toques ou pausa longa.</summary>
    public static int? TapTempo(IReadOnlyList<DateTime> taps)
    {
        if (taps.Count < 2) return null;
        var recent = taps.Skip(Math.Max(0, taps.Count - 6)).ToList();
        var gaps = recent.Zip(recent.Skip(1), (a, b) => (b - a).TotalMilliseconds).Where(g => g is > 150 and < 2100).ToList();
        if (gaps.Count == 0) return null;
        return ClampBpm((int)Math.Round(60000 / gaps.Average()));
    }

    /// <summary>Som da batida: WAV PCM 16 bits mono, 44,1 kHz, ~35 ms (seno com queda rápida). Acento = mais agudo e forte.</summary>
    public static byte[] ClickWav(bool accent)
    {
        const int rate = 44100;
        int samples = rate * 35 / 1000;
        double freq = accent ? 1760 : 1175, amp = accent ? 0.55 : 0.4;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        int data = samples * 2;
        w.Write("RIFF"u8); w.Write(36 + data); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(data);
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / rate;
            double env = Math.Exp(-t * 140) * Math.Min(1, i / 40.0);
            w.Write((short)Math.Round(Math.Sin(2 * Math.PI * freq * t) * env * amp * short.MaxValue));
        }
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>Tempo do compasso: o 1º de cada <paramref name="beatsPerBar"/> é o acentuado.</summary>
    public static bool IsAccent(long beat, int beatsPerBar) => beatsPerBar > 1 && beat % beatsPerBar == 0;
}

/// <summary>Uma tarefa do Todoist (só o que o widget mostra).</summary>
public sealed record TodoistTask(string Id, string Content, string? Due, int Priority);

/// <summary>Leitura da API do Todoist (api.todoist.com/api/v1).</summary>
public static class TodoistRules
{
    public const string FilterUrl = "https://api.todoist.com/api/v1/tasks/filter?query=";
    public const string DefaultFilter = "today | overdue";
    public const string QuickAddUrl = "https://api.todoist.com/api/v1/tasks/quick";

    public static string CloseUrl(string id) => $"https://api.todoist.com/api/v1/tasks/{Uri.EscapeDataString(id)}/close";

    public static bool IsSafeId(string id) => id.Length is > 0 and <= 40 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    /// <summary>Lê <c>{"results":[…]}</c> (v1) ou uma lista direta (formato antigo). Ordena por prioridade e data.</summary>
    public static IReadOnlyList<TodoistTask> ParseTasks(string json)
    {
        var list = new List<TodoistTask>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var arr = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement
                : doc.RootElement.TryGetProperty("results", out var r) && r.ValueKind == JsonValueKind.Array ? r : default;
            if (arr.ValueKind != JsonValueKind.Array) return list;
            foreach (var t in arr.EnumerateArray())
            {
                if (t.ValueKind != JsonValueKind.Object) continue;
                string? id = t.TryGetProperty("id", out var i) ? (i.ValueKind == JsonValueKind.String ? i.GetString() : i.ToString()) : null;
                string? content = t.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                if (id is null || !IsSafeId(id) || string.IsNullOrWhiteSpace(content)) continue;
                string? due = t.TryGetProperty("due", out var d) && d.ValueKind == JsonValueKind.Object && d.TryGetProperty("date", out var dd) && dd.ValueKind == JsonValueKind.String ? dd.GetString() : null;
                int prio = t.TryGetProperty("priority", out var p) && p.TryGetInt32(out int pv) ? Math.Clamp(pv, 1, 4) : 1;
                content = content.Trim();
                if (content.Length > 200) content = content[..200];
                list.Add(new TodoistTask(id, content, due, prio));
                if (list.Count >= 50) break;
            }
        }
        catch (JsonException) { }
        return list.OrderByDescending(t => t.Priority).ThenBy(t => t.Due ?? "9999", StringComparer.Ordinal).ToList();
    }

    public static string QuickAddBody(string text) => JsonSerializer.Serialize(new { text = text.Trim() });
}

/// <summary>Estado de uma entidade do Home Assistant.</summary>
public sealed record HaEntity(string Id, string Name, string State)
{
    public string Domain => Id.Split('.')[0];
}

/// <summary>Home Assistant: endereço local, entidades e o serviço de cada ação.</summary>
public static partial class HomeAssistantRules
{
    [GeneratedRegex(@"^[a-z_]{2,32}\.[a-z0-9_]{1,64}$")]
    private static partial Regex EntityId();

    public static bool IsEntityId(string id) => EntityId().IsMatch(id);

    /// <summary>Domínios que o widget sabe ligar/desligar (trancas pedem confirmação; o resto só mostra o estado).</summary>
    public static bool CanToggle(string domain) => domain is "light" or "switch" or "fan" or "input_boolean" or "cover" or "lock" or "media_player" or "scene" or "script";

    public static bool NeedsConfirmation(string domain) => domain is "lock" or "cover";

    /// <summary>Serviço do clique: cena/script = ativar; tranca = trancar/destrancar; resto = alternar.</summary>
    public static string Service(HaEntity e) => e.Domain switch
    {
        "scene" => "scene/turn_on",
        "script" => "script/turn_on",
        "lock" => e.State == "locked" ? "lock/unlock" : "lock/lock",
        "cover" => e.State is "open" or "opening" ? "cover/close_cover" : "cover/open_cover",
        _ => e.Domain + "/toggle",
    };

    /// <summary>
    /// Endereço aceito: https em qualquer lugar; http só na rede de casa (IP privado, localhost, *.local, *.lan, *.home.arpa),
    /// porque a maioria das instalações do Home Assistant não tem certificado. Sem usuário/senha na URL, sem caminho.
    /// </summary>
    public static bool IsAllowedBase(string? url, out Uri? baseUri)
    {
        baseUri = null;
        if (!Uri.TryCreate(url?.Trim().TrimEnd('/'), UriKind.Absolute, out var u)) return false;
        if (!string.IsNullOrEmpty(u.UserInfo) || u.AbsolutePath is not ("/" or "") || !string.IsNullOrEmpty(u.Query)) return false;
        if (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && IsHomeNetwork(u.Host)))
        {
            baseUri = new Uri(u.GetLeftPart(UriPartial.Authority));
            return true;
        }
        return false;
    }

    public static bool IsHomeNetwork(string host)
    {
        host = host.Trim('[', ']').ToLowerInvariant();
        if (host is "localhost" || host.EndsWith(".local", StringComparison.Ordinal) || host.EndsWith(".lan", StringComparison.Ordinal) || host.EndsWith(".home.arpa", StringComparison.Ordinal)) return true;
        if (!IPAddress.TryParse(host, out var ip)) return host == "homeassistant";
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6) return ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    /// <summary>Lê <c>/api/states/&lt;id&gt;</c>: <c>{"entity_id":…,"state":"on","attributes":{"friendly_name":…}}</c>.</summary>
    public static HaEntity? ParseState(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return null;
            string? id = r.TryGetProperty("entity_id", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
            string? state = r.TryGetProperty("state", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            if (id is null || !IsEntityId(id) || state is null) return null;
            string name = r.TryGetProperty("attributes", out var a) && a.ValueKind == JsonValueKind.Object && a.TryGetProperty("friendly_name", out var f) && f.ValueKind == JsonValueKind.String
                ? f.GetString() ?? id : id;
            if (name.Length > 60) name = name[..60];
            if (state.Length > 40) state = state[..40];
            return new HaEntity(id, name, state);
        }
        catch (JsonException) { return null; }
    }

    public static bool IsOn(HaEntity e) => e.State is "on" or "open" or "unlocked" or "playing" or "home";
}

/// <summary>Diagnóstico exportado pelo usuário: tira o nome de usuário, a pasta pessoal e qualquer coisa com cara de token.</summary>
public static partial class DiagnosticsRules
{
    [GeneratedRegex(@"(?i)(bearer\s+)[A-Za-z0-9\-\._~\+/]{8,}=*")]
    private static partial Regex BearerToken();

    [GeneratedRegex(@"\b(gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|sk-[A-Za-z0-9\-_]{16,}|rk_live_[A-Za-z0-9]{10,}|sk_live_[A-Za-z0-9]{10,}|xox[abp]-[A-Za-z0-9\-]{10,}|eyJ[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{5,})")]
    private static partial Regex KnownTokens();

    [GeneratedRegex(@"(?i)(""(?:token|apikey|api_key|secret|password|access_token|refresh_token|key)""\s*:\s*"")[^""]*("")")]
    private static partial Regex JsonSecrets();

    public static string Redact(string text, string? userProfile, string? userName)
    {
        if (string.IsNullOrEmpty(text)) return text;
        if (!string.IsNullOrWhiteSpace(userProfile) && userProfile.Length > 3)
        {
            text = text.Replace(userProfile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
            text = text.Replace(userProfile.Replace("\\", "\\\\"), "%USERPROFILE%", StringComparison.OrdinalIgnoreCase); // dentro de JSON
        }
        if (!string.IsNullOrWhiteSpace(userName) && userName.Length >= 3)
            text = Regex.Replace(text, @"(?i)(?<![A-Za-z0-9])" + Regex.Escape(userName) + @"(?![A-Za-z0-9])", "<user>");
        text = BearerToken().Replace(text, "$1<redacted>");
        text = KnownTokens().Replace(text, "<redacted>");
        text = JsonSecrets().Replace(text, "$1<redacted>$2");
        return text;
    }
}
