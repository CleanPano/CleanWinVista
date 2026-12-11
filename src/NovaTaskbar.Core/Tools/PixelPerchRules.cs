using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace NovaTaskbar.Core.Tools;

// ============================================================================================================
// Ideias do PixelPerch (github.com/Rover1218/PixelPerch, MIT) — só as ideias; regras e código próprios.
// Tudo aqui é puro (sem Windows) e testado em PixelPerchTests.cs.
// ============================================================================================================

// ------------------------------------------------------------------------------------------------ clipboard

[JsonConverter(typeof(JsonStringEnumConverter<ClipKind>))]
public enum ClipKind { Text, Image, Files }

/// <summary>Um item do histórico da área de transferência.</summary>
public sealed class ClipItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public ClipKind Kind { get; set; }
    /// <summary>Texto (Text) ou nomes dos arquivos (Files, um por linha) — também é o que a busca procura.</summary>
    public string Text { get; set; } = "";
    /// <summary>Imagem: nome do arquivo PNG (criptografado) na pasta do histórico.</summary>
    public string? ImageFile { get; set; }
    /// <summary>Imagem: impressão digital do conteúdo (para não repetir a mesma cópia).</summary>
    public string? Hash { get; set; }
    public List<string> Files { get; set; } = new();
    public bool Pinned { get; set; }
    public DateTime Copied { get; set; } = DateTime.Now;
}

public static class ClipboardRules
{
    public const int MaxItems = 200;
    public const int MaxTextLength = 100_000;
    /// <summary>Limite do espaço das imagens (bytes); as mais antigas não fixadas saem primeiro.</summary>
    public const long MaxImageBytes = 200L * 1024 * 1024;

    /// <summary>
    /// Formatos que gerenciadores de senha (e apps que copiam segredos) põem junto da cópia para pedir que o histórico
    /// a ignore — a mesma convenção que o histórico do Windows (Win+V) respeita.
    /// </summary>
    public static readonly string[] SensitiveFormats =
    [
        "ExcludeClipboardContentFromMonitorProcessing",
        "Clipboard Viewer Ignore",
    ];

    /// <param name="formats">Formatos presentes na cópia.</param>
    /// <param name="canIncludeInHistory">Valor do formato "CanIncludeInClipboardHistory" (null = ausente).</param>
    public static bool IsSensitive(IEnumerable<string> formats, int? canIncludeInHistory = null) =>
        canIncludeInHistory == 0 || formats.Any(f => SensitiveFormats.Contains(f, StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// Põe o item no topo (repetição vira a mesma entrada, mantendo "fixado"), e corta o excesso pelos mais antigos
    /// não fixados. Devolve os itens descartados (para apagar as imagens deles).
    /// </summary>
    public static List<ClipItem> Add(List<ClipItem> list, ClipItem item, Func<ClipItem, long>? imageSize = null)
    {
        var removed = new List<ClipItem>();
        var same = list.FirstOrDefault(i => SameContent(i, item));
        if (same != null)
        {
            list.Remove(same);
            item.Pinned |= same.Pinned;
            item.Id = same.Id;
            if (same.ImageFile != null && same.ImageFile != item.ImageFile) removed.Add(same);
        }
        list.Insert(0, item);
        while (list.Count > MaxItems && list.LastOrDefault(i => !i.Pinned) is { } old)
        {
            list.Remove(old);
            removed.Add(old);
        }
        if (imageSize != null)
        {
            long total = list.Where(i => i.Kind == ClipKind.Image).Sum(imageSize);
            while (total > MaxImageBytes && list.LastOrDefault(i => i.Kind == ClipKind.Image && !i.Pinned && i != item) is { } img)
            {
                total -= imageSize(img);
                list.Remove(img);
                removed.Add(img);
            }
        }
        return removed;
    }

    public static bool SameContent(ClipItem a, ClipItem b) => a.Kind == b.Kind && a.Kind switch
    {
        ClipKind.Image => a.Hash != null && a.Hash == b.Hash,
        ClipKind.Files => a.Files.SequenceEqual(b.Files, StringComparer.OrdinalIgnoreCase),
        _ => a.Text == b.Text,
    };

    /// <summary>Fixados primeiro, depois do mais novo para o mais antigo; a busca olha o texto e os nomes de arquivo.</summary>
    public static IEnumerable<ClipItem> View(IEnumerable<ClipItem> list, string? query)
    {
        var q = (query ?? "").Trim();
        return list
            .Where(i => q.Length == 0 || i.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase))
            .OrderByDescending(i => i.Pinned).ThenByDescending(i => i.Copied);
    }

    /// <summary>Uma linha curta para a lista.</summary>
    public static string Preview(ClipItem i, int max = 140)
    {
        string s = i.Kind == ClipKind.Files ? string.Join(", ", i.Files.Select(Path.GetFileName)) : i.Text;
        s = s.Replace("\r", " ").Replace('\n', ' ').Replace('\t', ' ').Trim();
        while (s.Contains("  ", StringComparison.Ordinal)) s = s.Replace("  ", " ", StringComparison.Ordinal);
        return s.Length > max ? s[..max] + "…" : s;
    }
}

// ------------------------------------------------------------------------------------------------ tempo de tela

/// <summary>Tempo de um app num dia (segundos): na frente e em segundo plano.</summary>
public sealed class AppTime
{
    public double Front { get; set; }
    public double Back { get; set; }
}

/// <summary>Tempo de tela: dia ("yyyy-MM-dd") → app (nome amigável) → tempos. Só nomes de app e minutos; nunca sai do PC.</summary>
public sealed class ScreenTimeData
{
    public Dictionary<string, Dictionary<string, AppTime>> Days { get; set; } = new();
}

public static class ScreenTimeRules
{
    public const int KeepDays = 14;
    /// <summary>Sem mexer no mouse/teclado por mais que isso, a pessoa não está no PC: nada é contado.</summary>
    public static readonly TimeSpan IdleAfter = TimeSpan.FromMinutes(3);

