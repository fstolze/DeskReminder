using System.Diagnostics;
using Microsoft.Win32;

namespace DeskReminder.Poc;

/// <summary>Control window and tray icon: schedule test alerts, choose monitor mode, view the log.</summary>
internal sealed class ControlForm : Form
{
    private sealed record PendingTest(int Id, DateTimeOffset DueUtc, PopupOptions Options);

    private static readonly (MonitorMode Mode, string Label)[] ModeChoices =
    [
        (MonitorMode.Active, "Active window's monitor"),
        (MonitorMode.Primary, "Primary monitor"),
        (MonitorMode.Cursor, "Mouse cursor's monitor"),
        (MonitorMode.All, "All monitors (mirrored)"),
    ];

    private readonly NumericUpDown _delay;
    private readonly ComboBox _mode;
    private readonly CheckBox _compat;
    private readonly CheckBox _noActivate;
    private readonly Label _status;
    private readonly TextBox _log;
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 100 };
    private readonly List<PendingTest> _pending = [];
    private readonly List<AlertGroup> _open = [];
    private int _nextId = 1;
    private bool _exiting;
    private bool _trayHintShown;

    public ControlForm(int? scheduleSeconds, MonitorMode? initialMode, bool startHidden)
    {
        Text = "DeskReminder POC (M0)";
        Font = new Font("Segoe UI", 9f);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = LogicalToDeviceUnits(new Size(760, 560));
        MinimumSize = LogicalToDeviceUnits(new Size(520, 400));
        Icon = SystemIcons.Information;

        _delay = new NumericUpDown { Minimum = 3, Maximum = 3600, Value = 15, Width = LogicalToDeviceUnits(80) };
        _mode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = LogicalToDeviceUnits(240) };
        foreach (var (_, label) in ModeChoices) _mode.Items.Add(label);
        _mode.SelectedIndex = Array.FindIndex(ModeChoices, c => c.Mode == (initialMode ?? MonitorMode.Active));
        _compat = new CheckBox { Text = "Compatibility mode: re-assert topmost at 250 ms, 1 s and 2 s after showing", AutoSize = true };
        _noActivate = new CheckBox { Text = "Experimental: WS_EX_NOACTIVATE style (popup never takes focus; keyboard can't reach it)", AutoSize = true };

        var schedule = new Button { Text = "&Schedule test popup", AutoSize = true };
        schedule.Click += (_, _) => Schedule((int)_delay.Value);
        var cancel = new Button { Text = "&Cancel pending", AutoSize = true };
        cancel.Click += (_, _) => CancelPending();
        var displays = new Button { Text = "Log &displays", AutoSize = true };
        displays.Click += (_, _) => Diag.LogDisplays("Displays (manual)");
        var openLog = new Button { Text = "Open &log folder", AutoSize = true };
        openLog.Click += (_, _) => OpenLogFolder();

        _status = new Label { AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 8, 3, 3) };
        _log = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = new Font("Consolas", 9f),
        };

        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(8) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddRow(grid, "Delay (seconds):", _delay);
        AddRow(grid, "Show on:", _mode);
        AddSpanning(grid, _compat);
        AddSpanning(grid, _noActivate);
        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        buttons.Controls.AddRange([schedule, cancel, displays, openLog]);
        AddSpanning(grid, buttons);
        AddSpanning(grid, _status);
        AddSpanning(grid, new Label { Text = $"Log: {Diag.Folder}", AutoSize = true, ForeColor = SystemColors.GrayText });

        Controls.Add(_log);   // fill: add first so the top panel docks before it
        Controls.Add(grid);
        AcceptButton = schedule;

        var menu = new ContextMenuStrip();
        menu.Items.Add("Show control window", null, (_, _) => ShowControl());
        menu.Items.Add("Test popup in 15 s", null, (_, _) => Schedule(15));
        menu.Items.Add("Open log folder", null, (_, _) => OpenLogFolder());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApp());
        _tray = new NotifyIcon
        {
            Icon = SystemIcons.Information,
            Text = "DeskReminder POC",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => ShowControl();

        Diag.LineLogged += OnLineLogged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.TimeChanged += OnTimeChanged;

        _tick.Tick += (_, _) => OnTick();
        _tick.Start();

        if (File.Exists(Diag.CurrentFile))
        {
            foreach (var line in File.ReadLines(Diag.CurrentFile).TakeLast(200)) _log.AppendText(line + Environment.NewLine);
        }

        if (startHidden)
        {
            WindowState = FormWindowState.Minimized;
            ShowInTaskbar = false;
            Load += (_, _) => BeginInvoke(HideToTray);
        }
        if (scheduleSeconds is int s) Schedule(s);
        UpdateStatus();
    }

    private static void AddRow(TableLayoutPanel grid, string label, Control control)
    {
        grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 3) });
        grid.Controls.Add(control);
    }

    private static void AddSpanning(TableLayoutPanel grid, Control control)
    {
        grid.Controls.Add(control);
        grid.SetColumnSpan(control, 2);
    }

    private PopupOptions CurrentOptions() =>
        new(ModeChoices[Math.Max(0, _mode.SelectedIndex)].Mode, _compat.Checked, _noActivate.Checked);

    private void Schedule(int seconds)
    {
        var test = new PendingTest(_nextId++, DateTimeOffset.UtcNow.AddSeconds(seconds), CurrentOptions());
        _pending.Add(test);
        Diag.Log($"Scheduled test alert #{test.Id} in {seconds} s (due {test.DueUtc.ToLocalTime():HH:mm:ss.fff}) mode={test.Options.Mode} compat={test.Options.CompatibilityMode} noActivateStyle={test.Options.NoActivateStyle}");
        UpdateStatus();
    }

    private void CancelPending()
    {
        foreach (var t in _pending) Diag.Log($"Cancelled test alert #{t.Id}");
        _pending.Clear();
        UpdateStatus();
    }

    private void OnTick()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var due in _pending.Where(t => t.DueUtc <= now).OrderBy(t => t.DueUtc).ToList())
        {
            _pending.Remove(due);
            var group = new AlertGroup(due.Id, due.DueUtc, due.Options);
            group.Completed += g => { _open.Remove(g); UpdateStatus(); };
            _open.Add(group);
            try
            {
                group.Show();
            }
            catch (Exception ex)
            {
                Diag.Log($"Alert #{due.Id} FAILED to show: {ex}");
                _open.Remove(group);
            }
        }
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        var next = _pending.OrderBy(t => t.DueUtc).FirstOrDefault();
        var pendingText = next is null
            ? "No test pending."
            : $"Next: #{next.Id} in {Math.Max(0, (next.DueUtc - DateTimeOffset.UtcNow).TotalSeconds):F0} s" +
              (_pending.Count > 1 ? $" (+{_pending.Count - 1} more)" : "");
        var text = $"{pendingText}   Open alerts: {_open.Count}";
        if (_status.Text != text) _status.Text = text;
        var trayText = $"DeskReminder POC - {pendingText}";
        _tray.Text = trayText.Length > 63 ? trayText[..63] : trayText;
    }

    private void OnLineLogged(string line)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            BeginInvoke(() => OnLineLogged(line));
            return;
        }
        if (_log.Lines.Length > 1000) _log.Lines = _log.Lines[^500..];
        _log.AppendText(line + Environment.NewLine);
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e) => Diag.Log($"Power mode: {e.Mode}");

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e) => Diag.Log($"Session switch: {e.Reason}");

    private void OnTimeChanged(object? sender, EventArgs e) => Diag.Log("System time changed");

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => OnDisplaySettingsChanged(sender, e));
            return;
        }
        Diag.LogDisplays("Display settings changed");
        foreach (var g in _open) g.RepositionAfterDisplayChange();
    }

    private void ShowControl()
    {
        ShowInTaskbar = true;
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    private void HideToTray()
    {
        Hide();
        if (!_trayHintShown)
        {
            _trayHintShown = true;
            _tray.ShowBalloonTip(3000, "DeskReminder POC", "Still running in the tray. Right-click the icon for options.", ToolTipIcon.Info);
        }
    }

    private static void OpenLogFolder()
    {
        Directory.CreateDirectory(Diag.Folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Diag.Folder}\"") { UseShellExecute = true });
    }

    private void ExitApp()
    {
        if (_pending.Count > 0 || _open.Count > 0)
        {
            var answer = MessageBox.Show(
                "Pending test alerts will not appear after you exit, and open alerts will close. Exit anyway?",
                "DeskReminder POC", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
        }
        _exiting = true;
        Diag.Log($"Exit requested ({_pending.Count} pending, {_open.Count} open)");
        _tray.Visible = false;
        Application.Exit();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized && Visible) HideToTray();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        Diag.LineLogged -= OnLineLogged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.TimeChanged -= OnTimeChanged;
        _tick.Stop();
        _tray.Dispose();
        base.OnFormClosed(e);
    }
}
