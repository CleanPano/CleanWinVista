using System.Diagnostics;
using System.Runtime.InteropServices;
using NovaTaskbar.Core.Widgets;

namespace NovaTaskbar.Windows.SystemInfo;

/// <summary>
/// "Manter acordado" (ideia do Spaces Dock). Usa SetThreadExecutionState com ES_CONTINUOUS: o pedido vale enquanto
/// a thread que chamou estiver viva — chame sempre do UI thread do Dock. Fechar o Dock devolve o Windows ao normal.
/// </summary>
public static class KeepAwake
{
    private const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x00000001, ES_DISPLAY_REQUIRED = 0x00000002;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    public static AwakeMode Current { get; private set; } = AwakeMode.Off;

    public static bool Apply(AwakeMode mode)
    {
        uint flags = mode switch
        {
            AwakeMode.ScreensOn => ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED,
            AwakeMode.ScreensOff => ES_CONTINUOUS | ES_SYSTEM_REQUIRED,
            _ => ES_CONTINUOUS,
        };
        bool ok = SetThreadExecutionState(flags) != 0;
        if (ok) Current = mode;
        return ok;
    }
}

/// <summary>Modo de energia do Windows 11 (Configurações › Energia): eficiência, equilibrado, desempenho.</summary>
public static class PowerModes
{
    public enum Mode { Efficiency, Balanced, Performance }

    private static readonly Guid Efficiency = new("961cc777-2547-4f9d-8174-7d86181b8a7a");
    private static readonly Guid Balanced = Guid.Empty;
    private static readonly Guid Performance = new("ded574b5-45a0-4f42-8737-46345c09c238");

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetEffectiveOverlayScheme(out Guid overlay);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveOverlayScheme(Guid overlay);

    /// <summary>Modo atual; null se o Windows não expõe os modos (ex.: alguns desktops/planos personalizados).</summary>
    public static Mode? Current()
    {
        try
        {
            if (PowerGetEffectiveOverlayScheme(out var g) != 0) return null;
            return g == Efficiency ? Mode.Efficiency : g == Performance ? Mode.Performance : Mode.Balanced;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { return null; }
    }

    public static bool Set(Mode mode)
    {
        try { return PowerSetActiveOverlayScheme(mode switch { Mode.Efficiency => Efficiency, Mode.Performance => Performance, _ => Balanced }) == 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { return false; }
    }
}

/// <summary>Contadores de desempenho (PDH): uso da GPU (motor 3D) e carga de cada núcleo da CPU.</summary>
public sealed class PerfCounters : IDisposable
{
    private const uint PDH_FMT_DOUBLE = 0x00000200, PDH_FMT_NOCAP100 = 0x00008000;
    private const uint PDH_MORE_DATA = 0x800007D2;

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, ref uint itemCount, IntPtr buffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);

    private IntPtr _query, _gpu, _cores;
    private bool _primed;

    public PerfCounters()
    {
        try
        {
            if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0) { _query = IntPtr.Zero; return; }
            if (PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _gpu) != 0) _gpu = IntPtr.Zero;
            if (PdhAddEnglishCounterW(_query, @"\Processor(*)\% Processor Time", IntPtr.Zero, out _cores) != 0) _cores = IntPtr.Zero;
        }
        catch (DllNotFoundException) { _query = IntPtr.Zero; }
    }

    /// <summary>Coleta uma amostra (contadores de taxa precisam de duas; a primeira não tem valor).</summary>
    public bool Sample()
    {
        if (_query == IntPtr.Zero) return false;
        bool ok = PdhCollectQueryData(_query) == 0;
        bool ready = _primed;
        _primed = true;
        return ok && ready;
    }

    /// <summary>
    /// Uso da GPU (0–100): soma do motor 3D de todos os processos, por placa; vale a placa mais ocupada.
    /// null sem contador (driver antigo, VM sem GPU).
    /// </summary>
    public double? Gpu()
    {
        var items = Read(_gpu);
        if (items is null) return null;
        var perAdapter = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in items)
        {
            if (!name.Contains("engtype_3D", StringComparison.OrdinalIgnoreCase)) continue;
            int i = name.IndexOf("_phys_", StringComparison.OrdinalIgnoreCase);
            int l = name.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
            string adapter = l >= 0 && i > l ? name[l..i] : "gpu";
            perAdapter[adapter] = perAdapter.GetValueOrDefault(adapter) + value;
        }
        return perAdapter.Count == 0 ? 0 : Math.Clamp(perAdapter.Values.Max(), 0, 100);
    }

    /// <summary>Carga de cada núcleo lógico (0–100), em ordem; vazio sem contador.</summary>
    public IReadOnlyList<double> Cores()
    {
        var items = Read(_cores);
        if (items is null) return [];
        return items.Where(x => int.TryParse(x.Name, out _))
                    .OrderBy(x => int.Parse(x.Name, System.Globalization.CultureInfo.InvariantCulture))
                    .Select(x => Math.Clamp(x.Value, 0, 100)).ToList();
    }

    private List<(string Name, double Value)>? Read(IntPtr counter)
    {
        if (counter == IntPtr.Zero || !_primed) return null;
        uint size = 0, count = 0;
        uint r = PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, ref count, IntPtr.Zero);
        if (r != PDH_MORE_DATA || size == 0) return null;
        IntPtr buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, ref count, buf) != 0) return null;
            // PDH_FMT_COUNTERVALUE_ITEM_W = { LPWSTR szName; PDH_FMT_COUNTERVALUE { DWORD CStatus; (4 de alinhamento) double } } = 24 bytes em 64 bits.
            int stride = IntPtr.Size == 8 ? 24 : 16;
            if (count > 4096 || (long)count * stride > size) return null; // nunca lê além do buffer que o PDH preencheu
            var list = new List<(string, double)>((int)count);
            for (int k = 0; k < count; k++)
            {
                IntPtr item = buf + k * stride;
                string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)) ?? "";
                int status = Marshal.ReadInt32(item + IntPtr.Size);
                if (status is not (0 or 1)) continue; // PDH_CSTATUS_VALID_DATA / NEW_DATA
                double value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item + IntPtr.Size + 8));
                if (!double.IsNaN(value)) list.Add((name, value));
            }
            return list;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero) { PdhCloseQuery(_query); _query = IntPtr.Zero; }
    }
}

