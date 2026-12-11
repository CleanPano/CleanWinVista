using NovaTaskbar.Core.Tools;

namespace NovaTaskbar.UnitTests;

/// <summary>Ideias do PixelPerch (implementação própria): lembretes escritos como se fala.</summary>
public class ReminderParserTests
{
    // Quinta-feira, 10/12/2026, 14:00
    private static readonly DateTime Now = new(2026, 12, 10, 14, 0, 0);

    [Theory]
    [InlineData("ligar mãe 18h", "ligar mãe", 2026, 12, 10, 18, 0)]
    [InlineData("call mum 6pm", "call mum", 2026, 12, 10, 18, 0)]
    [InlineData("dentista amanhã 9:30", "dentista", 2026, 12, 11, 9, 30)]
    [InlineData("dentist tomorrow 9:30", "dentist", 2026, 12, 11, 9, 30)]
    [InlineData("relatório sexta 10h", "relatório", 2026, 12, 11, 10, 0)]
    [InlineData("report friday 10am", "report", 2026, 12, 11, 10, 0)]
    [InlineData("reunión el lunes a las 15", "reunión", 2026, 12, 14, 15, 0)]
    [InlineData("pagar conta às 18h30", "pagar conta", 2026, 12, 10, 18, 30)]
    [InlineData("almoço meio-dia amanhã", "almoço", 2026, 12, 11, 12, 0)]
    [InlineData("médico 25/12 8h", "médico", 2026, 12, 25, 8, 0)]
    [InlineData("comprar pão amanhã", "comprar pão", 2026, 12, 11, 9, 0)]
    public void Parses_day_and_time(string text, string title, int y, int mo, int d, int h, int mi)
    {
        var r = ReminderParser.Parse(text, Now);
        Assert.NotNull(r);
        Assert.Equal(title, r!.Value.Title);
        Assert.Equal(new DateTime(y, mo, d, h, mi, 0), r.Value.When);
    }

    [Theory]
    [InlineData("chá em 5 min", "chá", 5)]
    [InlineData("tea in 5 min", "tea", 5)]
    [InlineData("té en 10 minutos", "té", 10)]
    [InlineData("forno em 1 h", "forno", 60)]
    public void Parses_relative(string text, string title, int minutes)
    {
        var r = ReminderParser.Parse(text, Now);
        Assert.NotNull(r);
        Assert.Equal(title, r!.Value.Title);
        Assert.Equal(Now.AddMinutes(minutes), r.Value.When);
        Assert.True(r.Value.Relative);
    }

    [Fact]
    public void Past_time_today_moves_to_tomorrow() =>
        Assert.Equal(new DateTime(2026, 12, 11, 9, 0, 0), ReminderParser.Parse("academia 9h", Now)!.Value.When);

    [Fact]
    public void Picked_day_is_used_when_text_has_no_day() =>
        Assert.Equal(new DateTime(2026, 12, 20, 18, 0, 0), ReminderParser.Parse("festa 18h", Now, new DateOnly(2026, 12, 20))!.Value.When);

    [Theory]
    [InlineData("")]
    [InlineData("comprar 3 pães")]   // número solto não é hora
    [InlineData("amanhã")]           // sem título
    [InlineData("hello world")]
    public void Rejects_without_when_or_title(string text) => Assert.Null(ReminderParser.Parse(text, Now));

    [Fact]
    public void Same_weekday_means_next_week() =>
        Assert.Equal(new DateTime(2026, 12, 17, 10, 0, 0), ReminderParser.Parse("aula quinta 10h", Now)!.Value.When);

    [Fact]
    public void Normalize_keeps_length() =>
        Assert.Equal("amanha às".Length, ReminderParser.Normalize("Amanhã Às").Length);
}