    public static string Key(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static void Add(ScreenTimeData data, DateOnly day, string app, double seconds, bool front)
    {
        if (string.IsNullOrWhiteSpace(app) || seconds <= 0 || seconds > 3600) return;
        if (!data.Days.TryGetValue(Key(day), out var apps)) data.Days[Key(day)] = apps = new(StringComparer.OrdinalIgnoreCase);
        if (!apps.TryGetValue(app, out var t)) apps[app] = t = new AppTime();
        if (front) t.Front += seconds; else t.Back += seconds;
    }

    /// <summary>Apaga dias com mais de <see cref="KeepDays"/> dias (e datas ilegíveis).</summary>
    public static int Prune(ScreenTimeData data, DateOnly today)
    {
        var old = data.Days.Keys.Where(k => !DateOnly.TryParseExact(k, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) || today.DayNumber - d.DayNumber >= KeepDays).ToList();
        foreach (var k in old) data.Days.Remove(k);
        return old.Count;
    }

    public readonly record struct Row(string App, double Front, double Back);

    /// <summary>Apps de um período (últimos <paramref name="days"/> dias até hoje), do mais usado para o menos.</summary>
    public static List<Row> Top(ScreenTimeData data, DateOnly today, int days = 1)
    {
        var sum = new Dictionary<string, (double F, double B)>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < days; i++)
        {
            if (!data.Days.TryGetValue(Key(today.AddDays(-i)), out var apps)) continue;
            foreach (var (app, t) in apps)
            {
                sum.TryGetValue(app, out var s);
                sum[app] = (s.F + t.Front, s.B + t.Back);
            }
        }
        return sum.Select(kv => new Row(kv.Key, kv.Value.F, kv.Value.B)).OrderByDescending(r => r.Front).ThenByDescending(r => r.Back).ToList();
    }

    /// <summary>Total na frente de cada um dos últimos <paramref name="days"/> dias (o mais antigo primeiro).</summary>
    public static List<(DateOnly Day, double Front)> Daily(ScreenTimeData data, DateOnly today, int days = 7) =>
        Enumerable.Range(0, days).Select(i => today.AddDays(-(days - 1 - i)))
            .Select(d => (d, data.Days.TryGetValue(Key(d), out var apps) ? apps.Values.Sum(t => t.Front) : 0)).ToList();

    /// <summary>"2 h 05 min", "12 min", "&lt; 1 min".</summary>
    public static string Format(double seconds)
    {
        int m = (int)Math.Round(seconds / 60);
        if (m < 1) return "< 1 min";
        return m >= 60 ? $"{m / 60} h {m % 60:00} min" : $"{m} min";
    }
}

// ------------------------------------------------------------------------------------------------ busca: recentes

public sealed class RecentItem
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public DateTime Opened { get; set; } = DateTime.Now;
}

