using System.Windows;

namespace DeskReminder.WpfPoc;

internal static class Program
{
    /// <summary>
    /// Usage: DeskReminder.WpfPoc.exe [--schedule SECONDS] [--count 1|3|8] [--mode active|primary|cursor]
    /// </summary>
    [STAThread]
    private static void Main(string[] args)
    {
        int? scheduleSeconds = null;
        int? count = null;
        MonitorMode? mode = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--schedule" when i + 1 < args.Length && int.TryParse(args[i + 1], out var s) && s is >= 1 and <= 3600:
                    scheduleSeconds = s;
                    i++;
                    break;
                case "--count" when i + 1 < args.Length && int.TryParse(args[i + 1], out var c):
                    count = c;
                    i++;
                    break;
                case "--mode" when i + 1 < args.Length && Enum.TryParse<MonitorMode>(args[i + 1], ignoreCase: true, out var m):
                    mode = m;
                    i++;
                    break;
            }
        }

        var app = new Application
        {
            // Fluent (Windows 11) theme for the stock controls, following the system light/dark setting.
            ThemeMode = ThemeMode.System,
            ShutdownMode = ShutdownMode.OnExplicitShutdown,
        };
        app.DispatcherUnhandledException += (_, e) => Diag.Log($"UNHANDLED UI exception: {e.Exception}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Diag.Log($"UNHANDLED exception: {e.ExceptionObject}");

        Diag.LogEnvironment();
        var control = new ControlWindow(scheduleSeconds, count, mode);
        control.Show();
        app.Run();
        Diag.Log("=== DeskReminder WPF POC exited ===");
    }
}
