using System.Diagnostics;
using DeskReminder.Core;
using DeskReminder.Infrastructure;
using Microsoft.Win32;

namespace DeskReminder.Windows;

/// <summary>
/// Owns the tray icon, the 1-second service loop, Windows lifecycle events and the windows. Everything runs
/// on the UI thread, which serializes all service calls (spec §4).
/// </summary>
internal sealed class TrayApplicationContext : ApplicationContext, IReminderActions
{
    private readonly Control _invoker = new();
    private readonly Icon _icon = AppIcon.Create();
    private readonly NotifyIcon _tray = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly DiagnosticLog _diagnostics;
    private readonly AlertPresenter _presenter;
    private readonly ReminderService _service;
    private readonly RegisteredWaitHandle? _activationWait;
    private MainWindow? _main;
    private SettingsWindow? _settings;
    private TrayMenu? _trayMenu;
    private bool _disposed;

    public TrayApplicationContext(AppOptions options, EventWaitHandle activate)
    {
        Options = options ?? throw new ArgumentNullException(nameof(options));
        _invoker.CreateControl();
        _ = _invoker.Handle; // marshal target for events raised on other threads

        _diagnostics = new DiagnosticLog(Path.Combine(options.DataDirectory, "logs"));
        MessageDialog.AppIcon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
            _icon.Handle, System.Windows.Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        _presenter = new AlertPresenter(ShowProblem, _diagnostics);
        var repository = new JsonStateRepository(options.DataDirectory);
        _service = new ReminderService(repository, TimeProvider.System, _presenter, _diagnostics);
        _presenter.Attach(_service);

        var load = _service.Start();
        _diagnostics.Write("app.start", $"version={Application.ProductVersion} isolated={options.IsolatedDataDirectory}");
        if (load.Status == LoadStatus.Failed)
        {
            if (MessageDialog.Show(IntPtr.Zero, MessageKind.Error, "DeskReminder can't start", load.Message ?? "",
                    "Open data folder", "Close"))
                OpenFolder(repository.Directory);
            return;
        }

        UiTheme.Set(_service.Settings.Theme, _service.Settings.Accent);
        _tray.Icon = _icon;
        _tray.Text = options.IsolatedDataDirectory ? "DeskReminder (separate data)" : "DeskReminder";
        _trayMenu = BuildTrayMenu();
        _tray.MouseUp += (_, e) => { if (e.Button == MouseButtons.Right) _trayMenu.ShowAtCursor(); };
        _tray.DoubleClick += (_, _) => ShowMain();
        _tray.Visible = true;

        _service.StateChanged += (_, _) => OnStateChanged();
        _timer.Tick += (_, _) => _service.Tick();
        _timer.Start();

        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.TimeChanged += OnTimeChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        _activationWait = ThreadPool.RegisterWaitForSingleObject(
            activate, (_, _) => Post(ShowMain), null, Timeout.Infinite, executeOnlyOnce: false);

        Started = true;
        UpdateTrayText();

        if (load.Status == LoadStatus.RecoveredFromBackup)
            MessageDialog.Show(IntPtr.Zero, MessageKind.Warning, "Reminders restored from the backup", load.Message ?? "");
        if (!options.StartHidden) ShowMain();
    }

    public bool Started { get; }

    public AppOptions Options { get; }

    // ---- Windows ------------------------------------------------------------------------------

    public void ShowMain()
    {
        _main ??= new MainWindow(_service, this, _icon, Options.DataDirectory);
        _main.ShowAndActivate();
    }

    // The WPF list window passes its handle; WinForms dialogs and message boxes are owned by it.
    void IReminderActions.NewReminder(IntPtr owner) => NewReminder(OwnerWindow.From(owner));
    void IReminderActions.EditReminder(Guid id, IntPtr owner) => EditReminder(id, OwnerWindow.From(owner));
    void IReminderActions.DeleteReminder(Guid id, IntPtr owner) => DeleteReminder(id, OwnerWindow.From(owner));
    void IReminderActions.ToggleEnabled(Guid id, IntPtr owner) => ToggleEnabled(id, OwnerWindow.From(owner));
    void IReminderActions.ShowSettings(IntPtr owner) => ShowSettings(OwnerWindow.From(owner));
    void IReminderActions.ScheduleTestPopup() => ScheduleTestPopup();
    void IReminderActions.OpenDataFolder() => OpenFolder(Options.DataDirectory);
    void IReminderActions.OpenLogFolder() => OpenFolder(_diagnostics.Directory);

    public void NewReminder(IWin32Window? owner) => EditReminder(null, owner);

    public void EditReminder(Guid? id, IWin32Window? owner)
    {
        var existing = id is { } value ? _service.Engine.Get(value) : null;
        // The editor stays open until saving succeeds; problems and confirmations are owned by the editor.
        var editor = new EditorWindow(_service, existing, _icon, (draft, editorHandle) =>
        {
            var editorWindow = OwnerWindow.From(editorHandle);
            return existing is null
                ? Try(editorWindow, () => _service.Add(draft))
                : TryWithConfirmation(editorWindow, confirm => _service.Update(existing.Id, draft, confirm),
                    "Cancel the alert?", "This reminder has an alert showing or snoozed. Saving the new schedule cancels that alert.",
                    "Save and cancel alert");
        });
        editor.ShowDialog(owner?.Handle ?? IntPtr.Zero);
    }

    public void DeleteReminder(Guid id, IWin32Window? owner)
    {
        var reminder = _service.Engine.Get(id);
        var active = _service.Engine.HasActiveOccurrence(id);
        var body = active
            ? "Its alert that is showing or snoozed will also be cancelled. This can't be undone."
            : "This can't be undone.";
        if (!MessageDialog.Show(owner?.Handle ?? IntPtr.Zero, MessageKind.Question, $"Delete \u201C{reminder.Title}\u201D?", body,
                "Delete", "Cancel", secondaryIsDefault: true)) return;
        Try(owner, () => _service.Delete(id, confirmCancelActive: true));
    }

