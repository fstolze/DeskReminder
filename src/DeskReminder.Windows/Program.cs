using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using DeskReminder.Infrastructure;

namespace DeskReminder.Windows;

internal static class Program
{
    /// <summary>
    /// Usage: DeskReminder.exe [--tray] [--test-popup SECONDS] [--data-dir PATH]
    /// --tray starts hidden (used by Start with Windows). --data-dir runs a separate copy with its own data,
    /// diagnostics and single-instance lock, without Start with Windows (for testing).
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        var dataDir = ArgValue(args, "--data-dir") is { Length: > 0 } custom ? Path.GetFullPath(custom) : null;

        // One instance per interactive user session (and data folder); a second launch asks the first to show its window.
        var sid = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        var instance = dataDir is null ? sid : $"{sid}.{DirectoryKey(dataDir)}";
        using var mutex = new Mutex(initiallyOwned: true, $@"Local\DeskReminder.Instance.{instance}", out var createdNew);
        using var activate = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\DeskReminder.Activate.{instance}");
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
            // WPF windows render in software: GPU rendering made the process commit about 300 MB more (measured
            // on Intel Iris Xe) for a UI that gains nothing from it. Over Citrix and RDP WPF uses software anyway.
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            var options = new AppOptions(
                StartHidden: args.Any(a => string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase)),
                DataDirectory: dataDir ?? JsonStateRepository.DefaultDirectory,
                IsolatedDataDirectory: dataDir is not null);
            using var context = new TrayApplicationContext(options, activate);
            if (!context.Started) return 1;
            if (ArgValue(args, "--test-popup") is { } s && int.TryParse(s, out var seconds) && seconds is >= 1 and <= 3600)
                context.ScheduleTestPopup(TimeSpan.FromSeconds(seconds));
            Application.Run(context);
            return 0;
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private static string? ArgValue(string[] args, string name)
    {
        var i = Array.FindIndex(args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static string DirectoryKey(string path) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())))[..16];
}

/// <param name="IsolatedDataDirectory">True for --data-dir: Start with Windows is not offered for such a copy.</param>
internal sealed record AppOptions(bool StartHidden, string DataDirectory, bool IsolatedDataDirectory);
