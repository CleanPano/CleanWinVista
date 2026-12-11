using System.Runtime.InteropServices;
using NovaTaskbar.Core.Tools;

namespace NovaTaskbar.Windows.SystemInfo;

/// <summary>
/// Lê (somente leitura) a central de notificações do usuário, o banco que o próprio Windows mantém em
/// %LOCALAPPDATA%\Microsoft\Windows\Notifications\wpndatabase.db, usando o SQLite que já vem no Windows (winsqlite3.dll).
/// Não precisa de identidade de pacote nem de permissão extra: é um arquivo do próprio usuário. Formato não documentado:
/// qualquer erro devolve lista vazia (sem selos), nunca derruba o Dock.
/// </summary>
public static class NotificationDb
{
    private const string Lib = "winsqlite3.dll";
    private const int SQLITE_OK = 0, SQLITE_ROW = 100, SQLITE_OPEN_READONLY = 1;

    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)] private static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)] private static extern int sqlite3_close_v2(IntPtr db);
    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)] private static extern int sqlite3_busy_timeout(IntPtr db, int ms);
    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)] private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int bytes, out IntPtr stmt, IntPtr tail);
    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)] private static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)] private static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)] private static extern IntPtr sqlite3_column_blob(IntPtr stmt, int col);
    [DllImport(Lib, CallingConvention = CallingConvention.Winapi)] private static extern int sqlite3_column_bytes(IntPtr stmt, int col);

    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft", "Windows", "Notifications", "wpndatabase.db");

    private static byte[] Z(string s) => System.Text.Encoding.UTF8.GetBytes(s + "\0");

    private static string Col(IntPtr stmt, int col)
    {
        int n = sqlite3_column_bytes(stmt, col);
        var p = sqlite3_column_blob(stmt, col);
        if (n <= 0 || p == IntPtr.Zero) return "";
        var buf = new byte[Math.Min(n, 64 * 1024)];
        Marshal.Copy(p, buf, 0, buf.Length);
        return System.Text.Encoding.UTF8.GetString(buf);
    }

    public static List<NotificationRow> Read(string? path = null)
    {
        var rows = new List<NotificationRow>();
        path ??= DefaultPath;
        if (!File.Exists(path)) return rows;
        IntPtr db = IntPtr.Zero, stmt = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(Z(path), out db, SQLITE_OPEN_READONLY, IntPtr.Zero) != SQLITE_OK) return rows;
            sqlite3_busy_timeout(db, 250);
            const string sql = "SELECT h.PrimaryId, n.Type, n.Payload FROM Notification n JOIN NotificationHandler h ON h.RecordId = n.HandlerId " +
                               "WHERE n.Type IN ('toast','badge') LIMIT 2000";
            if (sqlite3_prepare_v2(db, Z(sql), -1, out stmt, IntPtr.Zero) != SQLITE_OK) return rows;
            while (sqlite3_step(stmt) == SQLITE_ROW)
                rows.Add(new NotificationRow(Col(stmt, 0), Col(stmt, 1), Col(stmt, 2)));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or SEHException or AccessViolationException) { rows.Clear(); }
        finally
        {
            if (stmt != IntPtr.Zero) sqlite3_finalize(stmt);
            if (db != IntPtr.Zero) sqlite3_close_v2(db);
        }
        return rows;
    }
}
