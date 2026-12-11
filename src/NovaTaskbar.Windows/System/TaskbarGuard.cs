using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using NovaTaskbar.Core.Tools;

namespace NovaTaskbar.Windows.SystemInfo;

/// <summary>
/// Esconde a barra de tarefas do Windows enquanto o Dock está aberto e garante que ela volte: o estado anterior é
/// gravado num arquivo ANTES de esconder; sair do Dock, o processo vigia (que espera o Dock fechar, inclusive se ele
/// travar) e a próxima abertura restauram a partir desse arquivo. A bandeja (ícones perto do relógio) continua sendo
/// da barra do Windows: o Explorer não deixa outro programa hospedar esses ícones de forma suportada.
/// </summary>
public static class TaskbarGuard
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int L, T, R, B; }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage, uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll")] private static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);

    private const uint ABM_GETSTATE = 4, ABM_SETSTATE = 10;
    private const int ABS_AUTOHIDE = 1, ABS_ALWAYSONTOP = 2;
    private const int SW_HIDE = 0, SW_SHOWNA = 8;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static IEnumerable<IntPtr> TrayWindows()
    {
        var main = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null);
        if (main != IntPtr.Zero) yield return main;
        IntPtr after = IntPtr.Zero;
        for (int i = 0; i < 16; i++)
        {
            after = FindWindowEx(IntPtr.Zero, after, "Shell_SecondaryTrayWnd", null);
            if (after == IntPtr.Zero) yield break;
            yield return after;
        }
    }

    private static int GetState()
    {
        var d = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>() };
        return (int)SHAppBarMessage(ABM_GETSTATE, ref d).ToUInt32();
    }

    private static void SetState(int state)
    {
        var d = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null), lParam = state };
        SHAppBarMessage(ABM_SETSTATE, ref d);
    }

    /// <summary>A barra do Windows está aparecendo (alguma das janelas visível).</summary>
    public static bool AnyVisible() => TrayWindows().Any(IsWindowVisible);

    /// <summary>Esconde a barra. Grava o marcador só na primeira vez (não perde o estado original ao esconder de novo).</summary>
    public static void Hide(string markerFile, int dockPid)
    {
        if (!File.Exists(markerFile))
        {
            var m = new TaskbarMarker { WasAutoHide = (GetState() & ABS_AUTOHIDE) != 0, DockPid = dockPid, Since = DateTime.Now };
            Directory.CreateDirectory(Path.GetDirectoryName(markerFile)!);
            File.WriteAllText(markerFile, JsonSerializer.Serialize(m, Json)); // primeiro grava, depois esconde
        }
        SetState(ABS_AUTOHIDE); // a área de trabalho volta a ocupar o espaço da barra
        foreach (var h in TrayWindows()) ShowWindow(h, SW_HIDE);
    }

    /// <summary>Devolve a barra ao estado de antes. Sem marcador, não faz nada (a barra nunca foi mexida).</summary>
    public static bool Restore(string markerFile)
    {
        if (!File.Exists(markerFile)) return false;
        TaskbarMarker? m = null;
        try { m = JsonSerializer.Deserialize<TaskbarMarker>(File.ReadAllText(markerFile)); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        SetState(m?.WasAutoHide == true ? ABS_AUTOHIDE : ABS_ALWAYSONTOP);
        foreach (var h in TrayWindows()) ShowWindow(h, SW_SHOWNA);
        try { File.Delete(markerFile); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return true;
    }

    /// <summary>
    /// Processo vigia ("CleanWinVista.exe --watchdog PID"): espera o Dock terminar (fechar, travar e ser morto, atualizar)
    /// e restaura a barra se ela ainda estiver escondida. Retorna o código de saída do processo.
    /// </summary>
    public static int Watch(int dockPid, string markerFile)
    {
        try
        {
            using var p = Process.GetProcessById(dockPid);
            p.WaitForExit();
        }
        catch (ArgumentException) { /* já saiu */ }
        catch (InvalidOperationException) { }
        Thread.Sleep(1500); // o próprio Dock costuma restaurar ao sair; dá tempo para isso
        Restore(markerFile);
        return 0;
    }
}
