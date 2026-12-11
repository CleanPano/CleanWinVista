using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using NovaTaskbar.Core.Tools;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.Streams;

namespace NovaTaskbar.App.Services.PixelPerch;

/// <summary>
/// Converte arquivos no próprio PC. Ideia do PixelPerch (MIT); código próprio. Imagens (WIC), som e vídeo
/// (MediaTranscoder do Windows) e páginas de PDF (Windows.Data.Pdf) não precisam de nada instalado. Documentos usam o
/// Microsoft Office (se houver) ou o LibreOffice (grátis). O arquivo novo vai para o lado do original, que nunca é tocado.
/// </summary>
internal static class FileConverter
{
    public readonly record struct Result(List<string> Outputs, List<string> Failed, string? Note);

    public static async Task<Result> ConvertAsync(IReadOnlyList<string> files, string target, IProgress<string>? progress = null)
    {
        var outputs = new List<string>();
        var failed = new List<string>();
        string? note = null;
        var ok = files.Where(f => File.Exists(f) && Path.IsPathFullyQualified(f)).ToList();
        if (ok.Count == 0) return new(outputs, failed, null);

        if (target == "pdf-all")
        {
            progress?.Report(Path.GetFileName(ok[0]));
            try { outputs.Add(await ImagesToPdfAsync(ok)); }
            catch (Exception) { failed.AddRange(ok); }
            return new(outputs, failed, null);
        }

        foreach (var f in ok)
        {
            progress?.Report(Path.GetFileName(f));
            var family = ConvertRules.FamilyOf(f);
            try
            {
                switch (family)
                {
                    case ConvertFamily.Picture:
                        outputs.Add(await ImageAsync(f, target));
                        break;
                    case ConvertFamily.Sound:
                    case ConvertFamily.Video:
                        outputs.Add(await MediaAsync(f, target));
                        break;
                    case ConvertFamily.Pdf when target == "png":
                        outputs.AddRange(await PdfPagesAsync(f));
                        break;
                    default:
                        var r = await OfficeAsync(f, family, target);
                        if (r is null) { failed.Add(f); note = L("Documents need Microsoft Office or LibreOffice (free) on this PC."); }
                        else outputs.AddRange(r);
                        break;
                }
            }
            catch (Exception)
            {
                failed.Add(f); // senha, formato que o Windows não abre, arquivo em uso…
            }
        }
        return new(outputs, failed, note);
    }

    private static string L(string s) => NovaTaskbar.Core.Localization.L.T(s);

    // ------------------------------------------------------------------ imagens

    private static Guid EncoderFor(string target) => target switch
    {
        "jpg" => BitmapEncoder.JpegEncoderId,
        "tiff" => BitmapEncoder.TiffEncoderId,
        "bmp" => BitmapEncoder.BmpEncoderId,
        _ => BitmapEncoder.PngEncoderId,
    };

