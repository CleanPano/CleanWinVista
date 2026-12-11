using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using NovaTaskbar.Core.Tools;
using NovaTaskbar.Windows.SystemInfo;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace NovaTaskbar.App.Services.PixelPerch;

/// <summary>
/// Histórico da área de transferência: texto, imagens e arquivos, com fixar, busca e arrastar para fora. Ideia do PixelPerch
/// (MIT); código próprio. Guardado em %LOCALAPPDATA%\NovaTaskbar\clipboard, tudo criptografado com a DPAPI do Windows
/// (só esta conta lê). Cópias marcadas por gerenciadores de senha nunca entram.
/// </summary>
internal sealed class ClipboardHistory
{
    public static ClipboardHistory? Instance { get; private set; }

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly SettingsService _settings;
    private readonly ILogger _log;
    private readonly string _dir, _index;
    private readonly DispatcherQueue _ui;
    private List<ClipItem> _items = new();
    private bool _started, _ignoreNext, _saving;

    public ClipboardHistory(AppPaths paths, SettingsService settings, ILogger log)
    {
        _settings = settings;
        _log = log;
        _dir = Path.Combine(paths.Root, "clipboard");
        _index = Path.Combine(_dir, "history.bin");
        _ui = DispatcherQueue.GetForCurrentThread();
        Instance = this;
    }

    public IReadOnlyList<ClipItem> Items => _items;
    public event EventHandler? Changed;