public class ClipboardRulesTests
{
    [Fact]
    public void Repeated_copy_moves_to_top_and_keeps_pin()
    {
        var list = new List<ClipItem>();
        ClipboardRules.Add(list, new ClipItem { Text = "a" });
        list[0].Pinned = true;
        ClipboardRules.Add(list, new ClipItem { Text = "b" });
        ClipboardRules.Add(list, new ClipItem { Text = "a" });
        Assert.Equal(2, list.Count);
        Assert.Equal("a", list[0].Text);
        Assert.True(list[0].Pinned);
    }

    [Fact]
    public void Trims_oldest_unpinned_beyond_max()
    {
        var list = new List<ClipItem>();
        ClipboardRules.Add(list, new ClipItem { Text = "keep", Pinned = true });
        for (int i = 0; i < ClipboardRules.MaxItems + 5; i++) ClipboardRules.Add(list, new ClipItem { Text = "t" + i });
        Assert.Equal(ClipboardRules.MaxItems, list.Count);
        Assert.Contains(list, i => i.Text == "keep");
        Assert.DoesNotContain(list, i => i.Text == "t0");
    }

    [Fact]
    public void Image_budget_drops_oldest_images()
    {
        var list = new List<ClipItem>();
        long size = ClipboardRules.MaxImageBytes / 2 + 1;
        var removed = new List<ClipItem>();
        for (int i = 0; i < 3; i++) removed.AddRange(ClipboardRules.Add(list, new ClipItem { Kind = ClipKind.Image, Hash = "h" + i, ImageFile = $"{i}.bin" }, _ => size));
        Assert.Single(list);
        Assert.Equal(2, removed.Count);
    }

    [Fact]
    public void Sensitive_formats_are_detected()
    {
        Assert.True(ClipboardRules.IsSensitive(["Text", "ExcludeClipboardContentFromMonitorProcessing"]));
        Assert.True(ClipboardRules.IsSensitive(["Text"], canIncludeInHistory: 0));
        Assert.False(ClipboardRules.IsSensitive(["Text"], canIncludeInHistory: 1));
    }

    [Fact]
    public void View_puts_pinned_first_and_filters()
    {
        var list = new List<ClipItem>
        {
            new() { Text = "new", Copied = new DateTime(2026, 1, 2) },
            new() { Text = "old pinned", Pinned = true, Copied = new DateTime(2026, 1, 1) },
        };
        Assert.Equal("old pinned", ClipboardRules.View(list, null).First().Text);
        Assert.Single(ClipboardRules.View(list, "NEW"));
    }
}

public class ScreenTimeRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    [Fact]
    public void Adds_and_ranks()
    {
        var d = new ScreenTimeData();
        ScreenTimeRules.Add(d, Today, "Chrome", 600, front: true);
        ScreenTimeRules.Add(d, Today, "Word", 1200, front: true);
        ScreenTimeRules.Add(d, Today, "chrome", 300, front: false);
        var top = ScreenTimeRules.Top(d, Today);
        Assert.Equal("Word", top[0].App);
        Assert.Equal(300, top[1].Back);
    }

    [Fact]
    public void Week_sums_days_and_prune_drops_old()
    {
        var d = new ScreenTimeData();
        ScreenTimeRules.Add(d, Today, "A", 60, true);
        ScreenTimeRules.Add(d, Today.AddDays(-3), "A", 60, true);
        ScreenTimeRules.Add(d, Today.AddDays(-20), "A", 60, true);
        Assert.Equal(120, ScreenTimeRules.Top(d, Today, 7)[0].Front);
        Assert.Equal(1, ScreenTimeRules.Prune(d, Today));
        Assert.Equal(7, ScreenTimeRules.Daily(d, Today).Count);
        Assert.Equal(60, ScreenTimeRules.Daily(d, Today)[^1].Front);
    }

    [Theory]
    [InlineData(20, "< 1 min")]
    [InlineData(720, "12 min")]
    [InlineData(7500, "2 h 05 min")]
    public void Formats(double s, string text) => Assert.Equal(text, ScreenTimeRules.Format(s));
}

