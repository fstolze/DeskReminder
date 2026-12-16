using DeskReminder.Core;
using DeskReminder.Infrastructure;
using DeskReminder.Ui;

namespace DeskReminder.Windows;

/// <summary>
/// Shows the service's alerts: one popup per targeted monitor (spec FR-07, "Concurrent alerts"). In all-display
/// mode every monitor shows the same alerts, and an action on any copy applies to all of them.
/// </summary>
internal sealed class AlertPresenter(Action<string> reportProblem, DiagnosticLog? diagnostics = null) : IAlertSink, IDisposable
{
    private readonly List<AlertPopup> _windows = [];
    private ForegroundWatcher? _foreground;
    private ReminderService? _service;
    private IReadOnlyList<AlertItem> _current = [];
    private MonitorMode _windowsMode;

    public void Attach(ReminderService service) => _service = service;

    public void ShowAlerts(IReadOnlyList<AlertItem> alerts)
    {
        var previousKeys = _current.Select(a => a.Key).ToHashSet(StringComparer.Ordinal);
        _current = alerts;
        if (alerts.Count == 0)
        {
            CloseAll();
            return;
        }

        if (_windows.Count == 0)
        {
            var settings = _service!.Settings;
            _windowsMode = settings.MonitorMode;
            foreach (var screen in MonitorSelector.Resolve(settings.MonitorMode))
                _windows.Add(CreateWindow(screen, settings));
            // Put popups back on top whenever another app comes to the front (e.g. after the Citrix Desktop Viewer menu).
            _foreground ??= new ForegroundWatcher(() => { foreach (var w in _windows) w.KeepOnTop(); });
        }

        var hasNew = alerts.Any(a => !previousKeys.Contains(a.Key));
        foreach (var w in _windows) w.SetItems(alerts, raise: hasNew);
    }

    public void ReportProblem(string message) => reportProblem(message);

    public void OnDisplaysChanged()
    {
        if (_windows.Count == 0) return;
        var screens = Screen.AllScreens;
        if (_windowsMode == MonitorMode.All)
        {
            foreach (var w in _windows.Where(w => !screens.Any(s => s.DeviceName == w.ScreenName)).ToList())
            {
                _windows.Remove(w);
                w.CloseProgrammatically();
            }
            foreach (var s in screens.Where(s => _windows.All(w => w.ScreenName != s.DeviceName)))
            {
                var window = CreateWindow(s, _service!.Settings);
                _windows.Add(window);
                window.SetItems(_current, raise: true);
            }
        }
        foreach (var w in _windows) w.Reposition();
    }

    private AlertPopup CreateWindow(Screen screen, AppSettings settings) =>
        new(screen, settings.SnoozePresetsMinutes, settings.CompatibilityMode,
            (key, minutes) => _service!.Snooze(key, TimeSpan.FromMinutes(minutes)),
            key => _service!.Acknowledge(key),
            detail => diagnostics?.Write("popup.uncovered", $"screen={screen.DeviceName} {detail}"));

    private void CloseAll()
    {
        _foreground?.Dispose();
        _foreground = null;
        foreach (var w in _windows) w.CloseProgrammatically();
        _windows.Clear();
    }

    public void Dispose() => CloseAll();
}

internal static class MonitorSelector
{
    /// <summary>
    /// Active: the monitor of the foreground window at trigger time, falling back to the cursor's monitor and
    /// then the primary monitor (spec FR-07).
    /// </summary>
    public static IReadOnlyList<Screen> Resolve(MonitorMode mode)
    {
        var primary = Screen.PrimaryScreen ?? Screen.AllScreens[0];
        switch (mode)
        {
            case MonitorMode.All:
                return Screen.AllScreens;
            case MonitorMode.Primary:
                return [primary];
            default:
                var foreground = Native.GetForegroundWindow();
                if (foreground != IntPtr.Zero && !Native.BelongsToThisProcess(foreground))
                    return [Screen.FromHandle(foreground)];
                return [Screen.FromPoint(Cursor.Position) ?? primary];
        }
    }
}
