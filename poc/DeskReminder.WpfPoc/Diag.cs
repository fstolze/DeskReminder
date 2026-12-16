using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace DeskReminder.WpfPoc;

/// <summary>
/// Timestamped local diagnostics for the Citrix compatibility tests.
/// Logs window classes and process names only, never window titles.
/// </summary>
internal static class Diag
{
    private static readonly object Gate = new();

    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskReminder", "poc-logs");

    public static string CurrentFile => Path.Combine(Folder, $"wpf-poc-{DateTime.Now:yyyyMMdd}.log");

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
        Log("=== DeskReminder WPF POC started ===");
        Log($"App {typeof(Diag).Assembly.GetName().Version}, .NET {Environment.Version}, 64-bit process={Environment.Is64BitProcess}");
        Log($"Windows: {WindowsBuild()}");
        Log($"Citrix Workspace: {CitrixWorkspaceVersion() ?? "not found in uninstall registry"}");
        Log($"Session id={Process.GetCurrentProcess().SessionId}, this app in remote session={Forms.SystemInformation.TerminalServerSession}, " +
            $"high contrast={SystemParameters.HighContrast}, WPF render tier={System.Windows.Media.RenderCapability.Tier >> 16}");
        LogDisplays("Displays at startup");
        LogCitrixProcesses();
    }

    public static void LogDisplays(string heading)
    {
        var screens = Forms.Screen.AllScreens;
        Log($"{heading}: {screens.Length} display(s)");
        for (var i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            Log($"  #{i} {s.DeviceName}{(s.Primary ? " PRIMARY" : "")} bounds={Fmt(s.Bounds)} work={Fmt(s.WorkingArea)}");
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

    public static string Fmt(System.Drawing.Rectangle r) => $"{r.Left},{r.Top} {r.Width}x{r.Height}";

    private static string WindowsBuild()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (key is null) return Environment.OSVersion.VersionString;
            var display = key.GetValue("DisplayVersion") as string ?? "?";
            var build = key.GetValue("CurrentBuild") as string ?? "?";
            var ubr = key.GetValue("UBR")?.ToString() ?? "?";
            var edition = key.GetValue("EditionID") as string ?? "?";
            return $"{edition} {display}, build {build}.{ubr}";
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
