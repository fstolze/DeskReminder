using System.Diagnostics;
using Microsoft.Win32;

namespace DeskReminder.Poc;

/// <summary>
/// Timestamped local diagnostics for the Citrix compatibility tests.
/// Logs window classes and process names only, never window titles.
/// </summary>
internal static class Diag
{
    private static readonly object Gate = new();

    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskReminder", "poc-logs");

    public static string CurrentFile => Path.Combine(Folder, $"poc-{DateTime.Now:yyyyMMdd}.log");

    /// <summary>Raised on the logging thread; subscribers must marshal to the UI thread.</summary>
    public static event Action<string>? LineLogged;

    public static void Log(string message)
    {
        var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} {message}";
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(CurrentFile, line + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        LineLogged?.Invoke(line);
    }

    public static string Describe(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return "none";
        var pid = Native.ProcessIdOf(hWnd);
        string process;
        try { process = Process.GetProcessById((int)pid).ProcessName; }
        catch (ArgumentException) { process = "?"; }
        catch (InvalidOperationException) { process = "?"; }
        return $"[hwnd=0x{hWnd.ToInt64():X} class={Native.GetClassName(hWnd)} process={process}({pid})]";
    }

    public static void LogEnvironment()
    {
        Log("=== DeskReminder POC started ===");
        Log($"App {typeof(Diag).Assembly.GetName().Version}, .NET {Environment.Version}, 64-bit process={Environment.Is64BitProcess}");
        Log($"Windows: {WindowsBuild()}");
        Log($"Citrix Workspace: {CitrixWorkspaceVersion() ?? "not found in uninstall registry"}");
        Log($"Session id={Process.GetCurrentProcess().SessionId}, this app in remote session={SystemInformation.TerminalServerSession}, high contrast={SystemInformation.HighContrast}");
        LogDisplays("Displays at startup");
        LogCitrixProcesses();
    }

    public static void LogDisplays(string heading)
    {
        var screens = Screen.AllScreens;
        Log($"{heading}: {screens.Length} display(s)");
        for (var i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            var center = new Point(s.Bounds.Left + s.Bounds.Width / 2, s.Bounds.Top + s.Bounds.Height / 2);
            var dpi = Native.DpiAt(center);
            Log($"  #{i} {s.DeviceName}{(s.Primary ? " PRIMARY" : "")} bounds={Fmt(s.Bounds)} work={Fmt(s.WorkingArea)} dpi={dpi} ({dpi * 100 / 96}%)");
        }
    }

    public static void LogCitrixProcesses()
    {
        string[] names = ["wfica32", "CDViewer", "Citrix.DesktopViewer.App", "SelfService", "Receiver", "concentr"];
        var running = names
            .Select(n => (n, count: Process.GetProcessesByName(n).Length))
            .Where(x => x.count > 0)
            .Select(x => $"{x.n}x{x.count}")
            .ToList();
        Log($"Citrix processes running: {(running.Count == 0 ? "none" : string.Join(", ", running))}");
    }

    public static string Fmt(Rectangle r) => $"{r.Left},{r.Top} {r.Width}x{r.Height}";

    private static string WindowBuild(RegistryKey? key)
    {
        if (key is null) return Environment.OSVersion.VersionString;
        var display = key.GetValue("DisplayVersion") as string ?? "?";
        var build = key.GetValue("CurrentBuild") as string ?? "?";
        var ubr = key.GetValue("UBR")?.ToString() ?? "?";
        var edition = key.GetValue("EditionID") as string ?? "?";
        return $"{edition} {display}, build {build}.{ubr}";
    }

    private static string WindowsBuild()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            return WindowBuild(key);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return Environment.OSVersion.VersionString;
        }
    }

    private static string? CitrixWorkspaceVersion()
    {
        const string uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        (RegistryHive hive, RegistryView view)[] roots =
        [
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Default),
        ];
        foreach (var (hive, view) in roots)
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view).OpenSubKey(uninstall);
                if (root is null) continue;
                foreach (var name in root.GetSubKeyNames())
                {
                    using var app = root.OpenSubKey(name);
                    if (app?.GetValue("DisplayName") is string displayName &&
                        displayName.StartsWith("Citrix Workspace", StringComparison.OrdinalIgnoreCase))
                    {
                        return $"{displayName} {app.GetValue("DisplayVersion")}";
                    }
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        }
        return null;
    }
}