public class UpdateRulesTests
{
    [Theory]
    [InlineData("1.0.12", "v1.0.13", -1)]
    [InlineData("1.0.12", "1.0.12", 0)]
    [InlineData("1.1.0", "1.0.99", 1)]
    [InlineData("1.0.13-beta", "1.0.13", -1)]
    public void Compares_versions(string a, string b, int sign) => Assert.Equal(sign, Math.Sign(UpdateRules.Compare(a, b)));

    [Fact]
    public void Picks_installer() =>
        Assert.Equal("CleanWinVista-Setup-1.0.13.exe", UpdateRules.PickInstaller(["notes.txt", "CleanWinVista-Setup-1.0.13.exe", "CleanWinVista-Setup-1.0.13.exe.sig"]));

    [Fact]
    public void Verifies_only_with_the_right_key()
    {
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        using var other = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        byte[] data = System.Text.Encoding.UTF8.GetBytes("installer bytes");
        string sig = Convert.ToBase64String(key.SignData(data, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        string pub = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        Assert.True(UpdateRules.Verify(new MemoryStream(data), sig, pub));
        Assert.False(UpdateRules.Verify(new MemoryStream(data), sig, Convert.ToBase64String(other.ExportSubjectPublicKeyInfo())));
        Assert.False(UpdateRules.Verify(new MemoryStream([.. data, 1]), sig, pub));
        Assert.False(UpdateRules.Verify(new MemoryStream(data), sig, null));
    }
}

public class ConvertRulesTests
{
    [Fact]
    public void Families_and_targets()
    {
        Assert.Equal(ConvertFamily.Picture, ConvertRules.FamilyOf(@"C:\a\foto.JPG"));
        Assert.Contains("pdf-all", ConvertRules.CommonTargets([@"C:\a.png", @"C:\b.jpg"]));
        Assert.Empty(ConvertRules.CommonTargets([@"C:\a.png", @"C:\b.mp3"]));
        Assert.True(ConvertRules.NeedsOffice(ConvertFamily.Document, "pdf"));
        Assert.False(ConvertRules.NeedsOffice(ConvertFamily.Picture, "pdf-all"));
    }

    [Fact]
    public void Output_never_overwrites()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine("dir", "foto.jpg"), Path.Combine("dir", "foto (2).jpg") };
        Assert.Equal(Path.Combine("dir", "foto (3).jpg"), ConvertRules.OutputPath(Path.Combine("dir", "foto.png"), "jpg", taken.Contains));
        Assert.Equal(Path.Combine("dir", "foto (2).png"), ConvertRules.OutputPath(Path.Combine("dir", "foto.png"), ".png", _ => false));
    }
}

