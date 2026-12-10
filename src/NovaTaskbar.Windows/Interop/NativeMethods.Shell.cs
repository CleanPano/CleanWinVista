using System.Runtime.InteropServices;

namespace NovaTaskbar.Windows.Interop;

/// <summary>Ganchos do shell (documentados): avisos de janela "pedindo atenção" (FlashWindow), como a barra do Windows recebe.</summary>
public static partial class NativeMethods
{
    /// <summary>wParam da mensagem "SHELLHOOK": uma janela está piscando (pedindo atenção). lParam = a janela.</summary>
    public const int HSHELL_FLASH = 0x8006;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterShellHookWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeregisterShellHookWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern uint RegisterWindowMessage(string lpString);
}
