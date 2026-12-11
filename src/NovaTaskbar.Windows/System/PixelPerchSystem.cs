using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace NovaTaskbar.Windows.SystemInfo;

// ============================================================================================================
// Ideias do PixelPerch (github.com/Rover1218/PixelPerch, MIT): fontes de avisos rápidos (volume, microfone, Caps Lock,
// Bluetooth), gerenciador de tarefas e o atalho Espaço do Explorador. Só as ideias; código próprio.
// ============================================================================================================

/// <summary>
/// Avisa na hora quando o volume ou o mudo do dispositivo padrão (saída e microfone) mudam — por tecla, fone, gesto
/// ou outro app. Usa o callback do Core Audio (sem timer). <see cref="Rebind"/> segue a troca de dispositivo padrão.
/// </summary>
public sealed class VolumeWatcher : IDisposable
{
    public readonly record struct Change(bool Capture, float Level, bool Muted);

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object? iface);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
        [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
    }

    [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(IntPtr data);
    }

    [ComVisible(true)]
    private sealed class Callback(VolumeWatcher owner, bool capture) : IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr data)
        {
            // AUDIO_VOLUME_NOTIFICATION_DATA: GUID guidEventContext; BOOL bMuted; float fMasterVolume; …
            if (data == IntPtr.Zero) return 0;
            bool muted = Marshal.ReadInt32(data, 16) != 0;
            float level = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, 20));
            owner.Changed?.Invoke(owner, new Change(capture, level, muted));
            return 0;
        }
    }

    private sealed class Binding
    {
        public object? Endpoint;
        public Callback? Callback;
        public string Id = "";
    }

    private readonly ILogger _log;
    private readonly Binding _render = new(), _capture = new();

    public VolumeWatcher(ILogger log) { _log = log; }

    /// <summary>Chega num thread do sistema: quem ouve deve passar para o UI thread.</summary>
    public event EventHandler<Change>? Changed;

    /// <summary>Liga (ou religa, se o dispositivo padrão mudou). Barato quando nada mudou.</summary>
    public void Rebind()
    {
        Bind(_render, 0 /* eRender */, 1 /* eMultimedia */, capture: false);
        Bind(_capture, 1 /* eCapture */, 2 /* eCommunications */, capture: true);
    }

    private void Bind(Binding b, int flow, int role, bool capture)
    {
        object? enumObj = null;
        IMMDevice? device = null;
        try
        {
            enumObj = new MMDeviceEnumerator();
            if (((IMMDeviceEnumerator)enumObj).GetDefaultAudioEndpoint(flow, role, out device) < 0 || device is null) { Unbind(b); return; }
            device.GetId(out string id);
            if (id == b.Id && b.Endpoint != null) return;
            Unbind(b);
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            if (device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out var ep) < 0 || ep is null) return;
            var cb = new Callback(this, capture);
            if (((IAudioEndpointVolume)ep).RegisterControlChangeNotify(cb) < 0) { Marshal.ReleaseComObject(ep); return; }
            b.Endpoint = ep;
            b.Callback = cb;
            b.Id = id;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            _log.LogDebug(ex, "Avisos de volume indisponíveis");
        }
        finally
        {
            if (device != null) Marshal.ReleaseComObject(device);
            if (enumObj != null) Marshal.ReleaseComObject(enumObj);
        }
    }

    private static void Unbind(Binding b)
    {
        try
        {
            if (b.Endpoint is IAudioEndpointVolume ep && b.Callback != null) ep.UnregisterControlChangeNotify(b.Callback);
        }
        catch (COMException) { }
        if (b.Endpoint != null) Marshal.ReleaseComObject(b.Endpoint);
        b.Endpoint = null;
        b.Callback = null;
        b.Id = "";
    }

    public void Dispose()
    {
        Unbind(_render);
        Unbind(_capture);
    }
}

/// <summary>Avisa quando um aparelho Bluetooth conecta (fone, mouse, controle). Ignora os que já estavam conectados ao ligar.</summary>
public sealed class BluetoothWatcher : IDisposable
{
    private readonly List<DeviceWatcher> _watchers = new();
    private readonly HashSet<string> _known = new();
    private readonly ILogger _log;
    private bool _ready;

    public BluetoothWatcher(ILogger log) { _log = log; }

    /// <summary>Nome do aparelho que acabou de conectar (num thread do sistema).</summary>
    public event EventHandler<string>? Connected;

