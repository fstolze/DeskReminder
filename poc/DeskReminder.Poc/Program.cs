namespace DeskReminder.Poc;

internal static class Program
{
    /// <summary>
    /// Usage: DeskReminder.Poc.exe [--schedule SECONDS] [--mode active|primary|cursor|all] [--tray]
    /// </summary>
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) => Diag.Log($"UNHANDLED UI exception: {e.Exception}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Diag.Log($"UNHANDLED exception: {e.ExceptionObject}");

        int? scheduleSeconds = null;
        MonitorMode? mode = null;
        var startHidden = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--schedule" when i + 1 < args.Length && int.TryParse(args[i + 1], out var s) && s is >= 1 and <= 3600:
                    scheduleSeconds = s;
                    i++;
                    break;
                case "--mode" when i + 1 < args.Length && Enum.TryParse<MonitorMode>(args[i + 1], ignoreCase: true, out var m):
                    mode = m;
                    i++;
                    break;
                case "--tray":
                    startHidden = true;
                    break;
            }
        }

        Diag.LogEnvironment();
        Application.Run(new ControlForm(scheduleSeconds, mode, startHidden));
        Diag.Log("=== DeskReminder POC exited ===");
    }
}
