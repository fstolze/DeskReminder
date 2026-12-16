using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using DeskReminder.Core;
using DeskReminder.Infrastructure;

namespace DeskReminder.Ui;

/// <summary>Popup placement, Start with Windows (with its real status), diagnostics and the test popup.</summary>
public sealed partial class SettingsWindow : Window
{
    private static readonly (MonitorMode Mode, string Label)[] Modes =
    [
        (MonitorMode.Active, "The monitor I'm working on (active window)"),
        (MonitorMode.Primary, "The primary monitor"),
        (MonitorMode.All, "All monitors"),
    ];

    private static readonly (ThemePreference Theme, string Label)[] Themes =
    [
        (ThemePreference.System, "Match Windows"),
        (ThemePreference.Light, "Light"),
        (ThemePreference.Dark, "Dark"),
    ];

    private static readonly (AccentPreference Accent, string Label)[] Accents =
    [
        (AccentPreference.Windows, "Windows accent color"),
        (AccentPreference.Amber, "DeskReminder amber"),
    ];

    private readonly ReminderService _service;
    private readonly IReminderActions _actions;
    private readonly Func<AppSettings, IntPtr, bool> _save;
    private readonly StartupRegistration _startup = new();
    private readonly string _exePath;
    private readonly bool _startupAvailable;

    /// <param name="startupAvailable">False for a copy started with --data-dir, which must not register itself.</param>
    /// <param name="save">Saves the settings; gets this window's handle to own any message box. False keeps it open.</param>
    public SettingsWindow(ReminderService service, IReminderActions actions, System.Drawing.Icon icon, string dataDirectory,
        string exePath, bool startupAvailable, Func<AppSettings, IntPtr, bool> save)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(icon);
        _service = service;
        _actions = actions;
        _save = save;
        _exePath = exePath;
        _startupAvailable = startupAvailable;
        InitializeComponent();
        UiTheme.Attach(this);
        Icon = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());

        var settings = service.Settings;
        ModeBox.ItemsSource = Modes.Select(m => m.Label).ToList();
        ModeBox.SelectedIndex = Math.Max(0, Array.FindIndex(Modes, m => m.Mode == settings.MonitorMode));
        CompatBox.IsChecked = settings.CompatibilityMode;
        ThemeBox.ItemsSource = Themes.Select(t => t.Label).ToList();
        ThemeBox.SelectedIndex = Math.Max(0, Array.FindIndex(Themes, t => t.Theme == settings.Theme));
        AccentBox.ItemsSource = Accents.Select(a => a.Label).ToList();
        AccentBox.SelectedIndex = Math.Max(0, Array.FindIndex(Accents, a => a.Accent == settings.Accent));
        DiagnosticsBox.IsChecked = settings.DiagnosticsEnabled;
        SnoozeText.Text = $"Snooze options: {string.Join(", ", settings.SnoozePresetsMinutes.Select(AlertText.MenuLabel))}";
        DataPath.Text = $"Data: {dataDirectory}";
        DataPath.ToolTip = dataDirectory;
        ShowStartupStatus();
    }

    /// <summary>Shows the window modally, owned by <paramref name="owner"/> (a window handle, or zero for none).</summary>
    public bool? ShowDialog(IntPtr owner)
    {
        if (owner != IntPtr.Zero) new WindowInteropHelper(this).Owner = owner;
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return ShowDialog();
    }

    private void ShowStartupStatus()
    {
        if (!_startupAvailable)
        {
            StartupBox.IsEnabled = false;
            StartupStatusText.Text = "Not available for a copy started with a separate data folder (--data-dir).";
            return;
        }
        var status = _startup.GetStatus(_exePath);
        StartupBox.IsChecked = status == StartupStatus.Enabled;
        StartupStatusText.Text = status switch
        {
            StartupStatus.Enabled => "Status: on.",
            StartupStatus.NotRegistered => "Status: off.",
            StartupStatus.DisabledByUser => "Status: off. It's turned off in Task Manager > Startup apps; ticking the box here turns it back on.",
            StartupStatus.OtherLocation => $"Status: off for this copy. Windows starts another copy: {_startup.RegisteredCommand}. Ticking the box switches it to this copy.",
            _ => "",
        };
    }

    private void OnTest(object sender, RoutedEventArgs e) => _actions.ScheduleTestPopup();

    private void OnOpenLogs(object sender, RoutedEventArgs e) => _actions.OpenLogFolder();

    private void OnOpenData(object sender, RoutedEventArgs e) => _actions.OpenDataFolder();

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (_startupAvailable)
        {
            var wanted = StartupBox.IsChecked == true;
            var current = _startup.GetStatus(_exePath);
            try
            {
                if (wanted && current != StartupStatus.Enabled) _startup.Enable(_exePath, clearUserDisable: true);
                else if (!wanted && current is StartupStatus.Enabled or StartupStatus.DisabledByUser) _startup.Disable();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                MessageDialog.Show(this, MessageKind.Warning, "Start with Windows couldn't be changed", ex.Message);
                ShowStartupStatus();
                return;
            }
        }

        var result = _service.Settings with
        {
            MonitorMode = Modes[Math.Max(0, ModeBox.SelectedIndex)].Mode,
            CompatibilityMode = CompatBox.IsChecked == true,
            DiagnosticsEnabled = DiagnosticsBox.IsChecked == true,
            Theme = Themes[Math.Max(0, ThemeBox.SelectedIndex)].Theme,
            Accent = Accents[Math.Max(0, AccentBox.SelectedIndex)].Accent,
            StartupEnabled = _startupAvailable ? _startup.GetStatus(_exePath) == StartupStatus.Enabled : _service.Settings.StartupEnabled,
        };
        if (_save(result, new WindowInteropHelper(this).Handle)) DialogResult = true;
    }
}