    public void Start()
    {
        if (_watchers.Count > 0) return;
        try
        {
            foreach (string selector in new[]
            {
                BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),
                BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),
            })
            {
                var w = DeviceInformation.CreateWatcher(selector);
                w.Added += (_, d) =>
                {
                    bool isNew;
                    lock (_known) isNew = _known.Add(d.Id);
                    if (isNew && _ready && !string.IsNullOrWhiteSpace(d.Name)) Connected?.Invoke(this, d.Name);
                };
                w.Removed += (_, d) => { lock (_known) _known.Remove(d.Id); };
                w.Updated += (_, _) => { };
                w.EnumerationCompleted += (_, _) => _ready = true;
                w.Start();
                _watchers.Add(w);
            }
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Aviso de Bluetooth indisponível");
        }
    }

    public void Dispose()
    {
        foreach (var w in _watchers)
            try { if (w.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) w.Stop(); }
            catch (Exception) { }
        _watchers.Clear();
    }
}

/// <summary>
/// Gancho de teclado de baixo nível, mínimo: só olha Caps Lock (para o aviso) e Espaço (prévia de arquivo no Explorador).
/// O callback roda no thread que instalou o gancho (o UI thread) e precisa ser rápido: nada de E/S aqui.
/// </summary>
public sealed class KeyboardHook : IDisposable
{
    private delegate IntPtr LowLevelProc(int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelProc fn, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] private static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr extra; }

    private const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104;
    private const int VK_SPACE = 0x20, VK_CAPITAL = 0x14, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;
    private const uint LLKHF_INJECTED = 0x10;

    private readonly LowLevelProc _proc;
    private IntPtr _hook;

    public KeyboardHook() { _proc = Proc; }

    /// <summary>Caps Lock mudou (true = ligado). Chamado depois de a tecla ser solta.</summary>
    public Action<bool>? CapsLockChanged { get; set; }

    /// <summary>
    /// Espaço sem modificadores: devolve true para "engolir" a tecla (a prévia foi aberta/fechada). Recebe a janela em
    /// primeiro plano. Só é chamado quando definido.
    /// </summary>
    public Func<IntPtr, bool>? SpacePressed { get; set; }

    public bool Active => _hook != IntPtr.Zero;

    public void Start()
    {
        if (_hook == IntPtr.Zero) _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
    }

    public void Stop()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private IntPtr Proc(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            int msg = wParam.ToInt32();
            if (k.vkCode == VK_CAPITAL && msg == WM_KEYUP && CapsLockChanged is { } caps)
                caps((GetKeyState(VK_CAPITAL) & 1) != 0);
            else if (k.vkCode == VK_SPACE && msg == WM_KEYDOWN && (k.flags & LLKHF_INJECTED) == 0 && SpacePressed is { } space
                     && !Down(VK_SHIFT) && !Down(VK_CONTROL) && !Down(VK_MENU) && !Down(VK_LWIN) && !Down(VK_RWIN))
            {
                try { if (space(Interop.NativeMethods.GetForegroundWindow())) return 1; }
                catch (Exception) { /* nunca derrubar o teclado do Windows */ }
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    public void Dispose() => Stop();
}

/// <summary>Processos para o gerenciador de tarefas do painel do Sistema: CPU (entre duas leituras) e memória.</summary>
public sealed class ProcessSampler
{
    public readonly record struct Row(int Pid, string Name, string Title, double Cpu, long Memory, bool HasWindow);

    private Dictionary<int, TimeSpan> _last = new();
    private DateTime _lastAt = DateTime.MinValue;

    /// <summary>Nomes que nunca recebem o "✕" (o Windows precisa deles; encerrar trava ou desloga).</summary>
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso", "svchost", "fontdrvhost",
        "dwm", "explorer", "sihost", "ctfmon", "Memory Compression", "MsMpEng", "SecurityHealthService", "spoolsv", "audiodg",
        "StartMenuExperienceHost", "ShellExperienceHost", "SearchHost", "RuntimeBroker", "TextInputHost", "conhost", "dllhost",
        "taskhostw", "WmiPrvSE", "NovaTaskbar",
    };

    public static bool CanEnd(string name, int pid) => pid > 4 && pid != Environment.ProcessId && !Protected.Contains(name);

    /// <summary>Lê todos os processos do usuário. A 1ª leitura dá CPU 0; a partir da 2ª, a média do intervalo.</summary>
    public List<Row> Sample()
    {
        var now = DateTime.UtcNow;
        double wall = _lastAt == DateTime.MinValue ? 0 : (now - _lastAt).TotalMilliseconds * Environment.ProcessorCount;
        var next = new Dictionary<int, TimeSpan>();
        var rows = new List<Row>();
        int session = Process.GetCurrentProcess().SessionId;
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.SessionId != session || p.Id <= 4) continue;
                TimeSpan cpu;
                try { cpu = p.TotalProcessorTime; } catch (Exception) { continue; } // processos protegidos
                next[p.Id] = cpu;
                double pct = wall > 0 && _last.TryGetValue(p.Id, out var before) ? Math.Clamp((cpu - before).TotalMilliseconds / wall * 100, 0, 100) : 0;
                string title = "";
                bool window = false;
                try { window = p.MainWindowHandle != IntPtr.Zero; title = window ? p.MainWindowTitle : ""; } catch (Exception) { }
                rows.Add(new Row(p.Id, p.ProcessName, title, pct, p.WorkingSet64, window));
            }
            catch (Exception) { }
            finally { p.Dispose(); }
        }
        _last = next;
        _lastAt = now;
        return rows;
    }

    /// <summary>Junta processos do mesmo programa (Chrome com 20 processos vira uma linha).</summary>
    public static List<(string Name, string Title, double Cpu, long Memory, int Count, List<int> Pids)> Group(IEnumerable<Row> rows) =>
        rows.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.FirstOrDefault(r => r.Title.Length > 0).Title ?? "", g.Sum(r => r.Cpu), g.Sum(r => r.Memory), g.Count(), g.Select(r => r.Pid).ToList()))
            .ToList();

    /// <summary>Encerra (como o "Finalizar tarefa"): pede para fechar as janelas; quem não fechar em 2 s é encerrado.</summary>
    public static async Task<bool> EndAsync(IEnumerable<int> pids)
    {
        bool any = false;
        foreach (int pid in pids)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (!CanEnd(p.ProcessName, pid)) continue;
                if (p.MainWindowHandle != IntPtr.Zero && p.CloseMainWindow() && await Task.Run(() => p.WaitForExit(2000))) { any = true; continue; }
                p.Kill(entireProcessTree: false);
                any = true;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        }
        return any;
    }
}

