using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using DeskReminder.Infrastructure;
using Forms = System.Windows.Forms;

namespace DeskReminder.Ui;

/// <summary>
/// The reminder popup for one monitor. Topmost and shown without activation, as verified in the M0 and WPF
/// prototypes: the window keeps WS_CAPTION (hidden by WindowChrome) like the WinForms popup, is made topmost with
/// SetWindowPos(SWP_NOACTIVATE), and never uses Window.Topmost. Closing does not dismiss alerts; only Snooze or
/// Done does.
/// </summary>
public sealed partial class AlertPopup : Window
{
    private static readonly int[] ReassertDelaysMs = [250, 750, 1000]; // 250 ms, 1 s and 2 s after showing

    // After another app comes to the front: again 250 ms, 1 s and 3 s later. Citrix Desktop Viewer, restored from
    // minimized, raises itself above other topmost windows a moment after it is activated.
    private static readonly int[] FollowUpDelaysMs = [250, 750, 2000];

    private readonly AlertPopupModel _model = new();
    private readonly IReadOnlyList<int> _presets;
    private readonly bool _compatibilityMode;
    private readonly Action<string, int> _snooze;
    private readonly Action<string> _done;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer _reassert = new();
    private readonly DispatcherTimer _followUp = new();
    private readonly DispatcherTimer _watchdog = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Action<string>? _trace;
    private Forms.Screen _screen;
    private IntPtr _hwnd;
    private int _reassertStep;
    private int _followUpStep;
    private bool _closingAllowed;
    private bool _movedByUser;

