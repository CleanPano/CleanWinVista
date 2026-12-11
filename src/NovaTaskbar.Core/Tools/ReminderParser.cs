using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NovaTaskbar.Core.Tools;

/// <summary>
/// Lembrete escrito como se fala ("ligar mãe 18h", "dentista amanhã 9:30", "relatório sexta 10h", "chá em 5 min").
/// Ideia vista no PixelPerch (github.com/Rover1218/PixelPerch, MIT); regras e código próprios. Entende português,
/// inglês e espanhol, sem depender do idioma da interface. Função pura (testável): recebe "agora" e o dia escolhido.
/// </summary>
public static partial class ReminderParser
{
    public readonly record struct Result(string Title, DateTime When, bool HasTime, bool Relative);

    /// <summary>Hora usada quando só o dia foi dito ("dentista amanhã").</summary>
    public static readonly TimeOnly DefaultTime = new(9, 0);

    /// <param name="text">O que a pessoa digitou.</param>
    /// <param name="now">Agora (hora local).</param>
    /// <param name="pickedDay">Dia escolhido no calendário (vale quando o texto não diz o dia).</param>
    /// <returns>null quando não há quando (nem hora, nem dia, nem "em N min") ou não sobra título.</returns>
    public static Result? Parse(string? text, DateTime now, DateOnly? pickedDay = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string original = Regex.Replace(text.Trim(), @"\s+", " ");
        string norm = Normalize(original);
        var used = new bool[norm.Length];

        // ---- 1. Relativo: "em 5 min", "in 2 hours", "en 10 minutos", "daqui a 1 h"
        TimeSpan? relative = null;
        var rel = RelativeRx().Match(norm);
        if (rel.Success)
        {
            double n = double.Parse(rel.Groups["n"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            string unit = rel.Groups["u"].Value;
            relative = unit.StartsWith('h') ? TimeSpan.FromHours(n)
                : unit.StartsWith('d') ? TimeSpan.FromDays(n)
                : unit.StartsWith('s') ? TimeSpan.FromSeconds(n)
                : TimeSpan.FromMinutes(n);
            if (relative <= TimeSpan.Zero || relative > TimeSpan.FromDays(366)) relative = null;
            else Mark(used, rel);
        }

        // ---- 2. Dia
        DateOnly? day = null;
        if (relative is null)
        {
            var today = DateOnly.FromDateTime(now);
            var d = DayRx().Match(norm);
            if (d.Success)
            {
                string w = d.Groups["d"].Value;
                if (w is "hoje" or "today" or "hoy") day = today;
                else if (w is "amanha" or "tomorrow" or "manana") day = today.AddDays(1);
                else if (w.StartsWith("depois de amanha", StringComparison.Ordinal) || w.StartsWith("day after tomorrow", StringComparison.Ordinal) || w.StartsWith("pasado manana", StringComparison.Ordinal)) day = today.AddDays(2);
                Mark(used, d);
            }
            else
            {
                var wd = WeekdayRx().Match(norm);
                if (wd.Success && Weekday(wd.Groups["w"].Value) is { } dow)
                {
                    int ahead = ((int)dow - (int)now.DayOfWeek + 7) % 7;
                    if (ahead == 0) ahead = 7; // "sexta" dita numa sexta = a próxima
                    day = today.AddDays(ahead);
                    Mark(used, wd);
                }
                else
                {
                    var dm = DateRx().Match(norm); // 25/12, 25/12/2026
                    if (dm.Success && TryDate(dm, now, out var date))
                    {
                        day = date;
                        Mark(used, dm);
                    }
                }
            }
        }

        // ---- 3. Hora
        TimeOnly? time = null;
        if (relative is null)
        {
            var named = NamedTimeRx().Match(norm);
            if (named.Success && !Overlaps(used, named))
            {
                time = named.Groups["t"].Value is "meia-noite" or "meia noite" or "midnight" or "medianoche" ? new TimeOnly(0, 0) : new TimeOnly(12, 0);
                Mark(used, named);
            }
            else
            {
                foreach (Match t in TimeRx().Matches(norm))
                {
                    if (Overlaps(used, t) || !TryTime(t, out var tt)) continue;
                    time = tt;
                    Mark(used, t);
                    break;
                }
            }
        }

        if (relative is null && day is null && time is null) return null;

        // ---- 4. Título: o que sobrou, sem as palavras de ligação nas pontas ("às", "at", "a las"…)
        var sb = new StringBuilder();
        for (int i = 0; i < original.Length; i++) sb.Append(used[i] ? ' ' : original[i]);
        string title = Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        title = TrimConnectors(title);
        if (title.Length == 0) return null;

        if (relative is { } r) return new Result(title, now + r, true, true);

        var baseDay = day ?? pickedDay ?? DateOnly.FromDateTime(now);
        var when = baseDay.ToDateTime(time ?? DefaultTime);
        // Só a hora, e ela já passou hoje: é amanhã (o "ligar mãe 18h" dito às 20h).
        if (day is null && pickedDay is null && time is not null && when <= now) when = when.AddDays(1);
        return new Result(title, when, time is not null, false);
    }

    /// <summary>Frase curta do que foi entendido, para mostrar enquanto a pessoa digita.</summary>
    public static string Describe(Result r, DateTime now, CultureInfo culture)
    {
        var today = DateOnly.FromDateTime(now);
        var d = DateOnly.FromDateTime(r.When);
        string dayText = d == today ? Localization.L.T("today") : d == today.AddDays(1) ? Localization.L.T("tomorrow") : r.When.ToString("ddd d MMM", culture).Replace(".", "");
        return $"{r.Title} · {dayText} {r.When:HH:mm}";
    }

    // ------------------------------------------------------------------ peças

    private static bool TryTime(Match m, out TimeOnly t)
    {
        t = default;
        if (!int.TryParse(m.Groups["h"].Value, out int h)) return false;
        int min = m.Groups["m"].Success && m.Groups["m"].Value.Length > 0 ? int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture) : 0;
        string ampm = m.Groups["ap"].Value;
        bool hasMarker = m.Groups["mk"].Success && m.Groups["mk"].Value.Length > 0;
        bool hasColon = m.Groups["m"].Success && m.Groups["m"].Value.Length > 0; // 18:30, 18h30, 18.30
        bool hasPrefix = m.Groups["pre"].Success && m.Groups["pre"].Value.Length > 0;
        // Número solto ("ligar 3") não é hora: precisa de h, :mm, am/pm ou "às/at/a las".
        if (ampm.Length == 0 && !hasMarker && !hasColon && !hasPrefix) return false;
        if (ampm.Length > 0)
        {
            if (h is < 1 or > 12) return false;
            if (ampm.StartsWith('p') && h != 12) h += 12;
            if (ampm.StartsWith('a') && h == 12) h = 0;
        }
        if (h is < 0 or > 23 || min is < 0 or > 59) return false;
        t = new TimeOnly(h, min);
        return true;
    }

    private static bool TryDate(Match m, DateTime now, out DateOnly d)
    {
        d = default;
        int a = int.Parse(m.Groups["a"].Value, CultureInfo.InvariantCulture), b = int.Parse(m.Groups["b"].Value, CultureInfo.InvariantCulture);
        int year = m.Groups["y"].Success && m.Groups["y"].Value.Length > 0 ? int.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture) : now.Year;
        if (year < 100) year += 2000;
        // Dia/mês (pt/es) por padrão; mês/dia só quando o 1º número não cabe como mês e o 2º cabe como dia… o contrário.
        int day = a, month = b;
        if (month > 12 && day <= 12) (day, month) = (month, day);
        if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return false;
        d = new DateOnly(year, month, day);
        if (!m.Groups["y"].Success || m.Groups["y"].Value.Length == 0)
            if (d < DateOnly.FromDateTime(now)) d = d.AddYears(1);
        return true;
    }