    public void ToggleEnabled(Guid id, IWin32Window? owner)
    {
        var reminder = _service.Engine.Get(id);
        TryWithConfirmation(owner, confirm => _service.SetEnabled(id, !reminder.Enabled, confirm),
            $"Pause \u201C{reminder.Title}\u201D?", "It has an alert showing or snoozed. Pausing it cancels that alert.", "Pause");
    }

    public void ShowSettings(IWin32Window? owner)
    {
        if (_settings is not null)
        {
            _settings.Activate();
            return;
        }
        _settings = new SettingsWindow(_service, this, _icon, Options.DataDirectory,
            Environment.ProcessPath ?? Application.ExecutablePath, startupAvailable: !Options.IsolatedDataDirectory,
            (settings, settingsHandle) => Try(OwnerWindow.From(settingsHandle), () =>
            {
                _service.UpdateSettings(settings);
                UiTheme.Set(settings.Theme, settings.Accent);
            }));
        try
        {
            _settings.ShowDialog(owner?.Handle ?? IntPtr.Zero);
        }
        finally
        {
            _settings = null;
        }
    }

    public void ScheduleTestPopup() => ScheduleTestPopup(TimeSpan.FromSeconds(15));

    public void ScheduleTestPopup(TimeSpan delay)
    {
        _service.ScheduleTestAlert(delay);
        _tray.ShowBalloonTip(4000, "Test popup", $"A test popup will appear in {delay.TotalSeconds:0} seconds. Switch to your usual work now.", ToolTipIcon.Info);
    }

    public void Exit()
    {
        if (!MessageDialog.Show(IntPtr.Zero, MessageKind.Warning, "Exit DeskReminder?",
                "Reminders won't appear until you start DeskReminder again.", "Exit", "Keep running", secondaryIsDefault: true))
            return;
        _diagnostics.Write("app.exit");
        ExitThread();
    }

    public static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true })?.Dispose();
    }

    // ---- Helpers ------------------------------------------------------------------------------

    private TrayMenu BuildTrayMenu() => new(
    [
        new("Upcoming reminders", ShowMain, IsDefault: true, Glyph: "\uE8FD"),
        new("New reminder…", () => NewReminder(null), Glyph: "\uE710"),
        new("Settings…", () => ShowSettings(null), Glyph: "\uE713"),
        new("Test popup in 15 seconds", ScheduleTestPopup, Glyph: "\uE768"),
        TrayMenuItem.Separator,
        new("Exit", Exit, Glyph: "\uE7E8"),
    ]);

    private static bool Try(IWin32Window? owner, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (ReminderValidationException ex)
        {
            MessageDialog.Show(owner?.Handle ?? IntPtr.Zero, MessageKind.Warning, "Check the reminder", string.Join(Environment.NewLine, ex.Errors));
        }
        catch (KeyNotFoundException)
        {
            MessageDialog.Show(owner?.Handle ?? IntPtr.Zero, MessageKind.Information, "That reminder no longer exists", "It may have been deleted in the meantime.");
            return true;
        }
        return false;
    }

    private static bool TryWithConfirmation(IWin32Window? owner, Action<bool> action, string heading, string body, string confirm)
    {
        try
        {
            return Try(owner, () => action(false));
        }
        catch (ConfirmationRequiredException)
        {
            if (!MessageDialog.Show(owner?.Handle ?? IntPtr.Zero, MessageKind.Question, heading, body, confirm, "Cancel",
                    secondaryIsDefault: true)) return false;
            return Try(owner, () => action(true));
        }
    }

    private void ShowProblem(string message)
    {
        if (_tray.Visible) _tray.ShowBalloonTip(10000, "DeskReminder", message, ToolTipIcon.Error);
    }

    private void OnStateChanged()
    {
        UpdateTrayText();
        _main?.RefreshList();
    }

    private void UpdateTrayText()
    {
        if (!_service.IsReady) return;
        var next = _service.Upcoming().FirstOrDefault(u => u.NextUtc is not null);
        var text = next is null
            ? "DeskReminder - no upcoming reminders"
            : $"DeskReminder - next {Formatting.When(next.NextUtc!.Value, _service.LocalZone, _service.UtcNow)}";
        _tray.Text = text.Length > 63 ? text[..63] : text;
    }

    private void Post(Action action)
    {
        if (_disposed || !_invoker.IsHandleCreated) return;
        try { _invoker.BeginInvoke(action); }
        catch (InvalidOperationException) { } // shutting down
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e) => Post(() =>
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
                _service.OnSessionLocked();
                break;
            case SessionSwitchReason.SessionUnlock:
            case SessionSwitchReason.SessionLogon:
                _service.OnSessionUnlocked();
                break;
        }
    });

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) Post(_service.OnResume);
    }

    private void OnTimeChanged(object? sender, EventArgs e) => Post(_service.OnTimeChanged);

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Post(_presenter.OnDisplaysChanged);

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.TimeChanged -= OnTimeChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _activationWait?.Unregister(null);
            _timer.Dispose();
            _tray.Visible = false;
            _trayMenu?.Close();
            _tray.Dispose();
            _presenter.Dispose();
            _main?.CloseForExit();
            _invoker.Dispose();
            _icon.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>Wraps a window handle so WinForms dialogs can be owned by a WPF window.</summary>
internal sealed class OwnerWindow(IntPtr handle) : IWin32Window
{
    public IntPtr Handle { get; } = handle;

    public static IWin32Window? From(IntPtr handle) => handle == IntPtr.Zero ? null : new OwnerWindow(handle);
}