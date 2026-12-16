using DeskReminder.Core;
using DeskReminder.Infrastructure;

namespace DeskReminder.Windows;

/// <summary>Management window: upcoming reminders in due-time order (spec FR-03). Closing hides it to the tray.</summary>
internal sealed class MainForm : Form
{
    private readonly ReminderService _service;
    private readonly TrayApplicationContext _app;
    private readonly ListView _list;
    private readonly Button _edit;
    private readonly Button _delete;
    private readonly Button _toggle;
    private readonly Label _status;
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 30_000 };

    public MainForm(ReminderService service, TrayApplicationContext app, Icon icon)
    {
        _service = service;
        _app = app;

        Text = "DeskReminder";
        Icon = icon;
        Font = new Font("Segoe UI", 9.5f);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = LogicalToDeviceUnits(new Size(760, 440));
        MinimumSize = LogicalToDeviceUnits(new Size(520, 300));

        var add = new Button { Text = "&New reminder…", AutoSize = true };
        add.Click += (_, _) => _app.NewReminder(this);
        _edit = new Button { Text = "&Edit…", AutoSize = true };
        _edit.Click += (_, _) => EditSelected();
        _delete = new Button { Text = "De&lete", AutoSize = true };
        _delete.Click += (_, _) => { if (SelectedId is { } id) _app.DeleteReminder(id, this); };
        _toggle = new Button { Text = "&Disable", AutoSize = true };
        _toggle.Click += (_, _) => { if (SelectedId is { } id) _app.ToggleEnabled(id, this); };
        var settings = new Button { Text = "&Settings…", AutoSize = true };
        settings.Click += (_, _) => _app.ShowSettings(this);
        var test = new Button { Text = "&Test popup", AutoSize = true };
        test.Click += (_, _) => _app.ScheduleTestPopup();

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 6, 6, 2) };
        toolbar.Controls.AddRange([add, _edit, _delete, _toggle, settings, test]);

        _list = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            AccessibleName = "Reminders",
        };
        _list.Columns.Add("Reminder", LogicalToDeviceUnits(260));
        _list.Columns.Add("Next", LogicalToDeviceUnits(170));
        _list.Columns.Add("Repeats", LogicalToDeviceUnits(170));
        _list.Columns.Add("Status", LogicalToDeviceUnits(140));
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.ItemActivate += (_, _) => EditSelected();
        _list.KeyDown += OnListKeyDown;

        _status = new Label { Dock = DockStyle.Bottom, AutoSize = false, Height = LogicalToDeviceUnits(26), Padding = new Padding(8, 4, 8, 4) };

        Controls.Add(_list);
        Controls.Add(toolbar);
        Controls.Add(_status);

        _refresh.Tick += (_, _) => RefreshList();
        RefreshList();
    }

    private Guid? SelectedId => _list.SelectedItems.Count == 1 ? (Guid)_list.SelectedItems[0].Tag! : null;

    public void ShowAndActivate()
    {
        RefreshList();
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        if (!Native.BelongsToThisProcess(Native.GetForegroundWindow()))
        {
            // Windows refused the activation (no foreground rights); at least bring the window above others.
            TopMost = true;
            TopMost = false;
        }
        _refresh.Start();
    }

    public void RefreshList()
    {
        if (IsDisposed) return;
        var selected = SelectedId;
        var now = _service.UtcNow;
        var zone = _service.LocalZone;
        var items = _service.Upcoming();

        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var u in items)
        {
            var r = u.Reminder;
            var next = u.NextUtc is { } n ? $"{Formatting.When(n, zone, now)} ({Formatting.Relative(n, now)})" : "—";
            var row = new ListViewItem([r.Title, next, Formatting.Schedule(r.Schedule, zone), StatusText(u, zone, now)])
            {
                Tag = r.Id,
                ForeColor = r.Enabled ? SystemColors.WindowText : SystemColors.GrayText,
            };
            _list.Items.Add(row);
            if (r.Id == selected) row.Selected = true;
        }
        _list.EndUpdate();

        var active = items.Count(u => u.ActiveOccurrence is not null);
        _status.Text = $"{items.Count} reminder{(items.Count == 1 ? "" : "s")}" +
                       (active > 0 ? $" · {active} alert{(active == 1 ? "" : "s")} open" : "") +
                       $" · Data: {JsonStateRepository.DefaultDirectory}";
        UpdateButtons();
    }

    private static string StatusText(UpcomingItem u, TimeZoneInfo zone, DateTimeOffset now)
    {
        if (u.ActiveOccurrence is { State: OccurrenceState.Snoozed, SnoozeUntilUtc: { } until })
            return $"Snoozed until {Formatting.When(until, zone, now)}";
        if (u.ActiveOccurrence is not null) return "Alert showing";
        if (!u.Reminder.Enabled) return "Disabled";
        return u.NextUtc is null ? "Done" : "Scheduled";
    }

    private void UpdateButtons()
    {
        var id = SelectedId;
        _edit.Enabled = _delete.Enabled = _toggle.Enabled = id is not null;
        if (id is { } value)
        {
            var reminder = _service.Engine.Reminders.FirstOrDefault(r => r.Id == value);
            _toggle.Text = reminder is { Enabled: false } ? "En&able" : "&Disable";
        }
    }

    private void EditSelected()
    {
        if (SelectedId is { } id) _app.EditReminder(id, this);
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Delete && SelectedId is { } id)
        {
            _app.DeleteReminder(id, this);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Enter)
        {
            EditSelected();
            e.Handled = true;
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized) HideToTray();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        base.OnFormClosing(e);
    }

    private void HideToTray()
    {
        _refresh.Stop();
        Hide();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _refresh.Dispose();
        base.Dispose(disposing);
    }
}
