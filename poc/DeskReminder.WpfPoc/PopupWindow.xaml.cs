using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DeskReminder.WpfPoc;

/// <summary>
/// The redesigned popup: shown without activation and made topmost without taking focus. Closing it does not
/// dismiss anything; each reminder must be snoozed or done. Probes and logs its own visibility for the Citrix tests.
/// </summary>
internal sealed partial class PopupWindow : Window
{
    private static readonly int[] ProbeOffsetsMs = [250, 1000, 2000, 5000, 15000, 30000, 60000];
    private static readonly int[] ReassertOffsetsMs = [250, 1000, 2000];
    private const int PeriodicProbeMs = 60000;

    private static readonly (string Label, Func<DateTime, DateTime> Until)[] MoreChoices =
    [
        ("5 minutes", n => n.AddMinutes(5)),
        ("15 minutes", n => n.AddMinutes(15)),
        ("30 minutes", n => n.AddMinutes(30)),
        ("1 hour", n => n.AddHours(1)),
        ("2 hours", n => n.AddHours(2)),
        ("4 hours", n => n.AddHours(4)),
        ("Tomorrow at 9:00 AM", n => n.Date.AddDays(1).AddHours(9)),
    ];

    private readonly PopupModel _model = new();
    private readonly int _testId;
    private readonly DateTimeOffset _scheduledUtc;
    private readonly PopupOptions _options;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly Stopwatch _sinceShown = new();
    private Forms.Screen _screen;
    private IntPtr _hwnd;
    private int _nextProbe;
    private int _nextReassert;
    private long _nextPeriodicMs = ProbeOffsetsMs[^1] + PeriodicProbeMs;
    private bool _closingAllowed;

    public PopupWindow(int testId, DateTimeOffset scheduledUtc, PopupOptions options, Forms.Screen screen, IReadOnlyList<AlertItem> items)
    {
        _testId = testId;
        _scheduledUtc = scheduledUtc;
        _options = options;
        _screen = screen;
        ApplyColors();
        InitializeComponent();
        ConfigureFrame();
        _model.Add(items);
        _model.Refresh(DateTimeOffset.UtcNow);
        DataContext = _model;
        UpdateHint();

        SourceInitialized += (_, _) => OnSourceInitialized();
        SizeChanged += (_, _) => Center();
        DpiChanged += OnDpiChanged;
        Activated += (_, _) => Diag.Log($"Popup #{_testId} activated (user clicked or focus moved to popup)");
        Deactivated += (_, _) => Diag.Log($"Popup #{_testId} deactivated; foreground now {Diag.Describe(Native.GetForegroundWindow())}");
        _timer.Tick += (_, _) => OnTimerTick();
        _refresh.Tick += (_, _) => _model.Refresh(DateTimeOffset.UtcNow);
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
    }

    public event Action<PopupWindow>? Finished;

    public string MonitorName => _screen.DeviceName;

    public PopupOptions Options => _options;

    /// <summary>Puts the popup back above other topmost windows without activating it, then checks it is visible.</summary>
    public void ReassertTopmost(string reason)
    {
        if (_hwnd == IntPtr.Zero) return;
        var ok = Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        Diag.Log($"Popup #{_testId} re-asserted topmost after {reason}: {(ok ? "ok" : "FAILED")}");
        var check = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        check.Tick += (_, _) => { check.Stop(); Probe("300 ms after re-assert"); };
        check.Start();
    }

