using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using NovaTaskbar.Core.Apps;
using NovaTaskbar.Core.Configuration;
using NovaTaskbar.Windows.Interop;

namespace NovaTaskbar.Windows.Apps;

/// <summary>
/// Abre apps com ShellExecuteEx (verbo "open", sem argumentos vindos da configuração).
/// Apps empacotados abrem por shell:AppsFolder\&lt;AUMID&gt;, como o menu Iniciar faz.
/// </summary>
public sealed class AppLauncher(ILogger<AppLauncher> log)
{
    public bool Launch(PinnedApp app) => Launch(app.Path, app.DisplayName);

    public bool Launch(string path, string displayName)
    {
        if (!SettingsValidator.IsAcceptablePath(path, out var reason))
        {
            log.LogWarning("Lançamento recusado ({Reason}): {Path}", reason, path);
            return false;
        }
        bool packaged = AppIdentity.TryGetPackagedAumid(path, out _);
        if (!packaged && !File.Exists(path) && !Directory.Exists(path))
        {
            log.LogWarning("Arquivo não encontrado: {Path}", path);
            return false;
        }

        NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
        var info = new NativeMethods.SHELLEXECUTEINFO
        {
            cbSize = Marshal.SizeOf<NativeMethods.SHELLEXECUTEINFO>(),
            fMask = NativeMethods.SEE_MASK_NOASYNC,
            lpVerb = "open",
            lpFile = path,
            lpDirectory = packaged || Directory.Exists(path) ? null : Path.GetDirectoryName(path),
            nShow = NativeMethods.SW_SHOWNORMAL,
        };
        var sw = Stopwatch.StartNew();
        if (!NativeMethods.ShellExecuteEx(ref info))
        {
            int err = Marshal.GetLastWin32Error();
            // 1223 = ERROR_CANCELLED (usuário cancelou UAC, por exemplo): não é falha do Dock.
            if (err != 1223) log.LogWarning("ShellExecuteEx falhou para {Path}: {Error}", path, new Win32Exception(err).Message);
            return false;
        }
        log.LogInformation("Aberto {Name} em {Ms} ms", displayName, sw.ElapsedMilliseconds);
        return true;
    }

    /// <summary>
    /// Abre arquivos soltos sobre o ícone de um app COM esse app (ideia do PixelPerch; código próprio). Exe/atalho: os
    /// caminhos vão como argumentos (entre aspas, só caminhos locais que existem). App da loja: ativação "para arquivo" do
    /// próprio Windows, um arquivo por vez.
    /// </summary>
    public bool OpenWith(string appPath, IReadOnlyList<string> files)
    {
        var ok = files.Where(f => Path.IsPathFullyQualified(f) && !f.StartsWith(@"\\", StringComparison.Ordinal) && (File.Exists(f) || Directory.Exists(f))).Take(20).ToList();
        if (ok.Count == 0) return false;
        if (AppIdentity.TryGetPackagedAumid(appPath, out var aumid)) return ActivateForFiles(aumid, ok);

        string exe = appPath;
        if (exe.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            var link = ShellLink.Read(exe);
            if (link?.Aumid is { Length: > 0 } a && string.IsNullOrEmpty(link.TargetPath)) return ActivateForFiles(a, ok);
            exe = link?.TargetPath ?? "";
        }
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(exe)) return false;
        try
        {
            NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" };
            foreach (var f in ok) psi.ArgumentList.Add(f);
            using var p = Process.Start(psi);
            log.LogInformation("Aberto com {App}: {Count} arquivo(s)", Path.GetFileName(exe), ok.Count);
            return p is not null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            log.LogWarning(ex, "Abrir com {App} falhou", exe);
            return false;
        }
    }

    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationActivationManager
    {
        [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, [MarshalAs(UnmanagedType.LPWStr)] string? arguments, int options, out uint processId);
        [PreserveSig] int ActivateForFile([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, IntPtr itemArray, [MarshalAs(UnmanagedType.LPWStr)] string? verb, out uint processId);
    }

    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
    private class ApplicationActivationManager { }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindCtx, ref Guid riid, out IntPtr item);

    [DllImport("shell32.dll", PreserveSig = true)]
    private static extern int SHCreateShellItemArrayFromShellItem(IntPtr item, ref Guid riid, out IntPtr array);

    private bool ActivateForFiles(string aumid, IReadOnlyList<string> files)
    {
        bool any = false;
        Guid shellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe"), itemArray = new("b63ea76d-1f85-456f-a19c-48159efa858b");
        try
        {
            var mgr = (IApplicationActivationManager)new ApplicationActivationManager();
            foreach (var f in files)
            {
                if (SHCreateItemFromParsingName(f, IntPtr.Zero, ref shellItem, out var item) < 0) continue;
                try
                {
                    if (SHCreateShellItemArrayFromShellItem(item, ref itemArray, out var arr) < 0) continue;
                    try { any |= mgr.ActivateForFile(aumid, arr, "open", out _) >= 0; }
                    finally { Marshal.Release(arr); }
                }
                finally { Marshal.Release(item); }
            }
            Marshal.ReleaseComObject(mgr);
        }
        catch (COMException ex) { log.LogWarning(ex, "Ativação para arquivo falhou ({Aumid})", aumid); }
        return any;
    }
}