    /// <param name="screen">The monitor to show on.</param>
    /// <param name="snoozePresets">Snooze choices in minutes.</param>
    /// <param name="compatibilityMode">Re-assert the topmost position 250 ms, 1 s and 2 s after showing.</param>
    /// <param name="snooze">Called with an alert key and minutes; may change the alerts shown.</param>
    /// <param name="done">Called with an alert key; may change the alerts shown.</param>
    /// <param name="trace">Optional diagnostics: called with a short event description, never reminder text.</param>
    public AlertPopup(Forms.Screen screen, IReadOnlyList<int> snoozePresets, bool compatibilityMode,
        Action<string, int> snooze, Action<string> done, Action<string>? trace = null)
    {
        _trace = trace;
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(snoozePresets);
        _screen = screen;
        _presets = snoozePresets;
        _compatibilityMode = compatibilityMode;
        _snooze = snooze;
        _done = done;

        ApplyColors();
        InitializeComponent();
        // Keep WS_CAPTION like the WinForms popup (a caption-less window was covered by Citrix), but let the
        // content cover the whole window.
        WindowStyle = WindowStyle.SingleBorderWindow;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(0),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        });
        ChipList.ItemsSource = AlertText.Chips(_presets)
            .Select(m => new ChipItem(m, AlertText.ChipLabel(m), $"Snooze {AlertText.MenuLabel(m)}"))
            .ToList();
        DataContext = _model;

        SourceInitialized += (_, _) => Native.RoundCorners(new WindowInteropHelper(this).Handle);
        SizeChanged += (_, _) => Center();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Center, DispatcherPriority.Loaded);
        _refresh.Tick += (_, _) => _model.Refresh(DateTimeOffset.UtcNow, TimeZoneInfo.Local);
        _reassert.Tick += OnReassertTick;
        _followUp.Tick += OnFollowUpTick;
        _watchdog.Tick += (_, _) => CheckCovered();
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
    }

    /// <summary>The device name of the monitor this popup belongs to.</summary>
    public string ScreenName => _screen.DeviceName;

    /// <summary>Shows the given alerts; <paramref name="raise"/> re-asserts the topmost position (new alert arrived).</summary>
    public void SetItems(IReadOnlyList<AlertItem> items, bool raise)
    {
        _model.SetItems(items, DateTimeOffset.UtcNow, TimeZoneInfo.Local);
        if (_hwnd == IntPtr.Zero)
        {
            ShowNoActivate();
        }
        else if (raise)
        {
            Native.BringToTopNoActivate(_hwnd);
            StartReassert();
        }
    }

    /// <summary>After a display change: move to the same monitor if it still exists, otherwise to the primary one.</summary>
    public void Reposition()
    {
        _screen = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == _screen.DeviceName)
                  ?? Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens[0];
        _movedByUser = false; // displays changed: start again from the centre of the monitor
        Center();
        KeepOnTop();
    }

    /// <summary>
    /// Another app came to the front: raise the popup back to the top of the topmost band without activating it,
    /// now and a few times shortly after.
    /// </summary>
    public void KeepOnTop()
    {
        Raise();
        _followUpStep = 0;
        _followUp.Interval = TimeSpan.FromMilliseconds(FollowUpDelaysMs[0]);
        _followUp.Start();
    }

    private void Raise()
    {
        if (_hwnd != IntPtr.Zero && IsVisible) Native.BringToTopNoActivate(_hwnd);
    }

    private void OnFollowUpTick(object? sender, EventArgs e)
    {
        Raise();
        _followUpStep++;
        if (_followUpStep >= FollowUpDelaysMs.Length) _followUp.Stop();
        else _followUp.Interval = TimeSpan.FromMilliseconds(FollowUpDelaysMs[_followUpStep]);
    }

    /// <summary>Safety net: if the foreground window is topmost and covers the popup, raise the popup again.</summary>
    private void CheckCovered()
    {
        if (_hwnd == IntPtr.Zero || !IsVisible) return;
        var cover = Native.CoveringForegroundTopmost(_hwnd);
        if (cover == IntPtr.Zero) return;
        Raise();
        _trace?.Invoke($"covered by class={Native.ClassName(cover)}; raised again");
    }

    public void CloseProgrammatically()
    {
        _closingAllowed = true;
        Close();
    }

    private void ShowNoActivate()
    {
        // Lets the popup's buttons and access keys get keyboard input inside the WinForms message loop.
        System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(this);
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        // Move the still-hidden window onto the target monitor first, so it's laid out at that monitor's DPI.
        var area = _screen.WorkingArea;
        Native.MoveNoActivate(_hwnd, area.Left + area.Width / 3, area.Top + area.Height / 3);
        Native.BringToTopNoActivate(_hwnd);
        Show(); // ShowActivated=false => SW_SHOWNA
        Center();
        Native.BringToTopNoActivate(_hwnd, show: true);
        _refresh.Start();
        _watchdog.Start();
        StartReassert();
    }

    /// <summary>
    /// Centres the window in the monitor's work area (physical pixels) and caps its height at 60 % of it. Once the
    /// user has dragged the popup, it stays where they put it and is only pulled back inside the work area.
    /// </summary>
    private void Center()
    {
        if (_hwnd == IntPtr.Zero) return;
        var area = _movedByUser ? Forms.Screen.FromHandle(_hwnd).WorkingArea : _screen.WorkingArea;
        var maxHeight = area.Height * 0.6 / VisualTreeHelper.GetDpi(this).DpiScaleY;
        if (Math.Abs(MaxHeight - maxHeight) > 1) MaxHeight = maxHeight;
        Native.GetWindowRect(_hwnd, out var r);
        if (_movedByUser)
        {
            var x = Math.Clamp(r.Left, area.Left, Math.Max(area.Left, area.Right - r.Width));
            var y = Math.Clamp(r.Top, area.Top, Math.Max(area.Top, area.Bottom - r.Height));
            if (x != r.Left || y != r.Top) Native.MoveNoActivate(_hwnd, x, y);
            return;
        }
        Native.MoveNoActivate(_hwnd,
            area.Left + Math.Max(0, (area.Width - r.Width) / 2),
            area.Top + Math.Max(0, (area.Height - r.Height) / 2));
    }

    /// <summary>The header works like a title bar: drag it to move the popup.</summary>
    private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed || e.OriginalSource is DependencyObject source && IsInButton(source)) return;
        Native.GetWindowRect(_hwnd, out var before);
        DragMove(); // returns when the mouse button is released
        Native.GetWindowRect(_hwnd, out var after);
        if (after.Left == before.Left && after.Top == before.Top) return;
        _movedByUser = true;
        Center(); // keep it inside the work area
    }

    private static bool IsInButton(DependencyObject element)
    {
        for (var e = element; e is not null; e = e is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(e) : LogicalTreeHelper.GetParent(e))
        {
            if (e is ButtonBase) return true;
        }
        return false;
    }

    private void StartReassert()
    {
        if (!_compatibilityMode) return;
        _reassertStep = 0;
        _reassert.Interval = TimeSpan.FromMilliseconds(ReassertDelaysMs[0]);
        _reassert.Start();
    }

    private void OnReassertTick(object? sender, EventArgs e)
    {
        Raise();
        _reassertStep++;
        if (_reassertStep >= ReassertDelaysMs.Length) _reassert.Stop();
        else _reassert.Interval = TimeSpan.FromMilliseconds(ReassertDelaysMs[_reassertStep]);
    }

    // ---- Actions --------------------------------------------------------------------------------

    private static AlertRow? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as AlertRow;

    // The service updates the alerts from inside these calls, so run them after the click has finished.
    private void Snooze(AlertRow row, int minutes) => Dispatcher.BeginInvoke(() => _snooze(row.Key, minutes));

    private void OnDone(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) Dispatcher.BeginInvoke(() => _done(row.Key));
    }

    private void OnSnoozeChip(object sender, RoutedEventArgs e)
    {
        if (_model.Selected is { } row && sender is Button { Tag: int minutes }) Snooze(row, minutes);
    }

    private void OnSnoozeMore(object sender, RoutedEventArgs e)
    {
        var row = RowOf(sender) ?? _model.Selected;
        if (row is not null && sender is Button button) ShowSnoozeMenu(button, $"Snooze \"{row.Title}\" for", m => Snooze(row, m));
    }

    private void OnSnoozeAll(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
            ShowSnoozeMenu(button, "Snooze all for", m =>
            {
                foreach (var row in _model.Rows.ToList()) Snooze(row, m);
            });
    }

    private void ShowSnoozeMenu(Button anchor, string heading, Action<int> chosen)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        menu.Items.Add(new MenuItem { Header = heading, IsEnabled = false });
        foreach (var minutes in _presets)
        {
            var item = new MenuItem { Header = AlertText.MenuLabel(minutes) };
            item.Click += (_, _) => chosen(minutes);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void OnOpenRow(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) _model.Select(row);
    }

    private void OnShowAll(object sender, RoutedEventArgs e) => _model.ShowAll();

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_closingAllowed)
        {
            e.Cancel = true;
            HintText.Text = "This window stays until each reminder is snoozed or done.";
            HintText.FontWeight = FontWeights.SemiBold;
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _refresh.Stop();
        _reassert.Stop();
        _followUp.Stop();
        _watchdog.Stop();
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        base.OnClosed(e);
    }

    // ---- Colours --------------------------------------------------------------------------------

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast)) ApplyColors();
    }

    /// <summary>The yellow design, or system colours when high contrast is on.</summary>
    private void ApplyColors()
    {
        static SolidColorBrush B(uint rgb) => new(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        var hc = SystemParameters.HighContrast;
        Resources["FrameBrush"] = hc ? SystemColors.WindowBrush : B(0xFFD600);
        Resources["CardBrush"] = hc ? SystemColors.WindowBrush : B(0xFFFAE6);
        Resources["CardBorderBrush"] = hc ? SystemColors.WindowTextBrush : B(0xFFFAE6);
        Resources["InkBrush"] = hc ? SystemColors.WindowTextBrush : B(0x412402);
        Resources["MutedBrush"] = hc ? SystemColors.WindowTextBrush : B(0x633806);
        Resources["TitleBrush"] = hc ? SystemColors.WindowTextBrush : B(0x2C2C2C);
        Resources["NoteBrush"] = hc ? SystemColors.WindowTextBrush : B(0x444444);
        Resources["LateBrush"] = hc ? SystemColors.WindowTextBrush : B(0xA32D2D);
        Resources["ChipBrush"] = hc ? SystemColors.ControlBrush : B(0xFAC775);
        Resources["ChipBorderBrush"] = hc ? SystemColors.ControlTextBrush : B(0xEF9F27);
        Resources["ChipHoverBrush"] = hc ? SystemColors.HighlightBrush : B(0xF5B550);
        Resources["ChipPressedBrush"] = hc ? SystemColors.HighlightBrush : B(0xEF9F27);
        Resources["DoneBrush"] = hc ? SystemColors.HighlightBrush : B(0x27500A);
        Resources["DoneHoverBrush"] = hc ? SystemColors.HighlightBrush : B(0x173404);
        Resources["OnDoneBrush"] = hc ? SystemColors.HighlightTextBrush : Brushes.White;
    }

    internal sealed record ChipItem(int Minutes, string Label, string AccessibleName);
}
