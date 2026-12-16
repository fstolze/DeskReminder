using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskReminder.Core;
using DeskReminder.Infrastructure;

namespace DeskReminder.Ui;

/// <summary>
/// Create or edit a reminder (spec FR-01, FR-02): Once, Countdown or Repeat, with the next time shown before
/// saving. The rules live in <see cref="EditorModel"/>; this window only moves values between it and the controls.
/// </summary>
public sealed partial class EditorWindow : Window
{
    private static readonly (string Label, int Hour, int Minute)[] TimePicks = [("9:00 AM", 9, 0), ("12:00 PM", 12, 0), ("5:00 PM", 17, 0)];
    private static readonly (string Label, int Minutes)[] CountdownPicks = [("15 min", 15), ("30 min", 30), ("1 hour", 60), ("2 hours", 120), ("1 day", 1440)];

    private readonly ReminderService _service;
    private readonly EditorModel _model;
    private readonly Func<ReminderDraft, IntPtr, bool> _save;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<ToggleButton> _dayButtons = [];
    private bool _loading = true;

    /// <param name="save">
    /// Saves the draft; gets this window's handle to own any message box. Returns false to keep the editor open
    /// (validation failed or the user declined a confirmation).
    /// </param>
    public EditorWindow(ReminderService service, Reminder? existing, System.Drawing.Icon icon, Func<ReminderDraft, IntPtr, bool> save)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(icon);
        _service = service;
        _save = save;
        _model = new EditorModel(existing, service.UtcNow, service.LocalZone);
#pragma warning disable WPF0001 // Fluent theme (light/dark following Windows) is still marked experimental.
        ThemeMode = ThemeMode.System;
#pragma warning restore WPF0001
        InitializeComponent();
        Icon = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        Title = existing is null ? "New reminder" : "Edit reminder";
        SaveButton.Content = existing is null ? "Create" : "Save";
        TitleBox.MaxLength = ReminderRules.TitleMaxLength;
        NoteBox.MaxLength = ReminderRules.NoteMaxLength;

        BuildDayButtons();
        foreach (var (label, hour, minute) in TimePicks)
            TimeChips.Children.Add(Pill(DateTime.Today.AddHours(hour).AddMinutes(minute).ToString("t", CultureInfo.CurrentCulture),
                () => TimeBox.Text = TimeText.Format(new TimeOnly(hour, minute)), $"Set time to {label}"));
        foreach (var (label, minutes) in CountdownPicks)
            CountdownChips.Children.Add(Pill(label, () => SetCountdown(minutes), $"Remind me in {label}"));

        TitleBox.Text = _model.Title;
        NoteBox.Text = _model.Note;
        DateBox.SelectedDate = _model.Date;
        TimeBox.Text = _model.Time;
        DaysBox.Text = _model.CountdownDays;
        HoursBox.Text = _model.CountdownHours;
        MinutesBox.Text = _model.CountdownMinutes;
        (_model.Kind switch { EditorKind.Countdown => CountdownKind, EditorKind.Repeat => RepeatKind, _ => OnceKind }).IsChecked = true;
        SyncDayButtons();
        _loading = false;

