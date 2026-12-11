using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using NovaTaskbar.Core.Apps;
using NovaTaskbar.Core.Tools;
using NovaTaskbar.Windows.Apps;
using NovaTaskbar.Windows.SystemInfo;

namespace NovaTaskbar.App.Services.PixelPerch;

/// <summary>
/// Tempo de tela por app: quanto tempo cada app ficou na frente e quanto rodou atrás de outro, só enquanto a pessoa está
/// no PC (mouse/teclado nos últimos 3 min). Ideia do PixelPerch (MIT); código próprio. Guarda só nomes de app e segundos,
/// por 14 dias, criptografado em %LOCALAPPDATA%\NovaTaskbar\screentime.bin. Nunca sai do PC.
/// </summary>
internal sealed class ScreenTimeTracker : IDisposable
{
    public static ScreenTimeTracker? Instance { get; private set; }

    private static readonly TimeSpan Every = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(2);
    private readonly SettingsService _settings;
    private readonly WindowTracker _tracker;
    private readonly ILogger _log;
    private readonly string _file;
    private DispatcherQueueTimer? _timer;
    private DateTime _last = DateTime.UtcNow, _lastSave = DateTime.UtcNow;
    private bool _dirty;

    public ScreenTimeTracker(AppPaths paths, SettingsService settings, WindowTracker tracker, ILogger log)
    {
        _settings = settings;
        _tracker = tracker;
        _log = log;
        _file = Path.Combine(paths.Root, "screentime.bin");
        Data = Load();
        Instance = this;
    }

    public ScreenTimeData Data { get; private set; }

    public void Start()
    {
        _timer ??= DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = Every;
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        ScreenTimeRules.Prune(Data, DateOnly.FromDateTime(DateTime.Now));
    }

    private void Tick()
    {
        var now = DateTime.UtcNow;
        double seconds = (now - _last).TotalSeconds;
        _last = now;
        if (!_settings.Current.Widgets.ScreenTimeOn || seconds <= 0 || seconds > 120) return; // suspensão/hibernação: não conta
        if (UserIdle.Elapsed() > ScreenTimeRules.IdleAfter) return;
        var today = DateOnly.FromDateTime(DateTime.Now);
        int me = Environment.ProcessId;
        var windows = _tracker.Windows.Where(w => w.IsVisible && !w.IsCloaked && w.Owner == 0 && w.ProcessId != me && w.Title.Length > 0).ToList();
        var front = windows.FirstOrDefault(w => w.Handle == _tracker.Foreground);
        string frontName = front is null ? "" : NameOf(front);
        if (frontName.Length > 0) ScreenTimeRules.Add(Data, today, frontName, seconds, front: true);
        foreach (var name in windows.Select(NameOf).Where(n => n.Length > 0 && !n.Equals(frontName, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase))
            ScreenTimeRules.Add(Data, today, name, seconds, front: false);
        _dirty = true;
        if (now - _lastSave > SaveEvery) Save();
    }

    private static string NameOf(WindowInfo w)
    {
        string exe = Path.GetFileName(w.ExePath ?? "");
        // Apps da loja rodam dentro do ApplicationFrameHost: o título da janela é o nome do app.
        if (exe.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) return w.Title.Length > 40 ? w.Title[..40] : w.Title;
        return AppNames.Of(w.ExePath);
    }

    private ScreenTimeData Load()
    {
        try
        {
            if (File.Exists(_file))
                return JsonSerializer.Deserialize<ScreenTimeData>(SecretStore.Unprotect(File.ReadAllBytes(_file))) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Tempo de tela ilegível; começando do zero");
        }
        return new ScreenTimeData();
    }

    public void Save()
    {
        if (!_dirty) return;
        _dirty = false;
        _lastSave = DateTime.UtcNow;
        try
        {
            ScreenTimeRules.Prune(Data, DateOnly.FromDateTime(DateTime.Now));
            string tmp = _file + ".tmp";
            File.WriteAllBytes(tmp, SecretStore.Protect(JsonSerializer.SerializeToUtf8Bytes(Data)));
            File.Move(tmp, _file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _log.LogWarning(ex, "Falha ao salvar o tempo de tela");
        }
    }

    /// <summary>Apaga tudo o que foi contado.</summary>
    public void Clear()
    {
        Data = new ScreenTimeData();
        _dirty = false;
        try { File.Delete(_file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        _timer?.Stop();
        Save();
    }
}
