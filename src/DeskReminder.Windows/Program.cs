using System.Security.Principal;

namespace DeskReminder.Windows;

internal static class Program
{
    /// <summary>
    /// Usage: DeskReminder.exe [--tray] [--test-popup SECONDS]
    /// (--tray starts hidden and is used by Start with Windows).
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        // One instance per interactive user session; a second launch asks the first to show its window.
        var sid = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        using var mutex = new Mutex(initiallyOwned: true, $@"Local\DeskReminder.Instance.{sid}", out var createdNew);
        using var activate = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\DeskReminder.Activate.{sid}");
        if (!createdNew)
        {
            // This process was just started by the user, so it may pass foreground rights to the running instance.
            Native.AllowSetForegroundWindow(Native.ASFW_ANY);
            activate.Set();
            return 0;
        }

        try
        {
            ApplicationConfiguration.Initialize();
            var startHidden = args.Any(a => string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase));
            using var context = new TrayApplicationContext(startHidden, activate);
            if (!context.Started) return 1;
            if (TestPopupDelay(args) is { } delay) context.ScheduleTestPopup(delay);
            Application.Run(context);
            return 0;
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    /// <summary>--test-popup SECONDS schedules an unsaved test popup at startup (for checking a new install).</summary>
    private static TimeSpan? TestPopupDelay(string[] args)
    {
        var i = Array.FindIndex(args, a => string.Equals(a, "--test-popup", StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out var s) && s is >= 1 and <= 3600
            ? TimeSpan.FromSeconds(s)
            : null;
    }
}