    public void Start()
    {
        if (_started) return;
        _started = true;
        if (_settings.Current.Widgets.ClipboardKeep) Load();
        Clipboard.ContentChanged += (_, _) => _ui.TryEnqueue(() => _ = CaptureAsync());
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_index)) return;
            var bytes = SecretStore.Unprotect(File.ReadAllBytes(_index));
            _items = JsonSerializer.Deserialize<List<ClipItem>>(bytes, Json) ?? new();
            _items.RemoveAll(i => i.Kind == ClipKind.Image && (i.ImageFile is null || !File.Exists(Path.Combine(_dir, i.ImageFile))));
        }
        catch (Exception ex) when (ex is IOException or JsonException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Histórico da área de transferência ilegível; começando do zero");
            _items = new();
        }
    }

    private void Save()
    {
        if (!_settings.Current.Widgets.ClipboardKeep || _saving) return;
        _saving = true;
        var snapshot = JsonSerializer.SerializeToUtf8Bytes(_items, Json);
        _ = Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(_dir);
                string tmp = _index + ".tmp";
                File.WriteAllBytes(tmp, SecretStore.Protect(snapshot));
                File.Move(tmp, _index, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                _log.LogWarning(ex, "Falha ao salvar o histórico da área de transferência");
            }
            finally { _saving = false; }
        });
    }

    private async Task CaptureAsync()
    {
        if (_ignoreNext) { _ignoreNext = false; return; } // a cópia veio do próprio histórico
        try
        {
            if (ClipboardFormats.IsSensitive()) return;
            var view = Clipboard.GetContent();
            ClipItem? item = null;
            if (view.Contains(StandardDataFormats.StorageItems))
            {
                var files = (await view.GetStorageItemsAsync()).Select(f => f.Path).Where(p => !string.IsNullOrEmpty(p)).Take(50).ToList();
                if (files.Count > 0) item = new ClipItem { Kind = ClipKind.Files, Files = files, Text = string.Join("\n", files.Select(Path.GetFileName)) };
            }
            else if (view.Contains(StandardDataFormats.Bitmap) && _settings.Current.Widgets.ClipboardImages)
            {
                var png = await ReadPngAsync(await view.GetBitmapAsync());
                if (png is { Length: > 0 and < 60 * 1024 * 1024 })
                {
                    string hash = Convert.ToHexString(SHA256.HashData(png))[..32];
                    string file = Guid.NewGuid().ToString("N")[..16] + ".bin";
                    if (_items.FirstOrDefault(i => i.Hash == hash) is { ImageFile: { } existing }) file = existing;
                    else
                    {
                        Directory.CreateDirectory(_dir);
                        byte[] sealedPng = SecretStore.Protect(png);
                        await File.WriteAllBytesAsync(Path.Combine(_dir, file), sealedPng);
                    }
                    item = new ClipItem { Kind = ClipKind.Image, ImageFile = file, Hash = hash, Text = "" };
                }
            }
            else if (view.Contains(StandardDataFormats.Text))
            {
                string text = await view.GetTextAsync();
                if (!string.IsNullOrWhiteSpace(text) && text.Length <= ClipboardRules.MaxTextLength) item = new ClipItem { Kind = ClipKind.Text, Text = text };
            }
            if (item is null) return;
            var removed = ClipboardRules.Add(_items, item, i => SizeOf(i));
            foreach (var r in removed) DeleteImage(r);
            Save();
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or IOException)
        {
            // Outro app segurando a área de transferência: ignora esta cópia.
        }
    }

    private long SizeOf(ClipItem i)
    {
        if (i.ImageFile is null) return 0;
        try { return new FileInfo(Path.Combine(_dir, i.ImageFile)).Length; } catch (IOException) { return 0; }
    }

    private void DeleteImage(ClipItem i)
    {
        if (i.ImageFile is null || _items.Any(x => x.ImageFile == i.ImageFile)) return;
        try { File.Delete(Path.Combine(_dir, i.ImageFile)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static async Task<byte[]?> ReadPngAsync(RandomAccessStreamReference reference)
    {
        using var stream = await reference.OpenReadAsync();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        using var output = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();
        var bytes = new byte[output.Size];
        output.Seek(0);
        await output.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return bytes;
    }

    /// <summary>PNG da imagem guardada (decifrado na memória).</summary>
    public byte[]? ImageBytes(ClipItem i)
    {
        if (i.ImageFile is null) return null;
        try { return SecretStore.Unprotect(File.ReadAllBytes(Path.Combine(_dir, i.ImageFile))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return null; }
    }

    /// <summary>Monta o pacote de dados do item (para copiar de novo ou arrastar para fora).</summary>
    public async Task<DataPackage?> PackageAsync(ClipItem i)
    {
        var pkg = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        switch (i.Kind)
        {
            case ClipKind.Text:
                pkg.SetText(i.Text);
                break;
            case ClipKind.Image:
                var png = ImageBytes(i);
                if (png is null) return null;
                var ms = new InMemoryRandomAccessStream();
                await ms.WriteAsync(png.AsBuffer());
                ms.Seek(0);
                pkg.SetBitmap(RandomAccessStreamReference.CreateFromStream(ms));
                break;
            case ClipKind.Files:
                var items = new List<IStorageItem>();
                foreach (var p in i.Files)
                {
                    try
                    {
                        if (File.Exists(p)) items.Add(await StorageFile.GetFileFromPathAsync(p));
                        else if (Directory.Exists(p)) items.Add(await StorageFolder.GetFolderFromPathAsync(p));
                    }
                    catch (Exception) { }
                }
                if (items.Count == 0) return null;
                pkg.SetStorageItems(items);
                break;
        }
        return pkg;
    }

    public async Task CopyAsync(ClipItem i)
    {
        var pkg = await PackageAsync(i);
        if (pkg is null) return;
        _ignoreNext = true;
        try { Clipboard.SetContent(pkg); Clipboard.Flush(); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { _ignoreNext = false; }
        // Sobe para o topo (como uma cópia nova), sem duplicar.
        _items.Remove(i);
        i.Copied = DateTime.Now;
        _items.Insert(0, i);
        Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void TogglePin(ClipItem i)
    {
        i.Pinned = !i.Pinned;
        Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Remove(ClipItem i)
    {
        _items.Remove(i);
        DeleteImage(i);
        Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Limpa tudo, menos os fixados.</summary>
    public void Clear()
    {
        var gone = _items.Where(i => !i.Pinned).ToList();
        _items.RemoveAll(i => !i.Pinned);
        foreach (var g in gone) DeleteImage(g);
        Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
