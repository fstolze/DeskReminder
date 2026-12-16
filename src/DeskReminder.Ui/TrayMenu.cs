using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

namespace DeskReminder.Ui;

/// <summary>One entry of the tray menu; a null header is a separator.</summary>
public sealed record TrayMenuItem(string? Header, Action? Click = null, bool IsDefault = false, string? Glyph = null)
{
    public static TrayMenuItem Separator { get; } = new(Header: null);
}

/// <summary>
/// The tray icon's right-click menu, in the Fluent style of the other windows. The tray icon itself stays a
/// WinForms NotifyIcon (WPF has none); this shows a WPF ContextMenu at the mouse pointer instead of its
/// ContextMenuStrip. The menu takes its theme from a hidden, off-screen host window.
/// </summary>
public sealed class TrayMenu
{
    private readonly IReadOnlyList<TrayMenuItem> _items;
    private Window? _host;
    private ContextMenu? _menu;

    public TrayMenu(IReadOnlyList<TrayMenuItem> items) => _items = items;

    /// <summary>Opens the menu at the mouse pointer.</summary>
    public void ShowAtCursor()
    {
        EnsureHost();
        if (_menu!.IsOpen) _menu.IsOpen = false;
        // The menu must belong to the foreground window, or it won't close when the user clicks elsewhere
        // and won't get the keyboard (a known rule for tray menus).
        Native.SetForegroundWindow(new WindowInteropHelper(_host!).Handle);
        _menu.IsOpen = true;
    }

    public void Close()
    {
        if (_menu is not null) _menu.IsOpen = false;
        _host?.Close();
        _host = null;
    }

    private void EnsureHost()
    {
        if (_host is not null) return;
        _host = new Window
        {
            WindowStyle = WindowStyle.ToolWindow,
            ShowInTaskbar = false,
            ShowActivated = false,
            Width = 1,
            Height = 1,
            Left = -32000,
            Top = -32000,
            Title = "DeskReminder menu",
        };
#pragma warning disable WPF0001 // Fluent theme (light/dark following Windows) is still marked experimental.
        _host.ThemeMode = ThemeMode.System;
#pragma warning restore WPF0001
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack; // registers pack:// when there's no WPF Application
        _host.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/DeskReminder.Ui;component/Theme.xaml", UriKind.Absolute),
        });
        var anchor = new Border();
        _host.Content = anchor;
        // Arrow keys, Enter and Esc in the menu inside the WinForms message loop.
        System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(_host);
        _host.Show();

        _menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.MousePoint };
        foreach (var item in _items)
        {
            if (item.Header is null)
            {
                _menu.Items.Add(new Separator());
                continue;
            }
            var menuItem = new MenuItem { Header = item.Header, FontWeight = item.IsDefault ? FontWeights.SemiBold : FontWeights.Normal };
            if (item.Glyph is not null)
                menuItem.Icon = new TextBlock { Text = item.Glyph, FontFamily = (System.Windows.Media.FontFamily)_host.FindResource("Icons"), FontSize = 14 };
            var click = item.Click;
            if (click is not null) menuItem.Click += (_, _) => _host.Dispatcher.BeginInvoke(click);
            _menu.Items.Add(menuItem);
        }
        anchor.ContextMenu = _menu;
    }
}
