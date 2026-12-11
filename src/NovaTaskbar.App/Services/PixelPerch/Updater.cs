using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using NovaTaskbar.App.Widgets;
using NovaTaskbar.Core.Localization;
using NovaTaskbar.Core.Tools;

namespace NovaTaskbar.App.Services.PixelPerch;

/// <summary>
/// Procura versão nova no GitHub (a cada 6 h, se ligado). Achou: aviso discreto no Dock com "Instalar" e "Novidades".
/// Instalar baixa o instalador e a assinatura e só executa se a assinatura bater com a chave pública que vai junto
/// com o app (update-key.pub). Sem chave no app, abre a página da versão para baixar à mão. Ideia do PixelPerch (MIT);
/// código próprio.
/// </summary>
internal sealed class Updater(NetGate net, SettingsService settings, ILogger log)
{
    public readonly record struct Release(string Tag, string Page, string? Installer, string? InstallerUrl, string? SignatureUrl);

    private DateTime _lastCheck = DateTime.MinValue;
    private string? _announced;
    private bool _busy;

    public static string CurrentVersion =>
        typeof(Updater).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

    private static readonly KeyValuePair<string, string>[] GitHubHeaders =
    [
        new("Accept", "application/vnd.github+json"),
        new("X-GitHub-Api-Version", "2022-11-28"),
    ];

    /// <summary>Chamado pelo relógio do Dock; respeita o intervalo e a opção.</summary>
    public async Task TickAsync(FrameworkElement anchor)
    {
        if (_busy || !settings.Current.Widgets.CheckUpdates || DateTime.Now - _lastCheck < UpdateRules.CheckEvery) return;
        _lastCheck = DateTime.Now;
        var r = await LatestAsync();
        if (r is not { } rel || UpdateRules.Compare(rel.Tag, CurrentVersion) <= 0 || rel.Tag == _announced) return;
        _announced = rel.Tag;
        Announce(rel, anchor);
    }

    public async Task<Release?> LatestAsync()
    {
        try
        {
            var json = await net.GetOwnStringAsync($"https://api.github.com/repos/{UpdateRules.Repo}/releases/latest", GitHubHeaders);
            if (json is null) return null;
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("draft", out var d) && d.GetBoolean()) return null;
            if (root.TryGetProperty("prerelease", out var pre) && pre.GetBoolean()) return null;
            string tag = root.GetProperty("tag_name").GetString() ?? "";
            string page = root.GetProperty("html_url").GetString() ?? "";
            var assets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty("assets", out var arr))
                foreach (var a in arr.EnumerateArray())
                    if (a.GetProperty("name").GetString() is { } n && a.GetProperty("browser_download_url").GetString() is { } u) assets[n] = u;
            string? inst = UpdateRules.PickInstaller(assets.Keys);
            return new Release(tag, page, inst, inst is null ? null : assets[inst],
                inst is not null && assets.TryGetValue(UpdateRules.SignatureName(inst), out var sig) ? sig : null);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            log.LogInformation("Atualização: resposta inesperada do GitHub ({Error})", ex.GetType().Name);
            return null;
        }
    }

    private void Announce(Release r, FrameworkElement anchor)
    {
        if (anchor.XamlRoot is null) return;
        var p = new StackPanel { Spacing = 8, Padding = new Thickness(4), MaxWidth = 320 };
        p.Children.Add(new TextBlock { Text = L.F("CleanWinVista {0} is available", r.Tag.TrimStart('v')), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var status = new TextBlock { FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Text = L.F("You have {0}.", CurrentVersion) };
        p.Children.Add(status);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var install = new Button { Content = L.T("Install"), Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var notes = new Button { Content = L.T("What's new") };
        var later = new Button { Content = L.T("Later") };
        row.Children.Add(install);
        row.Children.Add(notes);
        row.Children.Add(later);
        p.Children.Add(row);
        var f = new Flyout { Content = p, ShouldConstrainToRootBounds = false, Placement = FlyoutPlacementMode.Top };
        PanelStyle.Apply(f);
        notes.Click += (_, _) => WidgetActions.Open(r.Page);
        later.Click += (_, _) => f.Hide();
        install.Click += async (_, _) =>
        {
            install.IsEnabled = false;
            status.Text = L.T("Downloading…");
            var (ok, message) = await InstallAsync(r);
            status.Text = message;
            if (!ok) install.IsEnabled = true;
            else f.Hide();
        };
        f.ShowAt(anchor, new FlyoutShowOptions { Placement = FlyoutPlacementMode.Top });
    }

    private static string? PublicKey()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "update-key.pub");
        try { return File.Exists(file) ? File.ReadAllText(file).Trim() : null; }
        catch (IOException) { return null; }
    }

    /// <summary>Baixa, confere a assinatura e abre o instalador. Sem chave ou sem assinatura: abre a página da versão.</summary>
    public async Task<(bool Ok, string Message)> InstallAsync(Release r)
    {
        if (_busy) return (false, L.T("Already downloading…"));
        var key = PublicKey();
        if (key is null || r.InstallerUrl is null || r.SignatureUrl is null || r.Installer is null)
        {
            WidgetActions.Open(r.Page);
            return (true, L.T("Opened the download page."));
        }
        _busy = true;
        try
        {
            var sig = await net.GetBytesAsync(r.SignatureUrl, 4096, widgetNetwork: false);
            var exe = await net.GetBytesAsync(r.InstallerUrl, 400L * 1024 * 1024, widgetNetwork: false);
            if (sig is null || exe is null) return (false, L.T("Download failed. Try again later."));
            using (var ms = new MemoryStream(exe))
            {
                if (!UpdateRules.Verify(ms, System.Text.Encoding.ASCII.GetString(sig), key))
                {
                    log.LogWarning("Atualização {Tag}: assinatura NÃO confere; instalador descartado", r.Tag);
                    return (false, L.T("The download didn't pass the signature check, so it was thrown away."));
                }
            }
            string dir = Path.Combine(Path.GetTempPath(), "CleanWinVista-update");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, Path.GetFileName(r.Installer));
            await File.WriteAllBytesAsync(file, exe);
            log.LogInformation("Atualização {Tag}: assinatura ok, abrindo o instalador", r.Tag);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true });
            return (true, L.T("Installer opened."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            log.LogWarning(ex, "Atualização: falhou");
            return (false, L.T("Couldn't open the installer."));
        }
        finally { _busy = false; }
    }
}