public class SmallRulesTests
{
    [Fact]
    public void Recent_keeps_ten_unique()
    {
        var list = new List<RecentItem>();
        for (int i = 0; i < 12; i++) RecentRules.Touch(list, "n" + i, "p" + i, DateTime.Now);
        RecentRules.Touch(list, "n5", "P5", DateTime.Now);
        Assert.Equal(10, list.Count);
        Assert.Equal("P5", list[0].Path);
        Assert.Single(list, r => r.Path.Equals("p5", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Osd_and_thin_line()
    {
        Assert.True(OsdRules.IsChange(null, 0.5));
        Assert.False(OsdRules.IsChange(0.5, 0.501));
        Assert.True(ThinLineRules.ShowLine(true, hidden: true, fullscreen: false));
        Assert.False(ThinLineRules.ShowLine(true, hidden: true, fullscreen: true));
    }
}

public class PdfWriterTests
{
    [Fact]
    public void Writes_a_valid_looking_pdf()
    {
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
        var pdf = PdfWriter.FromJpegs([new(jpeg, 100, 50), new(jpeg, 40, 40)]);
        string text = System.Text.Encoding.ASCII.GetString(pdf);
        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("/Count 2", text);
        Assert.Contains("/MediaBox [0 0 75 37.5]", text);
        Assert.EndsWith("%%EOF\n", text);
        // a tabela xref aponta para "1 0 obj"
        int xref = int.Parse(text[(text.LastIndexOf("startxref\n", StringComparison.Ordinal) + 10)..].Split('\n')[0]);
        string firstEntry = text[xref..].Split('\n')[3];
        Assert.StartsWith("1 0 obj", text[int.Parse(firstEntry[..10])..]);
    }
}

public class WifiParseTests
{
    private const string Pt = """
        Nome da interface : Wi-Fi
        Há 3 redes visíveis no momento.

        SSID 1 : Casa
            Tipo de rede            : Infraestrutura
            Autenticação            : WPA2-Personal
            Criptografia            : CCMP
            BSSID 1                 : aa:bb:cc:dd:ee:ff
                 Sinal              : 62%
            BSSID 2                 : aa:bb:cc:dd:ee:00
                 Sinal              : 88%

        SSID 2 : Cafe Livre
            Autenticação            : Aberta
            Criptografia            : Nenhuma
            BSSID 1                 : 11:22:33:44:55:66
                 Sinal              : 40%

        SSID 3 :
            Autenticação            : WPA2-Personal
            BSSID 1                 : 11:22:33:44:55:77
                 Sinal              : 99%
        """;

    [Fact]
    public void Networks_ParsesPortuguese_SortsBySignal_SkipsHidden()
    {
        var n = WifiParse.Networks(Pt);
        Assert.Equal(2, n.Count);
        Assert.Equal(new WifiNetwork("Casa", 88, true), n[0]);
        Assert.Equal(new WifiNetwork("Cafe Livre", 40, false), n[1]);
    }

    [Fact]
    public void Connected_ReadsSsidNotBssid()
    {
        const string s = "    Name : Wi-Fi\n    State : connected\n    SSID : Casa\n    BSSID : aa:bb\n";
        Assert.Equal("Casa", WifiParse.Connected(s));
        Assert.Null(WifiParse.Connected("    State : disconnected\n"));
    }
}

public class NotificationBadgeRulesTests
{
    [Fact]
    public void Counts_BadgeValueWins_ToastsCounted_ZeroDropped()
    {
        var rows = new[]
        {
            new NotificationRow("Chrome", "toast", "<toast/>"),
            new NotificationRow("Chrome", "toast", "<toast/>"),
            new NotificationRow("Mail_8wekyb3d8bbwe!App", "toast", "<toast/>"),
            new NotificationRow("Mail_8wekyb3d8bbwe!App", "badge", "<badge value=\"7\"/>"),
            new NotificationRow("Slack", "badge", "<badge value=\"0\"/>"),
            new NotificationRow("Teams", "badge", "<badge value=\"alert\"/>"),
        };
        var c = NotificationBadgeRules.Counts(rows);
        Assert.Equal(2, c["chrome"]);
        Assert.Equal(7, c["Mail_8wekyb3d8bbwe!App"]);
        Assert.False(c.ContainsKey("Slack"));
        Assert.False(c.ContainsKey("Teams"));
    }

    [Theory]
    [InlineData("Chrome", "Chrome", @"C:\x\chrome.exe", true)]
    [InlineData("Microsoft.Office.OUTLOOK.EXE.15", null, @"C:\Office\OUTLOOK.EXE", true)]
    [InlineData(@"{6D809377-6AF0-444B-8957-A3773F02200E}\Vendor\app.exe", null, @"C:\Program Files\Vendor\app.exe", true)]
    [InlineData("com.squirrel.slack.slack", null, @"C:\Users\a\AppData\Local\slack\slack.exe", true)]
    [InlineData("Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", null, @"C:\x\code.exe", false)]
    [InlineData("Notepad", null, @"C:\x\pad.exe", false)]
    public void Matches(string handler, string? aumid, string exe, bool expected) =>
        Assert.Equal(expected, NotificationBadgeRules.Matches(handler, [aumid], exe));

    [Fact]
    public void Label_CapsAt99() { Assert.Equal("5", NotificationBadgeRules.Label(5)); Assert.Equal("99+", NotificationBadgeRules.Label(120)); }
}