public static class RecentRules
{
    public const int Max = 10;

    public static void Touch(List<RecentItem> list, string name, string path, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        list.RemoveAll(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, new RecentItem { Name = name, Path = path, Opened = now });
        if (list.Count > Max) list.RemoveRange(Max, list.Count - Max);
    }
}

// ------------------------------------------------------------------------------------------------ atualizações

public static class UpdateRules
{
    public const string Repo = "CleanPano/CleanWinVista";
    public static readonly TimeSpan CheckEvery = TimeSpan.FromHours(6);

    /// <summary>Compara "1.0.12" com "v1.0.13" (pré-lançamentos "-beta" contam como mais antigos).</summary>
    public static int Compare(string a, string b)
    {
        static (Version V, bool Pre) P(string s)
        {
            s = s.Trim().TrimStart('v', 'V');
            bool pre = s.Contains('-');
            if (pre) s = s[..s.IndexOf('-')];
            var parts = s.Split('.').Select(x => int.TryParse(x, out int n) ? n : 0).Concat([0, 0, 0]).Take(4).ToArray();
            return (new Version(parts[0], parts[1], parts[2], parts[3]), pre);
        }
        var (va, pa) = P(a);
        var (vb, pb) = P(b);
        int c = va.CompareTo(vb);
        return c != 0 ? c : pa == pb ? 0 : pa ? -1 : 1;
    }

    /// <summary>O instalador da versão no release (ex.: CleanWinVista-Setup-1.0.13.exe).</summary>
    public static string? PickInstaller(IEnumerable<string> assets) =>
        assets.FirstOrDefault(a => a.StartsWith("CleanWinVista-Setup", StringComparison.OrdinalIgnoreCase) && a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

    /// <summary>A assinatura fica ao lado, com o mesmo nome + ".sig".</summary>
    public static string SignatureName(string installer) => installer + ".sig";

    /// <summary>
    /// Confere a assinatura ECDSA P-256 (SHA-256, formato IEEE P1363 em base64) do instalador com a chave pública do projeto
    /// (SubjectPublicKeyInfo em base64). Sem chave, nada é aceito.
    /// </summary>
    public static bool Verify(Stream file, string signatureBase64, string? publicKeyBase64)
    {
        if (string.IsNullOrWhiteSpace(publicKeyBase64) || string.IsNullOrWhiteSpace(signatureBase64)) return false;
        try
        {
            using var ec = ECDsa.Create();
            ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64.Trim()), out _);
            if (ec.KeySize != 256) return false;
            return ec.VerifyData(file, Convert.FromBase64String(signatureBase64.Trim()), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException) { return false; }
    }
}

// ------------------------------------------------------------------------------------------------ conversor de arquivos

[JsonConverter(typeof(JsonStringEnumConverter<ConvertFamily>))]
public enum ConvertFamily { None, Picture, Sound, Video, Pdf, Document, Sheet, Slides }