/// <summary>Quanto tempo desde o último toque no mouse/teclado (para não contar tempo de tela com a pessoa longe).</summary>
public static class UserIdle
{
    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize, dwTime; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    public static TimeSpan Elapsed()
    {
        var i = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref i)) return TimeSpan.Zero;
        return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - i.dwTime));
    }
}

/// <summary>Nome amigável de um executável (descrição do arquivo, "Google Chrome"), com cache.</summary>
public static class AppNames
{
    private static readonly Dictionary<string, string> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static string Of(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return "";
        lock (Cache)
        {
            if (Cache.TryGetValue(exePath, out var n)) return n;
            string name = Path.GetFileNameWithoutExtension(exePath);
            try
            {
                var info = FileVersionInfo.GetVersionInfo(exePath);
                if (!string.IsNullOrWhiteSpace(info.FileDescription) && info.FileDescription.Length <= 60) name = info.FileDescription.Trim();
            }
            catch (Exception) { }
            Cache[exePath] = name;
            return name;
        }
    }
}

/// <summary>
/// Esconde o aviso de volume/brilho do próprio Windows enquanto o Dock mostra o mesmo (opcional). Procura só a janelinha
/// do aviso: pequena e perto da borda — a mesma classe também serve ao Alt+Tab, que é bem maior e nunca é tocado.
/// </summary>
public static class WindowsOsd
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int i);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }

    public static void HideIfShown()
    {
        int screenH = GetSystemMetrics(1 /* SM_CYSCREEN */);
        foreach (string cls in new[] { "XamlExplorerHostIslandWindow", "NativeHWNDHost" })
        {
            IntPtr h = IntPtr.Zero;
            for (int guard = 0; guard < 20 && (h = FindWindowEx(IntPtr.Zero, h, cls, null)) != IntPtr.Zero; guard++)
            {
                if (!IsWindowVisible(h) || !GetWindowRect(h, out var r)) continue;
                int w = r.R - r.L, hh = r.B - r.T;
                if (w is > 0 and < 500 && hh is > 0 and < 260 && r.B > screenH - 320) ShowWindow(h, 0 /* SW_HIDE */);
            }
        }
    }
}

/// <summary>
/// A cópia pediu para ficar fora do histórico? Gerenciadores de senha marcam a cópia com formatos combinados
/// (os mesmos que o histórico Win+V do Windows respeita). Só olha os formatos; não lê o conteúdo.
/// </summary>
public static class ClipboardFormats
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr h);

    public static bool IsSensitive()
    {
        var present = new List<string>();
        foreach (var name in NovaTaskbar.Core.Tools.ClipboardRules.SensitiveFormats)
        {
            uint f = RegisterClipboardFormat(name);
            if (f != 0 && IsClipboardFormatAvailable(f)) present.Add(name);
        }
        int? canInclude = null;
        uint ci = RegisterClipboardFormat("CanIncludeInClipboardHistory");
        if (ci != 0 && IsClipboardFormatAvailable(ci) && OpenClipboard(IntPtr.Zero))
        {
            try
            {
                IntPtr h = GetClipboardData(ci);
                IntPtr p = h == IntPtr.Zero ? IntPtr.Zero : GlobalLock(h);
                if (p != IntPtr.Zero) { canInclude = Marshal.ReadInt32(p); GlobalUnlock(h); }
            }
            finally { CloseClipboard(); }
        }
        return NovaTaskbar.Core.Tools.ClipboardRules.IsSensitive(present, canInclude);
    }
}
