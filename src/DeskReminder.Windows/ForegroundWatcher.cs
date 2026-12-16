using System.Runtime.InteropServices;

namespace DeskReminder.Windows;

/// <summary>
/// Calls back on the UI thread whenever another application's window comes to the foreground. Used to put open
/// popups back on top: some full-screen apps (the Citrix Desktop Viewer menu, for example) raise themselves above
/// other topmost windows when activated, and the popup would otherwise stay hidden behind them.
/// </summary>
internal sealed class ForegroundWatcher : IDisposable
{
    // Out-of-context hooks call back on the thread that installed them, through its message loop.
    [ThreadStatic] private static ForegroundWatcher? t_current;

    private readonly Action _changed;
    private IntPtr _hook;

    public unsafe ForegroundWatcher(Action changed)
    {
        _changed = changed;
        t_current = this;
        _hook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero,
            &OnEvent, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
    }

    public bool IsActive => _hook != IntPtr.Zero;

    [UnmanagedCallersOnly]
    private static void OnEvent(IntPtr hook, uint eventType, IntPtr hWnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            t_current?._changed();
        }
#pragma warning disable CA1031 // An exception must not escape into native code; keeping the popup on top is best effort.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            Native.UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
        }
        if (t_current == this) t_current = null;
    }
}