public static class ConvertRules
{
    private static readonly Dictionary<string, ConvertFamily> Families = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = ConvertFamily.Picture, [".jpg"] = ConvertFamily.Picture, [".jpeg"] = ConvertFamily.Picture, [".bmp"] = ConvertFamily.Picture,
        [".gif"] = ConvertFamily.Picture, [".tif"] = ConvertFamily.Picture, [".tiff"] = ConvertFamily.Picture, [".webp"] = ConvertFamily.Picture,
        [".heic"] = ConvertFamily.Picture, [".ico"] = ConvertFamily.Picture,
        [".mp3"] = ConvertFamily.Sound, [".m4a"] = ConvertFamily.Sound, [".wav"] = ConvertFamily.Sound, [".flac"] = ConvertFamily.Sound,
        [".wma"] = ConvertFamily.Sound, [".aac"] = ConvertFamily.Sound, [".ogg"] = ConvertFamily.Sound,
        [".mp4"] = ConvertFamily.Video, [".mov"] = ConvertFamily.Video, [".mkv"] = ConvertFamily.Video, [".avi"] = ConvertFamily.Video,
        [".wmv"] = ConvertFamily.Video, [".webm"] = ConvertFamily.Video, [".m4v"] = ConvertFamily.Video,
        [".pdf"] = ConvertFamily.Pdf,
        [".docx"] = ConvertFamily.Document, [".doc"] = ConvertFamily.Document, [".rtf"] = ConvertFamily.Document, [".odt"] = ConvertFamily.Document, [".txt"] = ConvertFamily.Document,
        [".xlsx"] = ConvertFamily.Sheet, [".xls"] = ConvertFamily.Sheet, [".ods"] = ConvertFamily.Sheet, [".csv"] = ConvertFamily.Sheet,
        [".pptx"] = ConvertFamily.Slides, [".ppt"] = ConvertFamily.Slides, [".odp"] = ConvertFamily.Slides,
    };

    public static ConvertFamily FamilyOf(string path) => Families.TryGetValue(Path.GetExtension(path), out var f) ? f : ConvertFamily.None;

    /// <summary>Destinos possíveis ("png", "jpg", "pdf-all" = um PDF com todas as imagens, "mp4-small", "audio" = só o som…).</summary>
    public static IReadOnlyList<string> Targets(ConvertFamily f) => f switch
    {
        ConvertFamily.Picture => ["png", "jpg", "tiff", "bmp", "pdf-all"],
        ConvertFamily.Sound => ["mp3", "m4a", "wav", "flac"],
        ConvertFamily.Video => ["mp4", "mp4-small", "m4a"],
        ConvertFamily.Pdf => ["png", "docx"],
        ConvertFamily.Document => ["pdf", "docx", "txt", "rtf"],
        ConvertFamily.Sheet => ["pdf", "xlsx", "csv"],
        ConvertFamily.Slides => ["pdf", "pptx", "png"],
        _ => [],
    };

    /// <summary>Destinos que servem para todos os arquivos escolhidos (mesma família).</summary>
    public static IReadOnlyList<string> CommonTargets(IEnumerable<string> paths)
    {
        var fams = paths.Select(FamilyOf).Distinct().ToList();
        return fams.Count == 1 ? Targets(fams[0]) : [];
    }

    /// <summary>Documentos (Word/Excel/PowerPoint/ODF) precisam do LibreOffice; o resto o Windows faz sozinho.</summary>
    public static bool NeedsOffice(ConvertFamily f, string target) =>
        f is ConvertFamily.Document or ConvertFamily.Sheet or ConvertFamily.Slides || (f == ConvertFamily.Pdf && target == "docx");

    /// <summary>
    /// Caminho do arquivo novo, ao lado do original e sem nunca sobrescrever: "foto.png" → "foto.jpg", ou "foto (2).jpg"
    /// se já existir. <paramref name="exists"/> permite testar sem disco.
    /// </summary>
    public static string OutputPath(string source, string extension, Func<string, bool> exists, string? suffix = null)
    {
        string dir = Path.GetDirectoryName(source) ?? "";
        string name = Path.GetFileNameWithoutExtension(source) + (suffix ?? "");
        string ext = extension.StartsWith('.') ? extension : "." + extension;
        string p = Path.Combine(dir, name + ext);
        for (int n = 2; exists(p) || string.Equals(p, source, StringComparison.OrdinalIgnoreCase); n++)
            p = Path.Combine(dir, $"{name} ({n}){ext}");
        return p;
    }
}

// ------------------------------------------------------------------------------------------------ popups (OSD)

[JsonConverter(typeof(JsonStringEnumConverter<OsdKind>))]
public enum OsdKind { Volume, Mute, Brightness, Mic, CapsLock, Bluetooth, Reminder, Notification }

/// <summary>Um aviso rápido na Ilha/no Dock: ícone, texto e (opcional) nível 0..1.</summary>
public readonly record struct OsdEvent(OsdKind Kind, string Text, double? Level, DateTime At);

public static class OsdRules
{
    /// <summary>Quanto tempo o aviso fica na tela (níveis somem mais rápido; avisos com texto ficam mais).</summary>
    public static TimeSpan HoldFor(OsdKind k) => k switch
    {
        OsdKind.Volume or OsdKind.Brightness => TimeSpan.FromSeconds(1.6),
        OsdKind.Reminder => TimeSpan.FromSeconds(8),
        OsdKind.Notification => TimeSpan.FromSeconds(5),
        _ => TimeSpan.FromSeconds(2.2),
    };

    /// <summary>Mudança pequena (ruído do driver) não vira aviso; mudar de mudo para som sempre vira.</summary>
    public static bool IsChange(double? before, double now, double threshold = 0.005) =>
        before is null || Math.Abs(before.Value - now) >= threshold;
}

// ------------------------------------------------------------------------------------------------ barra do Windows

