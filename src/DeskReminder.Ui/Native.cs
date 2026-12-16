using System.Runtime.InteropServices;

namespace DeskReminder.Ui;

/// <summary>Win32 calls for the non-activating topmost popup (approach verified in the M0 and WPF prototypes).</summary>
internal static partial class Native
{
    public static readonly IntPtr HWND_TOPMOST = new(-1);

    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_SHOWWINDOW = 0x0040;

    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [LibraryImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int DwmSetWindowAttribute(IntPtr hWnd, int attribute, ref int value, int size);

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOPMOST = 0x00000008;
    private const uint GA_ROOT = 2;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT(int x, int y)
    {
        public int X = x;
        public int Y = y;
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr WindowFromPoint(POINT point);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr GetAncestor(IntPtr hWnd, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetClassName(IntPtr hWnd, [Out] char[] className, int maxCount);

    public static bool IsTopmost(IntPtr hWnd) => (GetWindowLongPtr(hWnd, GWL_EXSTYLE).ToInt64() & WS_EX_TOPMOST) != 0;

    public static string ClassName(IntPtr hWnd)
    {
        var buffer = new char[256];
        var length = GetClassName(hWnd, buffer, buffer.Length);
        return length > 0 ? new string(buffer, 0, length) : "?";
    }

    /// <summary>
    /// The top-level window covering <paramref name="hWnd"/> at its centre or inset corners, if that window is the
    /// foreground window and is itself topmost (as full-screen Citrix Desktop Viewer is); otherwise zero. Menus and
    /// other small popups of the foreground app are not foreground windows, so they don't count.
    /// </summary>
    public static IntPtr CoveringForegroundTopmost(IntPtr hWnd)
    {
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero || foreground == hWnd || !IsTopmost(foreground)) return IntPtr.Zero;
        if (!GetWindowRect(hWnd, out var r) || r.Width <= 0 || r.Height <= 0) return IntPtr.Zero;
        const int inset = 16;
        POINT[] points =
        [
            new(r.Left + r.Width / 2, r.Top + r.Height / 2),
            new(r.Left + inset, r.Top + inset),
            new(r.Right - inset, r.Top + inset),
            new(r.Left + inset, r.Bottom - inset),
            new(r.Right - inset, r.Bottom - inset),
        ];
        return points.Any(p => GetAncestor(WindowFromPoint(p), GA_ROOT) == foreground) ? foreground : IntPtr.Zero;
    }

    /// <summary>Raises a window to the top of the topmost band without activating it.</summary>
    public static void BringToTopNoActivate(IntPtr hWnd, bool show = false) =>
        SetWindowPos(hWnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | (show ? SWP_SHOWWINDOW : 0));

    public static void MoveNoActivate(IntPtr hWnd, int x, int y) =>
        SetWindowPos(hWnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);

    /// <summary>Asks Windows 11 to round the window's corners; a no-op on Windows 10.</summary>
    public static void RoundCorners(IntPtr hWnd)
    {
        var preference = DWMWCP_ROUND;
        _ = DwmSetWindowAttribute(hWnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
    }
}