    private static async Task<SoftwareBitmap> DecodeAsync(string path)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        using var stream = await file.OpenReadAsync();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        return await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
    }

    private static async Task<byte[]> EncodeAsync(SoftwareBitmap bmp, Guid encoderId)
    {
        using var output = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(encoderId, output);
        // JPEG/BMP não têm transparência: achata sobre branco.
        var src = bmp;
        if (encoderId == BitmapEncoder.JpegEncoderId || encoderId == BitmapEncoder.BmpEncoderId) src = Flatten(bmp);
        encoder.SetSoftwareBitmap(src);
        await encoder.FlushAsync();
        if (!ReferenceEquals(src, bmp)) src.Dispose();
        var bytes = new byte[output.Size];
        output.Seek(0);
        await output.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return bytes;
    }

    private static SoftwareBitmap Flatten(SoftwareBitmap bmp)
    {
        var copy = SoftwareBitmap.Convert(bmp, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var buf = new byte[4 * copy.PixelWidth * copy.PixelHeight];
        copy.CopyToBuffer(buf.AsBuffer());
        for (int i = 0; i < buf.Length; i += 4)
        {
            int a = buf[i + 3];
            buf[i] = (byte)(buf[i] + 255 - a);
            buf[i + 1] = (byte)(buf[i + 1] + 255 - a);
            buf[i + 2] = (byte)(buf[i + 2] + 255 - a);
            buf[i + 3] = 255;
        }
        copy.CopyFromBuffer(buf.AsBuffer());
        return SoftwareBitmap.Convert(copy, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
    }

    private static async Task<string> ImageAsync(string path, string target)
    {
        using var bmp = await DecodeAsync(path);
        var bytes = await EncodeAsync(bmp, EncoderFor(target));
        string outPath = ConvertRules.OutputPath(path, target == "tiff" ? "tif" : target, File.Exists);
        await File.WriteAllBytesAsync(outPath, bytes);
        return outPath;
    }

    private static async Task<string> ImagesToPdfAsync(IReadOnlyList<string> images)
    {
        var pages = new List<PdfWriter.Page>();
        foreach (var path in images)
        {
            using var bmp = await DecodeAsync(path);
            pages.Add(new PdfWriter.Page(await EncodeAsync(bmp, BitmapEncoder.JpegEncoderId), bmp.PixelWidth, bmp.PixelHeight));
        }
        string outPath = ConvertRules.OutputPath(images[0], "pdf", File.Exists, images.Count > 1 ? " (" + images.Count + ")" : null);
        await File.WriteAllBytesAsync(outPath, PdfWriter.FromJpegs(pages));
        return outPath;
    }

    // ------------------------------------------------------------------ som e vídeo

    private static MediaEncodingProfile Profile(string target) => target switch
    {
        "mp3" => MediaEncodingProfile.CreateMp3(AudioEncodingQuality.High),
        "m4a" => MediaEncodingProfile.CreateM4a(AudioEncodingQuality.High),
        "wav" => MediaEncodingProfile.CreateWav(AudioEncodingQuality.High),
        "flac" => MediaEncodingProfile.CreateFlac(AudioEncodingQuality.High),
        "mp4-small" => MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p),
        _ => MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p),
    };

    private static async Task<string> MediaAsync(string path, string target)
    {
        string ext = target == "mp4-small" ? "mp4" : target;
        string outPath = ConvertRules.OutputPath(path, ext, File.Exists, target == "mp4-small" ? " (small)" : null);
        var src = await StorageFile.GetFileFromPathAsync(path);
        var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(outPath)!);
        var dst = await folder.CreateFileAsync(Path.GetFileName(outPath), CreationCollisionOption.FailIfExists);
        try
        {
            var profile = Profile(target);
            if (target == "mp4-small" && profile.Video is { } v)
            {
                v.Bitrate = Math.Min(v.Bitrate, 2_500_000u); // "MP4 menor": ~2,5 Mbit/s em 720p
            }
            var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
            var prepared = await transcoder.PrepareFileTranscodeAsync(src, dst, profile);
            if (!prepared.CanTranscode) throw new InvalidOperationException(prepared.FailureReason.ToString());
            await prepared.TranscodeAsync();
            return outPath;
        }
        catch
        {
            try { await dst.DeleteAsync(); } catch (Exception) { }
            throw;
        }
    }

    // ------------------------------------------------------------------ PDF → imagens

    private static async Task<List<string>> PdfPagesAsync(string path)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        var doc = await PdfDocument.LoadFromFileAsync(file); // com senha: lança (não convertemos arquivos protegidos)
        var list = new List<string>();
        uint count = Math.Min(doc.PageCount, 200u);
        for (uint i = 0; i < count; i++)
        {
            using var page = doc.GetPage(i);
            using var stream = new InMemoryRandomAccessStream();
            // 2× o tamanho da página (≈ 150 dpi) para ficar nítido.
            await page.RenderToStreamAsync(stream, new PdfPageRenderOptions { DestinationWidth = (uint)Math.Max(1, page.Size.Width * 2) });
            var bytes = new byte[stream.Size];
            stream.Seek(0);
            await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
            string outPath = ConvertRules.OutputPath(path, "png", File.Exists, $" - {i + 1}");
            await File.WriteAllBytesAsync(outPath, bytes);
            list.Add(outPath);
        }
        return list;
    }

    // ------------------------------------------------------------------ documentos (Office ou LibreOffice)

    private static async Task<List<string>?> OfficeAsync(string path, ConvertFamily family, string target)
    {
        string ext = target;
        string outPath = ConvertRules.OutputPath(path, ext, File.Exists);
        // 1) Microsoft Office instalado (automação COM, sem janela).
        if (family != ConvertFamily.Pdf)
        {
            bool done = await Task.Run(() => TryMsOffice(path, family, target, outPath));
            if (done && File.Exists(outPath)) return [outPath];
        }
        // 2) LibreOffice (soffice --headless --convert-to).
        string? soffice = FindSoffice();
        if (soffice is null) return null;
        string temp = Path.Combine(Path.GetTempPath(), "cwv-convert-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try
        {
            string filter = target switch
            {
                "txt" => "txt:Text",
                "csv" => "csv:Text - txt - csv (StarCalc):44,34,76,1",
                _ => target,
            };
            var psi = new ProcessStartInfo(soffice) { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("--headless");
            psi.ArgumentList.Add("--norestore");
            if (family == ConvertFamily.Pdf) psi.ArgumentList.Add("--infilter=writer_pdf_import");
            psi.ArgumentList.Add("--convert-to");
            psi.ArgumentList.Add(filter);
            psi.ArgumentList.Add("--outdir");
            psi.ArgumentList.Add(temp);
            psi.ArgumentList.Add(path);
            using var p = Process.Start(psi);
            if (p is null) return null;
            if (!await Task.Run(() => p.WaitForExit(180_000))) { try { p.Kill(true); } catch (Exception) { } return null; }
            var produced = Directory.EnumerateFiles(temp).FirstOrDefault();
            if (produced is null) return null;
            File.Move(produced, outPath);
            return [outPath];
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string? FindSoffice()
    {
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
        {
            string p = Path.Combine(root, "LibreOffice", "program", "soffice.exe");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    /// <summary>Word / Excel / PowerPoint por automação (só se instalados). Formatos pelos números documentados do Office.</summary>
    private static bool TryMsOffice(string path, ConvertFamily family, string target, string outPath)
    {
        string progId = family switch { ConvertFamily.Document => "Word.Application", ConvertFamily.Sheet => "Excel.Application", _ => "PowerPoint.Application" };
        var type = Type.GetTypeFromProgID(progId);
        if (type is null) return false;
        dynamic? app = null;
        try
        {
            app = Activator.CreateInstance(type);
            if (app is null) return false;
            switch (family)
            {
                case ConvertFamily.Document:
                {
                    app.Visible = false;
                    app.DisplayAlerts = 0;
                    dynamic doc = app.Documents.Open(path, false, true); // ConfirmConversions=false, ReadOnly=true
                    int fmt = target switch { "pdf" => 17, "docx" => 16, "txt" => 2, "rtf" => 6, _ => -1 };
                    if (fmt < 0) { doc.Close(false); return false; }
                    doc.SaveAs2(outPath, fmt);
                    doc.Close(false);
                    return true;
                }
                case ConvertFamily.Sheet:
                {
                    app.Visible = false;
                    app.DisplayAlerts = false;
                    dynamic wb = app.Workbooks.Open(path, 0, true);
                    if (target == "pdf") wb.ExportAsFixedFormat(0, outPath);
                    else wb.SaveAs(outPath, target == "csv" ? 6 : 51);
                    wb.Close(false);
                    return true;
                }
                default:
                {
                    dynamic pres = app.Presentations.Open(path, -1, 0, 0); // ReadOnly, Untitled=false, WithWindow=false
                    int fmt = target switch { "pdf" => 32, "pptx" => 24, "png" => 18, _ => -1 };
                    if (fmt < 0) { pres.Close(); return false; }
                    pres.SaveAs(outPath, fmt);
                    pres.Close();
                    return true;
                }
            }
        }
        catch (Exception) { return false; }
        finally
        {
            try { app?.Quit(); } catch (Exception) { }
            if (app is not null) try { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(app); } catch (Exception) { }
        }
    }
}