/// <summary>Estado salvo ANTES de esconder a barra do Windows, para qualquer caminho de volta (sair, vigia, próxima abertura) restaurar igual.</summary>
public sealed class TaskbarMarker
{
    /// <summary>A barra já estava em "ocultar automaticamente" antes do Dock mexer.</summary>
    public bool WasAutoHide { get; set; }
    public int DockPid { get; set; }
    public DateTime Since { get; set; } = DateTime.Now;
}

// ------------------------------------------------------------------------------------------------ linha fina

public static class ThinLineRules
{
    /// <summary>Espessura da linha que sobra do Dock sobre uma janela maximizada (DIP).</summary>
    public const double Thickness = 4;
    /// <summary>Linha só faz sentido quando o motivo de esconder é janela maximizada/encostada — em tela cheia (jogo, vídeo) o Dock some de vez.</summary>
    public static bool ShowLine(bool enabled, bool hidden, bool fullscreen) => enabled && hidden && !fullscreen;
}

// ------------------------------------------------------------------------------------------------ PDF de imagens

/// <summary>
/// Monta um PDF simples com uma imagem JPEG por página (do tamanho da imagem, a 96 dpi). O Windows não tem gravador de
/// PDF; JPEG entra no PDF como está (filtro DCTDecode), então basta escrever a estrutura.
/// </summary>
public static class PdfWriter
{
    public readonly record struct Page(byte[] Jpeg, int Width, int Height);