        _tick.Tick += (_, _) => UpdatePreview();
        Loaded += (_, _) =>
        {
            TitleBox.Focus();
            TitleBox.SelectAll();
            _tick.Start();
        };
        Closed += (_, _) => _tick.Stop();
        UpdateView();
    }

    /// <summary>Shows the editor modally, owned by <paramref name="owner"/> (a window handle, or zero for none).</summary>
    public bool? ShowDialog(IntPtr owner)
    {
        if (owner != IntPtr.Zero) new WindowInteropHelper(this).Owner = owner;
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return ShowDialog();
    }

    private Button Pill(string text, Action click, string accessibleName)
    {
        var b = new Button { Content = text, Style = (Style)FindResource("Pill") };
        System.Windows.Automation.AutomationProperties.SetName(b, accessibleName);
        b.Click += (_, _) => click();
        return b;
    }

    private void BuildDayButtons()
    {
        var names = CultureInfo.CurrentCulture.DateTimeFormat;
        foreach (var day in Formatting.WeekOrder())
        {
            var shortest = names.GetShortestDayName(day);
            var button = new ToggleButton
            {
                Content = shortest.Length <= 2 ? shortest : shortest[..1],
                Tag = day,
                Style = (Style)FindResource("DayPill"),
                ToolTip = names.GetDayName(day),
            };
            System.Windows.Automation.AutomationProperties.SetName(button, names.GetDayName(day));
            button.Click += (_, _) =>
            {
                if (button.IsChecked == true) _model.Days.Add(day);
                else _model.Days.Remove(day);
                UpdatePreview();
            };
            _dayButtons.Add(button);
            DayButtons.Children.Add(button);
        }
    }

    private void SyncDayButtons()
    {
        foreach (var b in _dayButtons) b.IsChecked = _model.Days.Contains((DayOfWeek)b.Tag);
    }

    private void SetDays(IEnumerable<DayOfWeek> days)
    {
        _model.SetDays(days);
        SyncDayButtons();
        UpdatePreview();
    }

    private void SetCountdown(int minutes)
    {
        _loading = true;
        DaysBox.Text = minutes >= 1440 ? (minutes / 1440).ToString(CultureInfo.CurrentCulture) : "";
        HoursBox.Text = minutes % 1440 >= 60 ? (minutes % 1440 / 60).ToString(CultureInfo.CurrentCulture) : "";
        MinutesBox.Text = minutes % 60 > 0 ? (minutes % 60).ToString(CultureInfo.CurrentCulture) : "";
        _loading = false;
        ReadInputs();
        UpdatePreview();
    }

    private void OnWeekdays(object sender, RoutedEventArgs e) => SetDays(EditorModel.Weekdays);

    private void OnWeekend(object sender, RoutedEventArgs e) => SetDays(EditorModel.Weekend);

    private void OnEveryDay(object sender, RoutedEventArgs e) => SetDays(Enum.GetValues<DayOfWeek>());

    private void OnKindChanged(object sender, RoutedEventArgs e)
    {
        if (_loading && !IsInitialized) return;
        UpdateView();
    }

    private void OnInputChanged(object sender, EventArgs e)
    {
        if (_loading) return;
        UpdatePreview();
    }

    private void ReadInputs()
    {
        _model.Title = TitleBox.Text;
        _model.Note = NoteBox.Text;
        _model.Kind = RepeatKind.IsChecked == true ? EditorKind.Repeat : CountdownKind.IsChecked == true ? EditorKind.Countdown : EditorKind.Once;
        _model.Date = DateBox.SelectedDate ?? _model.Date;
        _model.Time = TimeBox.Text;
        _model.CountdownDays = DaysBox.Text;
        _model.CountdownHours = HoursBox.Text;
        _model.CountdownMinutes = MinutesBox.Text;
        _model.ChosenOffset = OffsetPanel.Visibility == Visibility.Visible && OffsetBox.SelectedItem is OffsetChoice c ? c.Offset : null;
    }

    private void UpdateView()
    {
        if (DatePanel is null) return; // still loading the XAML
        ReadInputs();
        DatePanel.Visibility = Show(_model.Kind == EditorKind.Once);
        TimePanel.Visibility = Show(_model.Kind != EditorKind.Countdown);
        DaysPanel.Visibility = Show(_model.Kind == EditorKind.Repeat);
        CountdownPanel.Visibility = Show(_model.Kind == EditorKind.Countdown);
        UpdatePreview();
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private EditorResult UpdatePreview()
    {
        if (PreviewText is null) return new EditorResult(null, null, null);
        ReadInputs();
        var now = _service.UtcNow;
        var result = _model.Build(now);

        if (result.Ambiguous is { } choices)
        {
            if (OffsetPanel.Visibility != Visibility.Visible || OffsetBox.Items.Count != choices.Count)
            {
                OffsetBox.ItemsSource = choices;
                OffsetPanel.Visibility = Visibility.Visible;
            }
        }
        else if (_model.Kind != EditorKind.Once || result.Schedule is null || _model.ChosenOffset is null)
        {
            OffsetPanel.Visibility = Visibility.Collapsed;
            OffsetBox.ItemsSource = null;
        }

        var bad = result.Schedule is null || EditorModel.IsPast(result, now);
        PreviewText.Text = _model.Preview(result, now);
        PreviewText.SetResourceReference(TextBlock.ForegroundProperty, bad ? "SystemFillColorCriticalBrush" : "TextFillColorPrimaryBrush");
        PreviewIcon.Text = bad ? "" : "";
        return result;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var result = UpdatePreview();
        if (result.Schedule is null)
        {
            ShowError(result.Problem);
            return;
        }
        var draft = _model.Draft(result.Schedule);
        var errors = ReminderRules.Validate(draft, _service.UtcNow);
        if (errors.Count > 0)
        {
            ShowError(string.Join(Environment.NewLine, errors));
            if (string.IsNullOrWhiteSpace(TitleBox.Text)) TitleBox.Focus();
            return;
        }
        ShowError(null);
        if (_save(draft, new WindowInteropHelper(this).Handle)) DialogResult = true;
    }

    private void ShowError(string? text)
    {
        ErrorText.Text = text ?? "";
        ErrorText.Visibility = Show(!string.IsNullOrEmpty(text));
    }
}
