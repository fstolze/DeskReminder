using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace DeskReminder.WpfPoc;

/// <summary>Schedules test popups, chooses options and shows the diagnostics log.</summary>
internal sealed partial class ControlWindow : Window
{
    private sealed record PendingTest(int Id, DateTimeOffset DueUtc, int Count, PopupOptions Options);

    private static readonly int[] Counts = [1, 3, 8];

    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly List<PendingTest> _pending = [];
    private readonly List<PopupWindow> _open = [];
    private readonly Native.WinEventProc _foregroundProc;
    private readonly IntPtr _foregroundHook;
    private int _nextId = 1;

    public ControlWindow(int? scheduleSeconds, int? count, MonitorMode? mode)
    {
        InitializeComponent();
        LogPath.Text = $"Log: {Diag.Folder}";
        if (count is int c) Count.SelectedIndex = Math.Max(0, Array.IndexOf(Counts, c));
        if (mode is MonitorMode m) Mode.SelectedIndex = (int)m;

        Diag.LineLogged += OnLineLogged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        // Out-of-context hook on this (UI) thread: callbacks arrive through its message loop.
        _foregroundProc = OnForegroundChanged;
        _foregroundHook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero,
            _foregroundProc, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
        if (_foregroundHook == IntPtr.Zero) Diag.Log("Foreground hook FAILED to install");
        _tick.Tick += (_, _) => OnTick();
        _tick.Start();

        if (File.Exists(Diag.CurrentFile))
            LogBox.Text = string.Join(Environment.NewLine, File.ReadLines(Diag.CurrentFile).TakeLast(200)) + Environment.NewLine;
        LogBox.ScrollToEnd();
        if (scheduleSeconds is int s) Schedule(s);
        UpdateStatus();
    }

    private PopupOptions CurrentOptions() => new(
        (MonitorMode)Math.Max(0, Mode.SelectedIndex),
        (TopmostMethod)Math.Max(0, TopmostChoice.SelectedIndex),
        (FrameKind)Math.Max(0, FrameChoice.SelectedIndex),
        (OwnerKind)Math.Max(0, OwnerChoice.SelectedIndex),
        Compat.IsChecked == true,
        NoActivate.IsChecked == true,
        Reassert.IsChecked == true);

