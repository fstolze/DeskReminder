using DeskReminder.Core;
using DeskReminder.Infrastructure;

namespace DeskReminder.Windows;

/// <summary>Popup placement, Start with Windows (with its real status), diagnostics and the test popup.</summary>
internal sealed class SettingsForm : Form
{
    private static readonly (MonitorMode Mode, string Label)[] Modes =
    [
        (MonitorMode.Active, "The monitor I'm working on (active window)"),
        (MonitorMode.Primary, "The primary monitor"),
        (MonitorMode.All, "All monitors"),
    ];

    private readonly ReminderService _service;
    private readonly StartupRegistration _startup = new();
    private readonly string _exePath = Environment.ProcessPath ?? Application.ExecutablePath;
    private readonly ComboBox _mode = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox _compat = new() { AutoSize = true, Text = "Re-assert the on-top position shortly after a popup appears (try this if popups get hidden behind Citrix)" };
    private readonly CheckBox _startWithWindows = new() { AutoSize = true, Text = "Start DeskReminder when I sign in to Windows" };
    private readonly Label _startupStatus = new() { AutoSize = true, ForeColor = SystemColors.GrayText };
    private readonly CheckBox _diagnostics = new() { AutoSize = true, Text = "Keep a diagnostic log (timings and IDs only, never reminder text)" };

    private readonly bool _startupAvailable;

    public SettingsForm(ReminderService service, DiagnosticLog diagnosticLog, AppOptions options, Icon icon)
    {
        _service = service;
        _startupAvailable = !options.IsolatedDataDirectory;
        var settings = service.Settings;

        Text = "DeskReminder settings";
        Icon = icon;
        Font = new Font("Segoe UI", 9.5f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var wrap = LogicalToDeviceUnits(440);
        foreach (var c in new Control[] { _compat, _startWithWindows, _diagnostics, _startupStatus }) c.MaximumSize = new Size(wrap, 0);
        _mode.Width = LogicalToDeviceUnits(320);
        foreach (var (_, label) in Modes) _mode.Items.Add(label);
        _mode.SelectedIndex = Math.Max(0, Array.FindIndex(Modes, m => m.Mode == settings.MonitorMode));
        _compat.Checked = settings.CompatibilityMode;
        _diagnostics.Checked = settings.DiagnosticsEnabled;

        var openLogs = new Button { Text = "Open log folder", AutoSize = true };
        openLogs.Click += (_, _) => TrayApplicationContext.OpenFolder(diagnosticLog.Directory);
        var openData = new Button { Text = "Open data folder", AutoSize = true };
        openData.Click += (_, _) => TrayApplicationContext.OpenFolder(options.DataDirectory);
        var test = new Button { Text = "Test popup in 15 seconds", AutoSize = true };
        test.Click += (_, _) => _service.ScheduleTestAlert(TimeSpan.FromSeconds(15));

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(12) };
        layout.Controls.Add(Heading("Popups"));
        layout.Controls.Add(new Label { Text = "Show popups on:", AutoSize = true, Margin = new Padding(3, 6, 3, 0) });
        layout.Controls.Add(_mode);
        layout.Controls.Add(_compat);
        layout.Controls.Add(new Label
        {
            Text = $"Snooze options: {string.Join(", ", settings.SnoozePresetsMinutes.Select(Formatting.Minutes))}",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
        });
        layout.Controls.Add(test);
        layout.Controls.Add(Heading("Startup"));
        layout.Controls.Add(_startWithWindows);
        layout.Controls.Add(_startupStatus);
        layout.Controls.Add(Heading("Diagnostics and data"));
        layout.Controls.Add(_diagnostics);
        var folders = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
        folders.Controls.AddRange([openLogs, openData]);
        layout.Controls.Add(folders);

        var ok = new Button { Text = "OK", AutoSize = true };
        ok.Click += (_, _) => Accept();
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
        buttons.Controls.AddRange([cancel, ok]);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;

        ShowStartupStatus();
    }

    /// <summary>The settings to save after OK.</summary>
    public AppSettings? Result { get; private set; }

    private Label Heading(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = new Font(Font, FontStyle.Bold),
        Margin = new Padding(3, 12, 3, 3),
    };

    private void ShowStartupStatus()
    {
        if (!_startupAvailable)
        {
            _startWithWindows.Enabled = false;
            _startupStatus.Text = "Not available for a copy started with a separate data folder (--data-dir).";
            return;
        }
        var status = _startup.GetStatus(_exePath);
        _startWithWindows.Checked = status == StartupStatus.Enabled;
        _startupStatus.Text = status switch
        {
            StartupStatus.Enabled => "Status: on.",
            StartupStatus.NotRegistered => "Status: off.",
            StartupStatus.DisabledByUser => "Status: off. It's turned off in Task Manager > Startup apps; ticking the box here turns it back on.",
            StartupStatus.OtherLocation => $"Status: off for this copy. Windows starts another copy: {_startup.RegisteredCommand}. Ticking the box switches it to this copy.",
            _ => "",
        };
    }

    private void Accept()
    {
        if (_startupAvailable)
        {
            var wanted = _startWithWindows.Checked;
            var current = _startup.GetStatus(_exePath);
            try
            {
                if (wanted && current != StartupStatus.Enabled) _startup.Enable(_exePath, clearUserDisable: true);
                else if (!wanted && current is StartupStatus.Enabled or StartupStatus.DisabledByUser) _startup.Disable();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                MessageBox.Show(this, $"DeskReminder couldn't change the startup setting: {ex.Message}", "DeskReminder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                ShowStartupStatus();
                return;
            }
        }

        Result = _service.Settings with
        {
            MonitorMode = Modes[Math.Max(0, _mode.SelectedIndex)].Mode,
            CompatibilityMode = _compat.Checked,
            DiagnosticsEnabled = _diagnostics.Checked,
            StartupEnabled = _startupAvailable ? _startup.GetStatus(_exePath) == StartupStatus.Enabled : _service.Settings.StartupEnabled,
        };
        DialogResult = DialogResult.OK;
    }
}
