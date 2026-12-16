using System.Globalization;
using DeskReminder.Core;
using DeskReminder.Infrastructure;

namespace DeskReminder.Windows;

/// <summary>
/// Create or edit a reminder (spec FR-01, FR-02). Shows the next occurrence before saving, rejects times that
/// don't exist on a DST change and asks which one is meant when a time occurs twice.
/// </summary>
internal sealed class EditorForm : Form
{
    private enum Kind { At, After, Daily, Days }

    private static readonly string[] KindLabels =
        ["Once, at a date and time", "Once, after a countdown", "Every day", "On selected days of the week"];

    private readonly ReminderService _service;
    private readonly string _recurringZoneId;
    private readonly TextBox _title = new() { MaxLength = ReminderRules.TitleMaxLength };
    private readonly TextBox _note = new() { MaxLength = ReminderRules.NoteMaxLength, Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };
    private readonly ComboBox _kind = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly DateTimePicker _date = new() { Format = DateTimePickerFormat.Long };
    private readonly DateTimePicker _time = new() { Format = DateTimePickerFormat.Custom, ShowUpDown = true };
    private readonly NumericUpDown _days = new() { Maximum = 365 };
    private readonly NumericUpDown _hours = new() { Maximum = 23 };
    private readonly NumericUpDown _minutes = new() { Maximum = 59 };
    private readonly FlowLayoutPanel _dayPanel = new() { AutoSize = true, Margin = Padding.Empty, FlowDirection = FlowDirection.TopDown, WrapContents = false };
    private readonly List<CheckBox> _dayBoxes = [];
    private readonly ComboBox _offset = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Label _preview = new() { AutoSize = true };
    private readonly Label _errors = new() { AutoSize = true, ForeColor = Color.DarkRed, Visible = false };
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 1000 };
    private readonly Dictionary<Control, Label> _labels = [];
    private DateTime? _offsetFor;

    public EditorForm(ReminderService service, Reminder? existing, Icon icon)
    {
        _service = service;
        _recurringZoneId = existing?.Schedule is RecurringSchedule rec ? rec.TimeZoneId : service.LocalZone.Id;

        Text = existing is null ? "New reminder" : "Edit reminder";
        Icon = icon;
        Font = new Font("Segoe UI", 9.5f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = existing is null;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var wide = LogicalToDeviceUnits(360);
        _title.Width = wide;
        _note.Width = wide;
        _note.Height = Font.Height * 4 + LogicalToDeviceUnits(8);
        _kind.Width = wide;
        _kind.Items.AddRange(KindLabels);
        _date.Width = LogicalToDeviceUnits(240);
        _time.CustomFormat = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern;
        _time.Width = LogicalToDeviceUnits(120);
        foreach (var n in new[] { _days, _hours, _minutes }) n.Width = LogicalToDeviceUnits(60);
        var dayNames = CultureInfo.CurrentCulture.DateTimeFormat;
        var dayRow = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        foreach (var day in Formatting.WeekOrder())
        {
            var box = new CheckBox
            {
                Text = dayNames.GetAbbreviatedDayName(day),
                AccessibleName = dayNames.GetDayName(day),
                Tag = day,
                AutoSize = true,
                UseMnemonic = false,
                Margin = new Padding(0, 4, LogicalToDeviceUnits(6), 0),
            };
            box.CheckedChanged += (_, _) => UpdatePreview();
            _dayBoxes.Add(box);
            dayRow.Controls.Add(box);
        }
        var presets = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, LogicalToDeviceUnits(2), 0, 0), WrapContents = false };
        presets.Controls.AddRange([
            DayPreset("Week&days", [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday]),
            DayPreset("Weeke&nd", [DayOfWeek.Saturday, DayOfWeek.Sunday])]);
        _dayPanel.Controls.AddRange([dayRow, presets]);
        _offset.Width = wide;
        _preview.MaximumSize = new Size(wide, 0);
        _errors.MaximumSize = new Size(wide, 0);

        var countdown = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        countdown.Controls.AddRange([_days, new Label { Text = "days", AutoSize = true, Margin = new Padding(3, 6, 9, 0) },
            _hours, new Label { Text = "hours", AutoSize = true, Margin = new Padding(3, 6, 9, 0) },
            _minutes, new Label { Text = "minutes", AutoSize = true, Margin = new Padding(3, 6, 3, 0) }]);

        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 0, Padding = new Padding(10) };
        AddRow(grid, "&Title:", _title);
        AddRow(grid, "N&ote:", _note);
        AddRow(grid, "&When:", _kind);
        AddRow(grid, "D&ate:", _date);
        AddRow(grid, "Ti&me:", _time);
        AddRow(grid, "&Countdown:", countdown);
        AddRow(grid, "Da&ys:", _dayPanel);
        AddRow(grid, "W&hich one:", _offset);
        AddRow(grid, "", _preview);
        AddRow(grid, "", _errors);
        _labels[_errors].Visible = false;

        var ok = new Button { Text = existing is null ? "Create" : "Save", AutoSize = true };
        ok.Click += (_, _) => Accept();
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.AddRange([cancel, ok]);
        grid.Controls.Add(buttons, 0, grid.RowCount++);
        grid.SetColumnSpan(buttons, 2);
        Controls.Add(grid);
        AcceptButton = ok;
        CancelButton = cancel;

        Prefill(existing);

        foreach (var c in new Control[] { _kind, _date, _time, _days, _hours, _minutes, _offset })
        {
            switch (c)
            {
                case ComboBox cb: cb.SelectedIndexChanged += (_, _) => UpdateView(); break;
                case DateTimePicker dp: dp.ValueChanged += (_, _) => UpdateView(); break;
                case NumericUpDown nu: nu.ValueChanged += (_, _) => UpdateView(); break;
            }
        }
        _tick.Tick += (_, _) => UpdatePreview();
        _tick.Start();
        UpdateView();
    }

    /// <summary>The validated result after OK.</summary>
    public ReminderDraft? Draft { get; private set; }

    private Kind SelectedKind => (Kind)Math.Max(0, _kind.SelectedIndex);

    private void AddRow(TableLayoutPanel grid, string label, Control control)
    {
        // Explicit cells: auto-placement skips hidden controls, so rows shown later would land in the wrong cells.
        var row = grid.RowCount++;
        var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Top, Margin = new Padding(3, 7, 6, 3) };
        grid.Controls.Add(l, 0, row);
        grid.Controls.Add(control, 1, row);
        _labels[control] = l;
    }

    private void Prefill(Reminder? existing)
    {
        var zone = _service.LocalZone;
        var now = TimeZoneInfo.ConvertTime(_service.UtcNow, zone).DateTime;
        var suggested = now.Date.AddHours(now.Hour + 1).AddMinutes(now.Minute < 30 ? 0 : 30);
        _date.Value = suggested;
        _time.Value = suggested;
        _minutes.Value = 15;
        SetCheckedDays([now.DayOfWeek]);

        switch (existing?.Schedule)
        {
            case null:
                _kind.SelectedIndex = (int)Kind.At;
                return;
            case OneTimeSchedule one:
                var local = TimeZoneInfo.ConvertTime(one.DueUtc, zone).DateTime;
                _kind.SelectedIndex = (int)Kind.At;
                _date.Value = local;
                _time.Value = local;
                break;
            case RecurringSchedule rec:
                // Weekdays, weekly and selected-days reminders are all edited as a set of day checkboxes.
                _kind.SelectedIndex = rec.Kind == RecurrenceKind.Daily ? (int)Kind.Daily : (int)Kind.Days;
                if (rec.Kind != RecurrenceKind.Daily) SetCheckedDays(rec.EffectiveDays());
                _time.Value = DateTime.Today.Add(rec.TimeOfDay.ToTimeSpan());
                break;
        }
        _title.Text = existing.Title;
        _note.Text = existing.Note?.ReplaceLineEndings("\r\n") ?? "";
    }

    private void UpdateView()
    {
        var kind = SelectedKind;
        SetRowVisible(_date, kind == Kind.At);
        SetRowVisible(_time, kind != Kind.After);
        SetRowVisible(_labels.Keys.OfType<FlowLayoutPanel>().First(), kind == Kind.After);
        SetRowVisible(_dayPanel, kind == Kind.Days);
        UpdatePreview();
    }

    private Button DayPreset(string text, DayOfWeek[] days)
    {
        var button = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 0, LogicalToDeviceUnits(6), 0) };
        button.Click += (_, _) => SetCheckedDays(days);
        return button;
    }

    private void ShowErrors(string? text)
    {
        _errors.Text = text ?? "";
        SetRowVisible(_errors, !string.IsNullOrEmpty(text));
    }

    private void SetCheckedDays(IReadOnlyCollection<DayOfWeek> days)
    {
        foreach (var box in _dayBoxes) box.Checked = days.Contains((DayOfWeek)box.Tag!);
    }

    private List<DayOfWeek> CheckedDays() =>
        _dayBoxes.Where(b => b.Checked).Select(b => (DayOfWeek)b.Tag!).ToList();

    private void SetRowVisible(Control control, bool visible)
    {
        control.Visible = visible;
        _labels[control].Visible = visible;
    }

    private void UpdatePreview()
    {
        var schedule = BuildSchedule(out var problem);
        if (schedule is null)
        {
            _preview.Text = problem ?? "";
            _preview.ForeColor = Color.DarkRed;
            return;
        }
        var now = _service.UtcNow;
        DateTimeOffset? next = schedule switch
        {
            OneTimeSchedule one => one.DueUtc,
            RecurringSchedule rec when TimeResolver.TryFindZone(rec.TimeZoneId, out var z) => Recurrence.NextAfter(rec, now, z!),
            _ => null,
        };
        _preview.ForeColor = SystemColors.ControlText;
        _preview.Text = next is { } n
            ? (n <= now ? "That time has already passed." : $"Next: {Formatting.When(n, _service.LocalZone, now)} ({Formatting.Relative(n, now)})")
            : "";
        if (next <= now) _preview.ForeColor = Color.DarkRed;
    }

    /// <summary>Builds the schedule from the inputs, or returns null with a reason the user can fix.</summary>
    private Schedule? BuildSchedule(out string? problem)
    {
        problem = null;
        var time = new TimeOnly(_time.Value.Hour, _time.Value.Minute);
        switch (SelectedKind)
        {
            case Kind.At:
                var local = _date.Value.Date.Add(time.ToTimeSpan());
                var chosen = _offset.SelectedItem is OffsetItem o && _offsetFor == local ? o.Offset : (TimeSpan?)null;
                switch (TimeResolver.ResolveOneTime(local, _service.LocalZone, chosen))
                {
                    case LocalTimeResolution.Valid valid:
                        if (chosen is null) SetRowVisible(_offset, false);
                        return new OneTimeSchedule(valid.Utc);
                    case LocalTimeResolution.Invalid:
                        SetRowVisible(_offset, false);
                        problem = "That time doesn't exist on this date because the clocks go forward. Choose a different time.";
                        return null;
                    case LocalTimeResolution.Ambiguous ambiguous:
                        if (_offsetFor != local)
                        {
                            _offsetFor = local;
                            _offset.Items.Clear();
                            for (var i = 0; i < ambiguous.Offsets.Count; i++)
                                _offset.Items.Add(new OffsetItem(ambiguous.Offsets[i], i == 0));
                        }
                        SetRowVisible(_offset, true);
                        problem = "This time happens twice on this date because the clocks go back. Choose which one you mean.";
                        return null;
                }
                return null;

            case Kind.After:
                var duration = TimeSpan.FromDays((double)_days.Value) + TimeSpan.FromHours((double)_hours.Value) + TimeSpan.FromMinutes((double)_minutes.Value);
                SetRowVisible(_offset, false);
                if (duration < ReminderRules.RelativeMin || duration > ReminderRules.RelativeMax)
                {
                    problem = "A countdown must be between 1 minute and 365 days.";
                    return null;
                }
                return ReminderRules.FromRelative(_service.UtcNow, duration);

            case Kind.Daily:
                SetRowVisible(_offset, false);
                return new RecurringSchedule(RecurrenceKind.Daily, time, _recurringZoneId);

            default:
                SetRowVisible(_offset, false);
                var days = CheckedDays();
                if (days.Count == 0)
                {
                    problem = "Choose at least one day.";
                    return null;
                }
                // Stored in its simplest form, e.g. Monday to Friday as "Weekdays", one day as "Weekly".
                return RecurringSchedule.ForDays(days, time, _recurringZoneId);
        }
    }

    private void Accept()
    {
        var schedule = BuildSchedule(out var problem);
        if (schedule is null)
        {
            ShowErrors(problem);
            return;
        }
        var draft = new ReminderDraft(_title.Text, string.IsNullOrWhiteSpace(_note.Text) ? null : _note.Text, schedule);
        var errors = ReminderRules.Validate(draft, _service.UtcNow);
        if (errors.Count > 0)
        {
            ShowErrors(string.Join(Environment.NewLine, errors));
            if (string.IsNullOrWhiteSpace(_title.Text)) _title.Focus();
            return;
        }
        Draft = draft;
        DialogResult = DialogResult.OK;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tick.Dispose();
        base.Dispose(disposing);
    }

    private sealed record OffsetItem(TimeSpan Offset, bool First)
    {
        public override string ToString() =>
            $"{(First ? "The first one" : "The second one")} ({(First ? "daylight time" : "standard time")}, {Formatting.Offset(Offset)})";
    }
}