    private void OnSchedule(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(Delay.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var seconds) || seconds is < 1 or > 3600)
        {
            MessageBox.Show(this, "Enter a delay between 1 and 3600 seconds.", Title);
            return;
        }
        Schedule(seconds);
    }

    private void Schedule(int seconds)
    {
        var test = new PendingTest(_nextId++, DateTimeOffset.UtcNow.AddSeconds(seconds), Counts[Math.Max(0, Count.SelectedIndex)], CurrentOptions());
        _pending.Add(test);
        Diag.Log($"Scheduled test popup #{test.Id} in {seconds} s (due {test.DueUtc.ToLocalTime():HH:mm:ss.fff}) reminders={test.Count} {test.Options}");
        UpdateStatus();
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        foreach (var t in _pending) Diag.Log($"Cancelled test popup #{t.Id}");
        _pending.Clear();
        UpdateStatus();
    }

    private void OnLogDisplays(object sender, RoutedEventArgs e) => Diag.LogDisplays("Displays (manual)");

    private void OnOpenLog(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Diag.Folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Diag.Folder}\"") { UseShellExecute = true });
    }

    private void OnTick()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var due in _pending.Where(t => t.DueUtc <= now).OrderBy(t => t.DueUtc).ToList())
        {
            _pending.Remove(due);
            try
            {
                ShowPopup(due);
            }
            catch (Exception ex)
            {
                Diag.Log($"Popup #{due.Id} FAILED to show: {ex}");
            }
        }
        UpdateStatus();
    }

    private void ShowPopup(PendingTest test)
    {
        var (screen, rule) = ResolveTarget(test.Options.Mode);
        var fgBefore = Native.GetForegroundWindow();
        Diag.Log($"Popup #{test.Id} due (+{(DateTimeOffset.UtcNow - test.DueUtc).TotalMilliseconds:F0} ms) {test.Options}");
        Diag.Log($"Popup #{test.Id} foreground before show: {Diag.Describe(fgBefore)}");
        Diag.LogCitrixProcesses();

        var popup = new PopupWindow(test.Id, test.DueUtc, test.Options, screen, PopupModel.Samples(test.Count, test.DueUtc));
        popup.Finished += p => { _open.Remove(p); UpdateStatus(); };
        _open.Add(popup);
        popup.ShowNoActivate();

        var fgAfter = Native.GetForegroundWindow();
        var stolen = Native.BelongsToThisProcess(fgAfter);
        Diag.Log($"Popup #{test.Id} shown on {screen.DeviceName} via {rule}, display +{(DateTimeOffset.UtcNow - test.DueUtc).TotalMilliseconds:F0} ms after due");
        Diag.Log($"Popup #{test.Id} foreground after show: {Diag.Describe(fgAfter)}{(stolen ? "  ** FOCUS TAKEN BY POPUP **" : "  (focus preserved)")}");
    }

    private static (Forms.Screen Screen, string Rule) ResolveTarget(MonitorMode mode)
    {
        switch (mode)
        {
            case MonitorMode.Primary:
                return (Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens[0], "primary");
            case MonitorMode.Cursor:
                return (Forms.Screen.FromPoint(Forms.Cursor.Position), "cursor");
            default:
                var fg = Native.GetForegroundWindow();
                if (fg != IntPtr.Zero && !Native.BelongsToThisProcess(fg))
                    return (Forms.Screen.FromHandle(fg), $"active window {Diag.Describe(fg)}");
                return (Forms.Screen.FromPoint(Forms.Cursor.Position), "fallback: cursor (no foreign foreground window)");
        }
    }

    private void UpdateStatus()
    {
        var next = _pending.OrderBy(t => t.DueUtc).FirstOrDefault();
        var pendingText = next is null
            ? "No test pending."
            : $"Next: #{next.Id} in {Math.Max(0, (next.DueUtc - DateTimeOffset.UtcNow).TotalSeconds):F0} s" + (_pending.Count > 1 ? $" (+{_pending.Count - 1} more)" : "");
        var text = $"{pendingText}   Open popups: {_open.Count}";
        if ((string)Status.Text != text) Status.Text = text;
    }

    private void OnLineLogged(string line)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnLineLogged(line));
            return;
        }
        if (LogBox.LineCount > 1000) LogBox.Text = string.Join(Environment.NewLine, LogBox.Text.Split(Environment.NewLine)[^500..]);
        LogBox.AppendText(line + Environment.NewLine);
        LogBox.ScrollToEnd();
    }

    private void OnForegroundChanged(IntPtr hook, uint eventType, IntPtr hWnd, int idObject, int idChild, uint thread, uint time)
    {
        foreach (var p in _open.Where(p => p.Options.ReassertOnForeground)) p.ReassertTopmost($"foreground -> {Diag.Describe(hWnd)}");
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e) => Diag.Log($"Power mode: {e.Mode}");

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e) => Diag.Log($"Session switch: {e.Reason}");

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        Diag.LogDisplays("Display settings changed");
        foreach (var p in _open) p.Reposition("display change");
    });

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_pending.Count > 0 || _open.Count > 0)
        {
            var answer = MessageBox.Show(this,
                "Pending test popups will not appear after you exit, and open popups will close. Exit anyway?",
                Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }
        Diag.Log($"Exit requested ({_pending.Count} pending, {_open.Count} open)");
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        Diag.LineLogged -= OnLineLogged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _tick.Stop();
        if (_foregroundHook != IntPtr.Zero) Native.UnhookWinEvent(_foregroundHook);
        foreach (var p in _open.ToList()) p.CloseForExit();
        base.OnClosed(e);
        Application.Current.Shutdown();
    }
}