    private static DayOfWeek? Weekday(string w) => w switch
    {
        "domingo" or "sunday" or "sun" or "dom" => DayOfWeek.Sunday,
        "segunda" or "segunda-feira" or "monday" or "mon" or "lunes" or "seg" => DayOfWeek.Monday,
        "terca" or "terca-feira" or "tuesday" or "tue" or "martes" or "ter" => DayOfWeek.Tuesday,
        "quarta" or "quarta-feira" or "wednesday" or "wed" or "miercoles" or "qua" => DayOfWeek.Wednesday,
        "quinta" or "quinta-feira" or "thursday" or "thu" or "jueves" or "qui" => DayOfWeek.Thursday,
        "sexta" or "sexta-feira" or "friday" or "fri" or "viernes" or "sex" => DayOfWeek.Friday,
        "sabado" or "saturday" or "sat" or "sab" => DayOfWeek.Saturday,
        _ => null,
    };

    private static readonly string[] Connectors =
    [
        "as", "às", "a", "at", "on", "em", "no", "na", "nas", "nos", "in", "en", "el", "la", "las", "los", "para", "de", "do", "da",
        "by", "for", "por", "-", "–", ",", "proxima", "próxima", "proximo", "próximo", "next", "this", "esta", "este", "essa", "esse",
        "daqui", "dentro", "within", "after", "depois", "despues", "después",
    ];