    public static byte[] FromJpegs(IReadOnlyList<Page> pages)
    {
        if (pages.Count == 0) throw new ArgumentException("Sem páginas.", nameof(pages));
        using var ms = new MemoryStream();
        var offsets = new List<long>();
        void W(string s) { var b = System.Text.Encoding.ASCII.GetBytes(s); ms.Write(b, 0, b.Length); }
        void Obj(int id) { while (offsets.Count < id) offsets.Add(0); offsets[id - 1] = ms.Position; W($"{id} 0 obj\n"); }

        W("%PDF-1.4\n%âãÏÓ\n".Normalize());
        int n = pages.Count;
        // 1 = catálogo, 2 = árvore de páginas; por página: página, imagem, conteúdo.
        Obj(1); W("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        Obj(2);
        W("<< /Type /Pages /Count " + n + " /Kids [");
        for (int i = 0; i < n; i++) W($"{3 + i * 3} 0 R ");
        W("] >>\nendobj\n");
        for (int i = 0; i < n; i++)
        {
            var p = pages[i];
            double w = p.Width * 0.75, h = p.Height * 0.75; // px a 96 dpi → pontos
            int page = 3 + i * 3, img = page + 1, content = page + 2;
            string ws = w.ToString("0.##", CultureInfo.InvariantCulture), hs = h.ToString("0.##", CultureInfo.InvariantCulture);
            Obj(page);
            W($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {ws} {hs}] /Resources << /XObject << /Im0 {img} 0 R >> >> /Contents {content} 0 R >>\nendobj\n");
            Obj(img);
            W($"<< /Type /XObject /Subtype /Image /Width {p.Width} /Height {p.Height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {p.Jpeg.Length} >>\nstream\n");
            ms.Write(p.Jpeg, 0, p.Jpeg.Length);
            W("\nendstream\nendobj\n");
            string draw = $"q {ws} 0 0 {hs} 0 0 cm /Im0 Do Q";
            Obj(content);
            W($"<< /Length {draw.Length} >>\nstream\n{draw}\nendstream\nendobj\n");
        }
        long xref = ms.Position;
        W($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) W($"{o:0000000000} 00000 n \n");
        W($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }
}

// ------------------------------------------------------------------------------------------------ Quick Controls: Wi-Fi

/// <summary>Rede Wi-Fi vista pelo "netsh wlan show networks mode=bssid" (sinal 0..100; -1 = desconhecido).</summary>
public readonly record struct WifiNetwork(string Ssid, int Signal, bool Secured);

public static class WifiParse
{
    private static readonly System.Text.RegularExpressions.Regex SsidLine = new(@"^\s*SSID\s+\d+\s*:\s?(.*)$");
    private static readonly System.Text.RegularExpressions.Regex Percent = new(@":\s*(\d{1,3})\s*%");
    private static readonly System.Text.RegularExpressions.Regex OpenAuth = new(@":\s*(Open|Aberta|Abierta|Ouvert|Offen)\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// Lê a saída do netsh (em qualquer idioma: só "SSID n :" e o "%" do sinal são fixos). Redes ocultas (nome vazio) saem;
    /// repetidas ficam com o maior sinal; ordem: sinal decrescente.
    /// </summary>
    public static List<WifiNetwork> Networks(string output)
    {
        var list = new List<WifiNetwork>();
        string? ssid = null;
        int signal = -1;
        bool secured = true;
        void Flush()
        {
            if (!string.IsNullOrWhiteSpace(ssid)) list.Add(new WifiNetwork(ssid.Trim(), signal, secured));
            ssid = null; signal = -1; secured = true;
        }
        foreach (var raw in output.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            var m = SsidLine.Match(line);
            if (m.Success) { Flush(); ssid = m.Groups[1].Value; continue; }
            if (ssid is null) continue;
            var p = Percent.Match(line);
            if (p.Success && int.TryParse(p.Groups[1].Value, out int v)) signal = Math.Max(signal, Math.Min(v, 100));
            else if (OpenAuth.IsMatch(line)) secured = false;
        }
        Flush();
        return list.GroupBy(n => n.Ssid).Select(g => g.OrderByDescending(n => n.Signal).First()).OrderByDescending(n => n.Signal).ToList();
    }

    /// <summary>Nome da rede conectada no "netsh wlan show interfaces" (a linha "SSID :", não a "BSSID :").</summary>
    public static string? Connected(string output)
    {
        foreach (var raw in output.Split('\n'))
        {
            var m = System.Text.RegularExpressions.Regex.Match(raw.TrimEnd('\r'), @"^\s*SSID\s*:\s?(.+)$");
            if (m.Success) return m.Groups[1].Value.Trim();
        }
        return null;
    }
}

// ------------------------------------------------------------------------------------------------ selos de notificação

/// <summary>Um registro da central de notificações do Windows: app (AUMID do remetente), tipo e conteúdo XML.</summary>
public readonly record struct NotificationRow(string Handler, string Type, string Payload);

public static class NotificationBadgeRules
{
    private static readonly System.Text.RegularExpressions.Regex BadgeValue = new(@"<badge[^>]*\svalue\s*=\s*""(\d{1,4})""", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// Contagem por app: o número do selo que o próprio app publicou (tipo "badge") vale mais; sem ele, conta os avisos
    /// (tipo "toast") ainda na central. Zero não entra.
    /// </summary>
    public static Dictionary<string, int> Counts(IEnumerable<NotificationRow> rows)
    {
        var toasts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var badges = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
        {
            if (string.IsNullOrWhiteSpace(r.Handler)) continue;
            if (r.Type.Equals("toast", StringComparison.OrdinalIgnoreCase)) toasts[r.Handler] = toasts.GetValueOrDefault(r.Handler) + 1;
            else if (r.Type.Equals("badge", StringComparison.OrdinalIgnoreCase) && BadgeValue.Match(r.Payload) is { Success: true } m)
                badges[r.Handler] = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        }
        foreach (var (k, v) in badges) toasts[k] = v;
        return toasts.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// O remetente é este app? Igual a um AUMID das janelas/do atalho; ou o AUMID termina no executável ("{pasta}\app.exe");
    /// ou o nome do executável aparece como pedaço do AUMID ("Microsoft.Office.OUTLOOK.EXE.15" ↔ outlook.exe).
    /// </summary>
    public static bool Matches(string handler, IEnumerable<string?> aumids, string? exePath)
    {
        if (aumids.Any(a => !string.IsNullOrEmpty(a) && a.Equals(handler, StringComparison.OrdinalIgnoreCase))) return true;
        if (string.IsNullOrEmpty(exePath)) return false;
        // Caminhos do Windows (barra invertida) tratados à mão: a regra roda igual em qualquer sistema.
        string file = exePath[(exePath.LastIndexOfAny(['\\', '/']) + 1)..];
        if (handler.EndsWith("\\" + file, StringComparison.OrdinalIgnoreCase)) return true;
        string stem = file.LastIndexOf('.') is int dot and > 0 ? file[..dot] : file;
        if (stem.Length < 3) return false;
        return handler.Split('.', '!', '_', '\\', ' ', '-').Any(t => t.Equals(stem, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Texto do selo: até 99, depois "99+".</summary>
    public static string Label(int n) => n > 99 ? "99+" : n.ToString(CultureInfo.InvariantCulture);
}
