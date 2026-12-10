using Microsoft.UI.Xaml.Media;
using NovaTaskbar.Core.Widgets;
using NovaTaskbar.Windows.SystemInfo;

namespace NovaTaskbar.App.Widgets;

/// <summary>Dados mais recentes coletados pelo <see cref="WidgetHost"/>; null = indisponível.</summary>
internal sealed class WidgetData
{
    /// <summary>Amostras guardadas por métrica (a cada 2 s → 80 s de histórico).</summary>
    public const int HistoryLength = 60; // 2 min (painel do sistema, ideia do Spaces Dock)

    public DateTime Now;
    public double? Cpu;
    public MemoryInfo? Memory;
    public (double Down, double Up)? Network;
    public BatteryInfo Battery;
    public AudioVolume.State Volume;
    public MediaState Media = MediaState.None;
    public ImageSource? MediaArt;
    /// <summary>Música tocando ou pausada há pouco (ilha dinâmica).</summary>
    public bool MediaActive;
    /// <summary>Unidades removíveis prontas (lote F).</summary>
    public IReadOnlyList<System.IO.DriveInfo> RemovableDrives = [];
    public IReadOnlyList<KeyboardLanguage> Keyboards = [];
    public IntPtr KeyboardCurrent;
    public IReadOnlyList<PeripheralBattery> Devices = [];

    // ---- Ideias do Spaces Dock
    public double? Gpu;
    public IReadOnlyList<double> Cores = [];
    public DiskUsage.Info? Disk;
    /// <summary>Brilho do monitor do Dock (0–100); null = sem DDC/CI nem WMI.</summary>
    public int? Brightness;
    public IReadOnlyList<ProviderUsage> Ai = [];
    public DateTime AiUpdated;
    public History GpuHistory { get; } = new(HistoryLength);

    public History CpuHistory { get; } = new(HistoryLength);
    public History RamHistory { get; } = new(HistoryLength);
    public History DownHistory { get; } = new(HistoryLength);
    public History UpHistory { get; } = new(HistoryLength);
}