    private static string TrimConnectors(string s)
    {
        var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        bool IsConn(string w) => Connectors.Contains(w.ToLowerInvariant().Trim(',', '.', ';', ':'));
        while (words.Count > 0 && IsConn(words[^1])) words.RemoveAt(words.Count - 1);
        while (words.Count > 0 && IsConn(words[0])) words.RemoveAt(0);
        // Ligações soltas no meio, que sobraram de "amanhã às 9" ("dentista às"): só as que ficaram duplicadas.
        return string.Join(' ', words).Trim(' ', ',', '-', '–');
    }

    private static void Mark(bool[] used, Match m)
    {
        for (int i = m.Index; i < m.Index + m.Length && i < used.Length; i++) used[i] = true;
    }

    private static bool Overlaps(bool[] used, Match m)
    {
        for (int i = m.Index; i < m.Index + m.Length && i < used.Length; i++) if (used[i]) return true;
        return false;
    }

    /// <summary>Minúsculas e sem acentos, com o MESMO comprimento do original (os índices batem).</summary>
    public static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            string d = char.ToLowerInvariant(c).ToString().Normalize(NormalizationForm.FormD);
            char b = d.Length > 0 ? d[0] : c;
            sb.Append(CharUnicodeInfo.GetUnicodeCategory(b) == UnicodeCategory.NonSpacingMark ? c : b);
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"(?<![\p{L}\d])(?:(?:em|in|en|daqui a|dentro de|within|after|depois de|despues de)\s+)(?<n>\d+(?:[.,]\d+)?)\s*(?<u>minutos?|mins?|m|horas?|hours?|hrs?|h|segundos?|seconds?|secs?|s|dias?|days?|d)(?![\p{L}])", RegexOptions.CultureInvariant)]
    private static partial Regex RelativeRx();

    [GeneratedRegex(@"(?<![\p{L}])(?<d>depois de amanha|day after tomorrow|pasado manana|hoje|today|hoy|amanha|tomorrow|manana)(?![\p{L}])", RegexOptions.CultureInvariant)]
    private static partial Regex DayRx();

    [GeneratedRegex(@"(?<![\p{L}])(?:(?:na|no|on|el|this|next|proxima|proximo|esta|este)\s+)?(?<w>segunda-feira|terca-feira|quarta-feira|quinta-feira|sexta-feira|domingo|segunda|terca|quarta|quinta|sexta|sabado|sunday|monday|tuesday|wednesday|thursday|friday|saturday|lunes|martes|miercoles|jueves|viernes)(?![\p{L}])", RegexOptions.CultureInvariant)]
    private static partial Regex WeekdayRx();

    [GeneratedRegex(@"(?<![\d/])(?:(?:em|on|el|dia|day)\s+)?(?<a>\d{1,2})/(?<b>\d{1,2})(?:/(?<y>\d{2,4}))?(?![\d/])", RegexOptions.CultureInvariant)]
    private static partial Regex DateRx();

    [GeneratedRegex(@"(?<![\p{L}])(?:(?:ao|at|al|a o)\s+)?(?<t>meio-dia|meio dia|meia-noite|meia noite|noon|midnight|mediodia|medianoche)(?![\p{L}])", RegexOptions.CultureInvariant)]
    private static partial Regex NamedTimeRx();

    [GeneratedRegex(@"(?<![\p{L}\d:])(?<pre>(?:as|a|at|a las|a la|pelas|by)\s+)?(?<h>\d{1,2})(?:(?::|h|\.)(?<m>\d{2}))?\s*(?<mk>h(?:oras?|rs?)?(?![\p{L}])|horas?)?\s*(?<ap>a\.?m\.?|p\.?m\.?)?(?![\p{L}\d])", RegexOptions.CultureInvariant)]
    private static partial Regex TimeRx();
}
