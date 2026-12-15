using System.Diagnostics;

namespace DeskReminder.Poc;

/// <summary>
/// Topmost alert window shown without activation. Closing it does not acknowledge it;
/// only Done does. Probes and logs its own visibility for the Citrix tests.
/// </summary>
internal sealed class PopupForm : Form
{
    private static readonly int[] ProbeOffsetsMs = [250, 1000, 2000, 5000, 15000, 30000, 60000];
    private static readonly int[] ReassertOffsetsMs = [250, 1000, 2000];
    private const int PeriodicProbeMs = 60000;

    private readonly AlertGroup _group;
    private readonly AlertTarget _target;
    private readonly Label _hint;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 50 };
    private readonly Stopwatch _sinceShown = new();
    private Screen _screen;
    private int _nextProbe;
    private int _nextReassert;
    private long _nextPeriodicMs = ProbeOffsetsMs[^1] + PeriodicProbeMs;
    private bool _closingAcknowledged;

    public PopupForm(AlertGroup group, AlertTarget target, DateTimeOffset shownUtc)
    {
        _group = group;
        _target = target;
        _screen = target.Screen;

        Text = $"DeskReminder test alert #{group.Id}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        // Do not set TopMost: WinForms applies it with SetWindowPos without SWP_NOACTIVATE, which
        // activates the popup and steals focus. WS_EX_TOPMOST in CreateParams is used instead.
        StartPosition = FormStartPosition.Manual;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = new Font("Segoe UI", 11f);
        if (!SystemInformation.HighContrast)
        {
            BackColor = Color.FromArgb(255, 214, 0);
            ForeColor = Color.Black;
        }

        var layout = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Padding = new Padding(20),
        };

        var title = new Label
        {
            Text = $"Test alert #{group.Id}",
            Font = new Font("Segoe UI", 18f, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8),
        };
        var lateMs = (shownUtc - group.ScheduledUtc).TotalMilliseconds;
        var details = new Label
        {
            Text = $"Scheduled: {group.ScheduledUtc.ToLocalTime():HH:mm:ss}\n" +
                   $"Shown: {shownUtc.ToLocalTime():HH:mm:ss} (+{lateMs:F0} ms)\n" +
                   $"Monitor: {_screen.DeviceName} ({ShortRule(target.Rule)})\n" +
                   $"Compatibility mode: {(group.Options.CompatibilityMode ? "on" : "off")}",
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8),
        };
        _hint = new Label
        {
            Text = "Click Done to acknowledge. Closing this window does not dismiss it.",
            AutoSize = true,
            MaximumSize = new Size(LogicalToDeviceUnits(420), 0),
            Margin = new Padding(0, 0, 0, 12),
        };
        var done = new Button
        {
            Text = "&Done",
            AutoSize = true,
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            Padding = new Padding(16, 4, 16, 4),
            BackColor = SystemColors.Control,
            ForeColor = SystemColors.ControlText,
            UseVisualStyleBackColor = true,
            Anchor = AnchorStyles.Right,
            AccessibleName = $"Done, acknowledge test alert {group.Id}",
        };
        done.Click += (_, _) => _group.Acknowledge(this);

        layout.Controls.Add(title);
        layout.Controls.Add(details);
        layout.Controls.Add(_hint);
        layout.Controls.Add(done);
        Controls.Add(layout);

        // Create the window on the target monitor so it gets that monitor's DPI from the start.
        Location = CenteredLocation(PreferredSize);

        _timer.Tick += OnTimerTick;
    }

    public string MonitorName => _screen.DeviceName;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_TOPMOST;
            // The base Form constructor reads CreateParams before our fields are assigned.
            if (_group is not null && _group.Options.NoActivateStyle) cp.ExStyle |= Native.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _hint.MaximumSize = new Size(LogicalToDeviceUnits(420), 0);
        Location = CenteredLocation(Size);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _sinceShown.Start();
        _timer.Start();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Diag.Log($"Alert #{_group.Id} [{MonitorName}] DPI changed {e.DeviceDpiOld} -> {e.DeviceDpiNew}");
        _hint.MaximumSize = new Size(LogicalToDeviceUnits(420), 0);
        BeginInvoke(() => Location = CenteredLocation(Size));
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        Diag.Log($"Alert #{_group.Id} [{MonitorName}] activated (user clicked or focus moved to popup)");
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        Diag.Log($"Alert #{_group.Id} [{MonitorName}] deactivated; foreground now {Diag.Describe(Native.GetForegroundWindow())}");
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_closingAcknowledged && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            _hint.Text = "This alert stays until you click Done.";
            _hint.Font = new Font(_hint.Font, FontStyle.Bold);
            Diag.Log($"Alert #{_group.Id} [{MonitorName}] close request blocked (not acknowledged)");
            return;
        }
        _timer.Stop();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }

    public void CloseAcknowledged()
    {
        _closingAcknowledged = true;
        Close();
    }

    public void Reposition(string reason)
    {
        var match = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == _screen.DeviceName);
        var previous = _screen.DeviceName;
        _screen = match ?? Screen.PrimaryScreen ?? Screen.AllScreens[0];
        Location = CenteredLocation(Size);
        Diag.Log($"Alert #{_group.Id} repositioned after {reason}: {previous} -> {_screen.DeviceName} at {Diag.Fmt(Bounds)}");
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        Probe($"after {reason}");
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        var ms = _sinceShown.ElapsedMilliseconds;

        while (_group.Options.CompatibilityMode && _nextReassert < ReassertOffsetsMs.Length && ms >= ReassertOffsetsMs[_nextReassert])
        {
            var ok = Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            Diag.Log($"Alert #{_group.Id} [{MonitorName}] compat reassert topmost at {ReassertOffsetsMs[_nextReassert]} ms: {(ok ? "ok" : "FAILED")}");
            _nextReassert++;
        }

        if (_nextProbe < ProbeOffsetsMs.Length)
        {
            if (ms >= ProbeOffsetsMs[_nextProbe])
            {
                Probe($"{ProbeOffsetsMs[_nextProbe] / 1000.0:0.##} s");
                _nextProbe++;
                if (_nextProbe >= 3) _timer.Interval = 500;
            }
        }
        else if (ms >= _nextPeriodicMs)
        {
            Probe($"{ms / 1000} s");
            _nextPeriodicMs += PeriodicProbeMs;
        }
    }

    /// <summary>Hit-tests the popup's centre and inset corners to see whether another window covers it.</summary>
    private void Probe(string label)
    {
        if (IsDisposed || !IsHandleCreated) return;
        var b = Bounds;
        const int inset = 12;
        Point[] points =
        [
            new(b.Left + b.Width / 2, b.Top + b.Height / 2),
            new(b.Left + inset, b.Top + inset),
            new(b.Right - inset, b.Top + inset),
            new(b.Left + inset, b.Bottom - inset),
            new(b.Right - inset, b.Bottom - inset),
        ];
        var visible = points.Count(p => Native.GetAncestor(Native.WindowFromPoint(p), Native.GA_ROOT) == Handle);
        var coveredBy = points
            .Select(p => Native.GetAncestor(Native.WindowFromPoint(p), Native.GA_ROOT))
            .FirstOrDefault(h => h != Handle);
        var fg = Native.GetForegroundWindow();
        var fgText = fg == Handle ? "THIS POPUP" : Diag.Describe(fg);
        var verdict = visible == points.Length ? "VISIBLE" : visible == 0 ? "OBSCURED" : "PARTLY OBSCURED";
        Diag.Log($"Alert #{_group.Id} [{MonitorName}] probe {label}: {verdict} {visible}/{points.Length} topmost={Native.IsTopmost(Handle)} foreground={fgText}" +
                 (visible < points.Length ? $" coveredBy={Diag.Describe(coveredBy)}" : ""));
    }

    private Point CenteredLocation(Size size)
    {
        var area = _screen.WorkingArea;
        return new Point(
            area.Left + Math.Max(0, (area.Width - size.Width) / 2),
            area.Top + Math.Max(0, (area.Height - size.Height) / 2));
    }

    private static string ShortRule(string rule) =>
        rule.StartsWith("active window", StringComparison.Ordinal) ? "active window" : rule;
}