/// <summary>Uso do disco do sistema (C:).</summary>
public static class DiskUsage
{
    public readonly record struct Info(string Name, double UsedPercent, long FreeBytes, long TotalBytes);

    public static Info? SystemDrive()
    {
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
            var d = new DriveInfo(root);
            if (!d.IsReady || d.TotalSize <= 0) return null;
            return new Info(d.Name.TrimEnd('\\'), 100.0 * (d.TotalSize - d.TotalFreeSpace) / d.TotalSize, d.TotalFreeSpace, d.TotalSize);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}

/// <summary>
/// Brilho do monitor por DDC/CI (monitores externos, dxva2 do próprio Windows — sem pacotes de terceiros).
/// As chamadas DDC são lentas (dezenas de ms): use fora do UI thread.
/// </summary>
public static class MonitorBrightness
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
    }

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count, [Out] PHYSICAL_MONITOR[] monitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyPhysicalMonitors(uint count, [In] PHYSICAL_MONITOR[] monitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorBrightness(IntPtr monitor, out uint min, out uint current, out uint max);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetMonitorBrightness(IntPtr monitor, uint value);

    /// <summary>Brilho atual (0–100) do monitor; null se nem DDC/CI nem WMI respondem.</summary>
    public static int? Read(IntPtr hMonitor) => Ddc(hMonitor, null);

    /// <summary>Define o brilho (0–100). Retorna o valor aplicado ou null.</summary>
    public static int? Set(IntPtr hMonitor, int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        return Ddc(hMonitor, percent);
    }

    private static int? Ddc(IntPtr hMonitor, int? set)
    {
        if (hMonitor == IntPtr.Zero) return null;
        try
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint n) || n == 0 || n > 8) return null;
            var mons = new PHYSICAL_MONITOR[n];
            if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, n, mons)) return null;
            try
            {
                foreach (var m in mons)
                {
                    if (!GetMonitorBrightness(m.hPhysicalMonitor, out uint min, out uint cur, out uint max) || max <= min) continue;
                    if (set is { } p)
                    {
                        uint value = (uint)Math.Round(min + (max - min) * p / 100.0);
                        if (!SetMonitorBrightness(m.hPhysicalMonitor, value)) continue;
                        return p;
                    }
                    return (int)Math.Round(100.0 * (cur - min) / (max - min));
                }
                return null;
            }
            finally { DestroyPhysicalMonitors(n, mons); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }
}

/// <summary>PIDs ancestrais de um processo (Toolhelp32) — liga o agente ao terminal onde ele roda.</summary>
public static class ProcessTree
{
    private const uint TH32CS_SNAPPROCESS = 0x00000002;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize, cntUsage, th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID, cntThreads, th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>Pai, avô… de <paramref name="pid"/> (sem ele mesmo), até <paramref name="max"/> níveis.</summary>
    public static List<int> Ancestors(int pid, int max = 24)
    {
        var parent = new Dictionary<int, int>();
        IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return [];
        try
        {
            var e = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            if (Process32FirstW(snap, ref e))
                do { parent[(int)e.th32ProcessID] = (int)e.th32ParentProcessID; } while (Process32NextW(snap, ref e));
        }
        finally { CloseHandle(snap); }

        var result = new List<int>();
        int cur = pid;
        while (result.Count < max && parent.TryGetValue(cur, out int p) && p > 4 && p != cur && !result.Contains(p))
        {
            result.Add(p);
            cur = p;
        }
        return result;
    }
}
