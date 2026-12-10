using System.Globalization;

namespace NovaTaskbar.Core.Widgets;

/// <summary>Estado de um agente de IA rodando num terminal (Claude Code etc.).</summary>
public enum AgentState { Idle, Working, Waiting, Done }

/// <summary>Mensagem de um hook de agente: <c>v1\t&lt;sessão&gt;\t&lt;estado&gt;\t&lt;pid,pid,…&gt;</c>.</summary>
public readonly record struct AgentMessage(string Session, string State, IReadOnlyList<int> Pids)
{
    public const string Version = "v1";
    public const int MaxLength = 2048;
    public const int MaxPids = 64;

    public string Format() => string.Join('\t', Version, Session, State, string.Join(',', Pids));

    /// <summary>Valida tudo o que vem de outro processo: tamanho, versão, sessão, estado e PIDs.</summary>
    public static bool TryParse(string? text, out AgentMessage message)
    {
        message = default;
        if (string.IsNullOrEmpty(text) || text.Length > MaxLength) return false;
        var parts = text.TrimEnd('\r', '\n').Split('\t');
        if (parts.Length != 4 || parts[0] != Version) return false;
        if (!IsValidSession(parts[1]) || !AgentBoard.IsKnownState(parts[2])) return false;
        message = new AgentMessage(parts[1], parts[2], ParsePids(parts[3]));
        return true;
    }

    public static bool IsValidSession(string s) =>
        s.Length is > 0 and <= 128 && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':');

    public static IReadOnlyList<int> ParsePids(string csv)
    {
        var list = new List<int>();
        foreach (var p in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (list.Count >= MaxPids) break;
            if (int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out int pid) && pid > 4 && !list.Contains(pid)) list.Add(pid);
        }
        return list;
    }
}

/// <summary>
/// Quadro dos agentes (ideia do Spaces Dock: selo no ícone do terminal). Cada sessão guarda o estado e os PIDs
/// ancestrais do agente; o Dock pergunta qual selo mostrar para um app a partir dos PIDs das suas janelas.
/// </summary>
public sealed class AgentBoard
{
    /// <summary>Trabalhando sem notícia há mais que isso = provavelmente fechado sem aviso.</summary>
    public static readonly TimeSpan WorkingStale = TimeSpan.FromMinutes(30);
    /// <summary>O ✓ some sozinho depois disso.</summary>
    public static readonly TimeSpan DoneHold = TimeSpan.FromMinutes(15);
    public const int MaxSessions = 32;

    private sealed record Session(AgentState State, IReadOnlyList<int> Pids, DateTime Updated);
    private readonly Dictionary<string, Session> _sessions = new(StringComparer.Ordinal);

    public int Count => _sessions.Count;

    public static bool IsKnownState(string s) => s is "working" or "waiting" or "done" or "end" or "idle";

    /// <summary>Aplica um evento. "end" remove a sessão. Retorna true se algo mudou.</summary>
    public bool Apply(AgentMessage m, DateTime now)
    {
        if (m.State == "end")
            return _sessions.Remove(m.Session);
        var state = m.State switch
        {
            "working" => AgentState.Working,
            "waiting" => AgentState.Waiting,
            "done" => AgentState.Done,
            _ => AgentState.Idle,
        };
        var pids = m.Pids.Count > 0 ? m.Pids : _sessions.TryGetValue(m.Session, out var old) ? old.Pids : [];
        if (!_sessions.ContainsKey(m.Session) && _sessions.Count >= MaxSessions)
        {
            var oldest = _sessions.MinBy(kv => kv.Value.Updated).Key;
            _sessions.Remove(oldest);
        }
        bool changed = !_sessions.TryGetValue(m.Session, out var prev) || prev.State != state;
        _sessions[m.Session] = new Session(state, pids, now);
        return changed;
    }

    /// <summary>Selo de um app: o mais urgente entre as sessões ligadas às suas janelas (esperando &gt; trabalhando &gt; pronto).</summary>
    public AgentState For(IEnumerable<int> windowPids, DateTime now)
    {
        var set = windowPids as ISet<int> ?? windowPids.ToHashSet();
        if (set.Count == 0) return AgentState.Idle;
        var best = AgentState.Idle;
        foreach (var s in _sessions.Values)
        {
            var effective = Effective(s, now);
            if (effective == AgentState.Idle || !s.Pids.Any(set.Contains)) continue;
            if (Rank(effective) > Rank(best)) best = effective;
        }
        return best;
    }

    /// <summary>O usuário olhou o terminal: os ✓ das sessões desse app somem.</summary>
    public bool Acknowledge(IEnumerable<int> windowPids, DateTime now)
    {
        var set = windowPids.ToHashSet();
        bool changed = false;
        foreach (var (key, s) in _sessions.ToList())
            if (s.State == AgentState.Done && s.Pids.Any(set.Contains)) { _sessions[key] = s with { State = AgentState.Idle, Updated = now }; changed = true; }
        return changed;
    }

    /// <summary>Remove sessões vencidas. Retorna true se algo sumiu.</summary>
    public bool Expire(DateTime now)
    {
        bool changed = false;
        foreach (var (key, s) in _sessions.ToList())
            if (now - s.Updated > TimeSpan.FromHours(6) || (Effective(s, now) == AgentState.Idle && s.State != AgentState.Idle))
            { _sessions.Remove(key); changed = true; }
        return changed;
    }

    private static AgentState Effective(Session s, DateTime now) => s.State switch
    {
        AgentState.Working when now - s.Updated > WorkingStale => AgentState.Idle,
        AgentState.Done when now - s.Updated > DoneHold => AgentState.Idle,
        _ => s.State,
    };

    private static int Rank(AgentState s) => s switch { AgentState.Waiting => 3, AgentState.Working => 2, AgentState.Done => 1, _ => 0 };
}
