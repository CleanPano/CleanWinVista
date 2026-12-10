using System.Runtime.InteropServices;

namespace NovaTaskbar.Windows.Interop;

/// <summary>
/// Caixa "Abrir" do Windows (GetOpenFileNameW) numa thread STA própria e SEM janela dona.
/// O FileOpenPicker preso à janela do Dock fechava ao clicar nele: o Dock é sempre-no-topo, não ativável e
/// se reposiciona/esconde sozinho, e a caixa (janela filha dele) ia junto. Assim ela é uma janela independente.
/// </summary>
public static class AppFilePicker
{
    private const int OFN_PATHMUSTEXIST = 0x00000800, OFN_FILEMUSTEXIST = 0x00001000, OFN_EXPLORER = 0x00080000,
        OFN_NODEREFERENCELINKS = 0x00100000, OFN_DONTADDTORECENT = 0x02000000, OFN_FORCESHOWHIDDEN = 0;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OPENFILENAME
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        public string lpstrFilter;
        public IntPtr lpstrCustomFilter;
        public int nMaxCustFilter;
        public int nFilterIndex;
        public IntPtr lpstrFile;
        public int nMaxFile;
        public IntPtr lpstrFileTitle;
        public int nMaxFileTitle;
        public string? lpstrInitialDir;
        public string lpstrTitle;
        public int Flags;
        public short nFileOffset;
        public short nFileExtension;
        public string? lpstrDefExt;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        public IntPtr lpTemplateName;
        public IntPtr pvReserved;
        public int dwReserved;
        public int FlagsEx;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetOpenFileNameW(ref OPENFILENAME ofn);

    /// <summary>Escolhe um .exe ou .lnk (o atalho é devolvido como atalho, sem resolver o destino). null = cancelado.</summary>
    public static Task<string?> PickAppAsync(string title, string filterName)
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t = new Thread(() =>
        {
            const int max = 4096;
            IntPtr buf = Marshal.AllocHGlobal(max * 2);
            try
            {
                Marshal.WriteInt16(buf, 0);
                var ofn = new OPENFILENAME
                {
                    lStructSize = Marshal.SizeOf<OPENFILENAME>(),
                    hwndOwner = IntPtr.Zero,
                    lpstrFilter = $"{filterName} (*.exe;*.lnk)\0*.exe;*.lnk\0\0",
                    nFilterIndex = 1,
                    lpstrFile = buf,
                    nMaxFile = max,
                    lpstrInitialDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    lpstrTitle = title,
                    Flags = OFN_PATHMUSTEXIST | OFN_FILEMUSTEXIST | OFN_EXPLORER | OFN_NODEREFERENCELINKS | OFN_DONTADDTORECENT | OFN_FORCESHOWHIDDEN,
                };
                tcs.TrySetResult(GetOpenFileNameW(ref ofn) ? Marshal.PtrToStringUni(buf) : null);
            }
            catch (Exception ex) { tcs.TrySetException(ex); }
            finally { Marshal.FreeHGlobal(buf); }
        }) { IsBackground = true, Name = "AppFilePicker" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return tcs.Task;
    }
}
