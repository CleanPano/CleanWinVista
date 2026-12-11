using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace NovaTaskbar.App.Services.PixelPerch;

/// <summary>
/// Papéis de parede por seção e "um novo por dia". Ideia do PixelPerch (MIT); código próprio. Fontes públicas sem conta:
/// Wallhaven (só a categoria Geral e conteúdo seguro), Picsum (aleatório) e a imagem do dia do Bing. Cada imagem é
/// recortada no formato da tela e guardada em %LOCALAPPDATA%\NovaTaskbar\wallpapers. Só com "widgets com internet".
/// </summary>
internal sealed class Wallpapers(NetGate net, AppPaths paths, ILogger log)
{
    public readonly record struct Section(string Id, string Name, string Query);
    public readonly record struct Pick(string Id, string Thumb, string Full);

    public static readonly Section[] Sections =
    [
        new("calm", "Calm", "minimalism"),
        new("nature", "Nature", "nature landscape"),
        new("space", "Space", "space"),
        new("mountains", "Mountains", "mountains"),
        new("ocean", "Ocean", "ocean"),
        new("city", "City", "city night"),
        new("abstract", "Abstract", "abstract"),
        new("random", "Random", ""),
    ];

    private string Folder => Path.Combine(paths.Root, "wallpapers");

    /// <summary>Até 12 sugestões de uma seção.</summary>
    public async Task<List<Pick>> BrowseAsync(Section s, int screenW, int screenH)
    {
        if (s.Id == "random")
            return Enumerable.Range(0, 12).Select(i =>
            {
                string seed = Guid.NewGuid().ToString("N")[..10];
                return new Pick("picsum-" + seed, $"https://picsum.photos/seed/{seed}/400/250", $"https://picsum.photos/seed/{seed}/{screenW}/{screenH}");
            }).ToList();

        string url = "https://wallhaven.cc/api/v1/search?categories=100&purity=100&sorting=random&ratios=landscape"
            + $"&atleast={Math.Max(1280, screenW)}x{Math.Max(720, screenH)}&q=" + Uri.EscapeDataString(s.Query);
        var json = await net.GetStringAsync(url);
        var list = new List<Pick>();
        if (json is null) return list;
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var item in doc.RootElement.GetProperty("data").EnumerateArray().Take(12))
            {
                string? id = item.GetProperty("id").GetString();
                string? full = item.GetProperty("path").GetString();
                string? thumb = item.GetProperty("thumbs").GetProperty("small").GetString();
                if (id is null || full is null || thumb is null) continue;
                list.Add(new Pick("wh-" + id, thumb, full));
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { log.LogInformation("Papéis de parede: resposta inesperada"); }
        return list;
    }

    /// <summary>Imagem do dia do Bing (em alta resolução).</summary>
    public async Task<Pick?> BingTodayAsync()
    {
        var json = await net.GetStringAsync("https://www.bing.com/HPImageArchive.aspx?format=js&idx=0&n=1");
        if (json is null) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var img = doc.RootElement.GetProperty("images")[0];
            string? baseUrl = img.GetProperty("urlbase").GetString();
            string? date = img.GetProperty("startdate").GetString();
            if (baseUrl is null || !baseUrl.StartsWith('/')) return null;
            return new Pick("bing-" + date, "https://www.bing.com" + baseUrl + "_400x240.jpg", "https://www.bing.com" + baseUrl + "_UHD.jpg");
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException) { return null; }
    }

    public async Task<byte[]?> ThumbAsync(Pick p) => await net.GetBytesAsync(p.Thumb, 2 * 1024 * 1024);

    /// <summary>Baixa, recorta no formato da tela, grava e aplica. true se aplicou.</summary>
    public async Task<bool> ApplyAsync(Pick p, int screenW, int screenH)
    {
        var bytes = await net.GetBytesAsync(p.Full, 40 * 1024 * 1024);
        if (bytes is null) return false;
        try
        {
            Directory.CreateDirectory(Folder);
            string file = Path.Combine(Folder, string.Concat(p.Id.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_')) + ".jpg");
            await File.WriteAllBytesAsync(file, await CropAsync(bytes, screenW, screenH));
            if (!SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, file, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE)) return false;
            Prune(keep: 30);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException)
        {
            log.LogWarning(ex, "Papel de parede não aplicado");
            return false;
        }
    }

    /// <summary>Corta para a proporção da tela (preenchendo, centrado) e reduz para o tamanho da tela.</summary>
    private static async Task<byte[]> CropAsync(byte[] image, int w, int h)
    {
        using var input = new InMemoryRandomAccessStream();
        await input.WriteAsync(image.AsBuffer());
        input.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(input);
        double scale = Math.Max((double)w / decoder.PixelWidth, (double)h / decoder.PixelHeight);
        uint sw = (uint)Math.Max(w, Math.Round(decoder.PixelWidth * scale)), sh = (uint)Math.Max(h, Math.Round(decoder.PixelHeight * scale));
        var transform = new BitmapTransform
        {
            ScaledWidth = sw, ScaledHeight = sh, InterpolationMode = BitmapInterpolationMode.Fant,
            Bounds = new BitmapBounds { X = (sw - (uint)w) / 2, Y = (sh - (uint)h) / 2, Width = (uint)w, Height = (uint)h },
        };
        using var bmp = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
        using var output = new InMemoryRandomAccessStream();
        var props = new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue(0.92, global::Windows.Foundation.PropertyType.Single) };
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, props);
        encoder.SetSoftwareBitmap(bmp);
        await encoder.FlushAsync();
        var bytes = new byte[output.Size];
        output.Seek(0);
        await output.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return bytes;
    }

    private void Prune(int keep)
    {
        try
        {
            foreach (var f in new DirectoryInfo(Folder).GetFiles("*.jpg").OrderByDescending(f => f.LastWriteTimeUtc).Skip(keep)) f.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>"Diário": troca uma vez por dia (chamado na abertura e a cada hora).</summary>
    public async Task DailyAsync(WidgetStore store, int screenW, int screenH)
    {
        string today = DateTime.Now.ToString("yyyy-MM-dd");
        if (store.Data.DailyWallpaperDay == today) return;
        if (await BingTodayAsync() is { } pick && await ApplyAsync(pick, screenW, screenH))
            store.Update(d => d.DailyWallpaperDay = today);
    }

    private const int SPI_SETDESKWALLPAPER = 0x0014, SPIF_UPDATEINIFILE = 0x01, SPIF_SENDCHANGE = 0x02;
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfo(int action, int param, string value, int winIni);
}
