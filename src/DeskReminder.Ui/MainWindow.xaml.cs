using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskReminder.Infrastructure;

namespace DeskReminder.Ui;

/// <summary>
/// The reminder list (spec FR-03): reminders grouped by when they're next due. Closing or minimizing hides it to
/// the tray. Shown from the WinForms tray app; editing, settings and confirmations are still WinForms dialogs.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly ReminderService _service;
    private readonly IReminderActions _actions;
    private readonly ReminderListModel _model = new();
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(30) };
    private bool _closingAllowed;

    public MainWindow(ReminderService service, IReminderActions actions, System.Drawing.Icon icon, string dataDirectory)
    {
        ArgumentNullException.ThrowIfNull(icon);
        _service = service;
        _actions = actions;
#pragma warning disable WPF0001 // Fluent theme (light/dark following Windows) is still marked experimental.
        ThemeMode = ThemeMode.System;
#pragma warning restore WPF0001
        InitializeComponent();
        Icon = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        DataPath.Text = $"Data: {dataDirectory}";
        DataPath.ToolTip = dataDirectory;
        DataContext = _model;

        _model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ReminderListModel.Search)) RefreshList();
        };
        _refresh.Tick += (_, _) => RefreshList();
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) HideToTray(); };
        InputBindings.Add(new KeyBinding(new RelayCommand(() => _actions.NewReminder(Handle)), Key.N, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new RelayCommand(() => SearchBox.Focus()), Key.F, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new RelayCommand(() => _actions.ShowSettings(Handle)), Key.OemComma, ModifierKeys.Control));

        // Lets text boxes and access keys get keyboard input inside the WinForms message loop.
        System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(this);
        RefreshList();
    }

    private IntPtr Handle => new WindowInteropHelper(this).EnsureHandle();

    private Guid? SelectedId => (List.SelectedItem as ReminderRow)?.Id;

    public void ShowAndActivate()
    {
        RefreshList();
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (Native.GetForegroundWindow() != Handle)
        {
            // Windows refused the activation (no foreground rights); at least bring the window above others.
            Topmost = true;
            Topmost = false;
        }
        _refresh.Start();
        if (List.SelectedItem is null && List.Items.Count > 0) List.SelectedIndex = 0;
        FocusSelected();
    }

    /// <summary>Rebuilds the list from the service, keeping the selection.</summary>
    public void RefreshList()
    {
        var selected = SelectedId;
        var hadFocus = List.IsKeyboardFocusWithin;
        _model.Update(_service.Upcoming(), _service.UtcNow, _service.LocalZone);
        NoMatchesText.Text = $"No reminders match “{_model.Search.Trim()}”.";
        if (selected is { } id)
        {
            List.SelectedItem = _model.Rows.FirstOrDefault(r => r.Id == id);
            if (hadFocus) FocusSelected();
        }
    }

    public void CloseForExit()
    {
        _closingAllowed = true;
        Close();
    }

    private void FocusSelected()
    {
        if (List.SelectedItem is null) return;
        List.ScrollIntoView(List.SelectedItem);
        Dispatcher.BeginInvoke(() =>
        {
            if (List.ItemContainerGenerator.ContainerFromItem(List.SelectedItem) is ListBoxItem item) item.Focus();
        }, DispatcherPriority.Loaded);
    }

    // ---- Actions --------------------------------------------------------------------------------

    private static ReminderRow? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as ReminderRow;

    private void OnNew(object sender, RoutedEventArgs e) => _actions.NewReminder(Handle);

    private void OnSettings(object sender, RoutedEventArgs e) => _actions.ShowSettings(Handle);

    private void OnEdit(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) _actions.EditReminder(row.Id, Handle);
    }

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) _actions.ToggleEnabled(row.Id, Handle);
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) _actions.DeleteReminder(row.Id, Handle);
    }

    private void OnRowMore(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || RowOf(sender) is not { } row) return;
        List.SelectedItem = row;
        if (List.ItemContainerGenerator.ContainerFromItem(row) is ListBoxItem { ContextMenu: { } menu })
        {
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.DataContext = row;
            menu.IsOpen = true;
        }
    }

    private void OnMore(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = MoreButton, Placement = PlacementMode.Bottom };
        var test = new MenuItem { Header = "_Test popup in 15 seconds" };
        test.Click += (_, _) => _actions.ScheduleTestPopup();
        var folder = new MenuItem { Header = "Open _data folder" };
        folder.Click += (_, _) => _actions.OpenDataFolder();
        menu.Items.Add(test);
        menu.Items.Add(folder);
        menu.IsOpen = true;
    }

    private void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as DependencyObject)?.FindAncestor<ListBoxItem>() is { DataContext: ReminderRow row })
            _actions.EditReminder(row.Id, Handle);
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (SelectedId is not { } id) return;
        if (e.Key == Key.Enter)
        {
            _actions.EditReminder(id, Handle);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            _actions.DeleteReminder(id, Handle);
            e.Handled = true;
        }
    }

    // ---- Window ---------------------------------------------------------------------------------

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_closingAllowed)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _refresh.Stop();
        base.OnClosed(e);
    }

    private void HideToTray()
    {
        _refresh.Stop();
        Hide();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
    }

    private sealed class RelayCommand(Action execute) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => execute();
    }
}

internal static class VisualTreeExtensions
{
    public static T? FindAncestor<T>(this DependencyObject start) where T : DependencyObject
    {
        for (var e = start; e is not null; e = e is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(e) : LogicalTreeHelper.GetParent(e))
        {
            if (e is T match) return match;
        }
        return null;
    }
}