    /// <summary>Creates the window on the target monitor, makes it topmost without activation, then shows it.</summary>
    public void ShowNoActivate()
    {
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        // Move the still-hidden window onto the target monitor first so it is laid out at that monitor's DPI.
        var area = _screen.WorkingArea;
        Native.SetWindowPos(_hwnd, IntPtr.Zero, area.Left + area.Width / 3, area.Top + area.Height / 3, 0, 0,
            Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        if (_options.Topmost == TopmostMethod.WpfTopmostProperty)
        {
            Topmost = true;
        }
        else
        {
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }
        Show(); // ShowActivated=false => SW_SHOWNA
        Center();
        _sinceShown.Start();
        _timer.Start();
        _refresh.Start();
    }

    public void Reposition(string reason)
    {
        var previous = _screen.DeviceName;
        _screen = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == previous) ?? Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens[0];
        Center();
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        Diag.Log($"Popup #{_testId} repositioned after {reason}: {previous} -> {_screen.DeviceName} at {Rect()}");
        Probe($"after {reason}");
    }

    public void CloseForExit()
    {
        _closingAllowed = true;
        Close();
    }

    /// <summary>Applies the frame and owner options; must run before the window handle exists.</summary>
    private void ConfigureFrame()
    {
        if (_options.Frame == FrameKind.HiddenCaption)
        {
            // Keep WS_CAPTION like the WinForms popup, but let the content cover the whole window.
            WindowStyle = WindowStyle.SingleBorderWindow;
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
            {
                CaptionHeight = 0,
                ResizeBorderThickness = new Thickness(0),
                GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                UseAeroCaptionButtons = false,
            });
        }
        else
        {
            WindowStyle = WindowStyle.None;
        }
        // ShowInTaskbar=false is what makes WPF create its hidden owner window.
        ShowInTaskbar = _options.Owner == OwnerKind.NoOwnerToolWindow; // WS_EX_TOOLWINDOW (added below) keeps it off the taskbar
    }

    private void OnSourceInitialized()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        Native.RoundCorners(hwnd);
        if (_options.Owner == OwnerKind.NoOwnerToolWindow) Native.AddExStyle(hwnd, Native.WS_EX_TOOLWINDOW);
        if (_options.NoActivateStyle) Native.AddExStyle(hwnd, Native.WS_EX_NOACTIVATE);
    }

    private void OnDpiChanged(object sender, DpiChangedEventArgs e)
    {
        Diag.Log($"Popup #{_testId} [{MonitorName}] DPI changed {e.OldDpi.PixelsPerInchX} -> {e.NewDpi.PixelsPerInchX}");
        Dispatcher.BeginInvoke(Center, DispatcherPriority.Loaded);
    }

    /// <summary>Centres the window in the monitor's work area (physical pixels) and caps its height at 60 % of it.</summary>
    private void Center()
    {
        if (_hwnd == IntPtr.Zero) return;
        var area = _screen.WorkingArea;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
        var maxHeight = area.Height * 0.6 / scale;
        if (Math.Abs(MaxHeight - maxHeight) > 1) MaxHeight = maxHeight;
        Native.GetWindowRect(_hwnd, out var r);
        Native.SetWindowPos(_hwnd, IntPtr.Zero,
            area.Left + Math.Max(0, (area.Width - r.Width) / 2),
            area.Top + Math.Max(0, (area.Height - r.Height) / 2), 0, 0,
            Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    private string Rect()
    {
        Native.GetWindowRect(_hwnd, out var r);
        return r.ToString();
    }

    private static AlertItem? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as AlertItem;

    private void OnDone(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) Resolve(item, "DONE");
        e.Handled = true;
    }

    private void OnSnooze(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item && sender is Button { Tag: string minutes })
            Resolve(item, $"SNOOZED {minutes} min (until {DateTime.Now.AddMinutes(int.Parse(minutes, System.Globalization.CultureInfo.InvariantCulture)):t})");
        e.Handled = true;
    }

    private void OnSnoozeMore(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item && sender is Button button)
            ShowSnoozeMenu(button, until => Resolve(item, $"SNOOZED until {until:g}"));
        e.Handled = true;
    }

    private void OnSnoozeAll(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
            ShowSnoozeMenu(button, until =>
            {
                foreach (var item in _model.Items.ToList()) Resolve(item, $"SNOOZED (all) until {until:g}");
            });
    }

    private void ShowSnoozeMenu(Button anchor, Action<DateTime> chosen)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        menu.Items.Add(new MenuItem { Header = "Snooze until…", IsEnabled = false });
        foreach (var (label, until) in MoreChoices)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => chosen(until(DateTime.Now));
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void OnRowClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            _model.Select(item);
            Diag.Log($"Popup #{_testId} opened row '{item.Id}'");
        }
    }

    private void OnShowAll(object sender, RoutedEventArgs e) => _model.ShowAll();

    private void Resolve(AlertItem item, string what)
    {
        Diag.Log($"Popup #{_testId} reminder {item.Id} {what}, {(DateTimeOffset.UtcNow - _scheduledUtc).TotalSeconds:F1} s after due; foreground {Diag.Describe(Native.GetForegroundWindow())}");
        _model.Remove(item);
        UpdateHint();
        if (_model.Items.Count == 0)
        {
            _closingAllowed = true;
            Close();
        }
    }

    private void UpdateHint() =>
        Hint.Text = _model.HasSeveral
            ? "Click a row to open it. Stays until each reminder is snoozed or done."
            : "Stays until each reminder is snoozed or done.";

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_closingAllowed)
        {
            e.Cancel = true;
            Hint.Text = "This window stays until each reminder is snoozed or done.";
            Hint.FontWeight = FontWeights.SemiBold;
            Diag.Log($"Popup #{_testId} close request blocked ({_model.Items.Count} open)");
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _refresh.Stop();
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        base.OnClosed(e);
        Diag.Log($"Popup #{_testId} closed");
        Finished?.Invoke(this);
    }

    private void OnTimerTick()
    {
        var ms = _sinceShown.ElapsedMilliseconds;
        while (_options.CompatibilityMode && _nextReassert < ReassertOffsetsMs.Length && ms >= ReassertOffsetsMs[_nextReassert])
        {
            var ok = Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            Diag.Log($"Popup #{_testId} compat reassert topmost at {ReassertOffsetsMs[_nextReassert]} ms: {(ok ? "ok" : "FAILED")}");
            _nextReassert++;
        }
        if (_nextProbe < ProbeOffsetsMs.Length)
        {
            if (ms >= ProbeOffsetsMs[_nextProbe])
            {
                Probe($"{ProbeOffsetsMs[_nextProbe] / 1000.0:0.##} s");
                _nextProbe++;
                if (_nextProbe >= 3) _timer.Interval = TimeSpan.FromMilliseconds(500);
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
        if (_hwnd == IntPtr.Zero) return;
        Native.GetWindowRect(_hwnd, out var b);
        const int inset = 16;
        Native.POINT[] points =
        [
            new(b.Left + b.Width / 2, b.Top + b.Height / 2),
            new(b.Left + inset, b.Top + inset),
            new(b.Right - inset, b.Top + inset),
            new(b.Left + inset, b.Bottom - inset),
            new(b.Right - inset, b.Bottom - inset),
        ];
        var roots = points.Select(p => Native.GetAncestor(Native.WindowFromPoint(p), Native.GA_ROOT)).ToList();
        var visible = roots.Count(h => h == _hwnd);
        var coveredBy = roots.FirstOrDefault(h => h != _hwnd);
        var fg = Native.GetForegroundWindow();
        var verdict = visible == points.Length ? "VISIBLE" : visible == 0 ? "OBSCURED" : "PARTLY OBSCURED";
        Diag.Log($"Popup #{_testId} [{MonitorName}] probe {label}: {verdict} {visible}/{points.Length} topmost={Native.IsTopmost(_hwnd)} " +
                 $"foreground={(fg == _hwnd ? "THIS POPUP" : Diag.Describe(fg))}" +
                 (visible < points.Length ? $" coveredBy={Diag.Describe(coveredBy)}" : ""));
    }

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
}
