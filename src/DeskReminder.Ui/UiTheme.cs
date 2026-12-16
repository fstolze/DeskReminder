using System.Windows;
using DeskReminder.Core;

namespace DeskReminder.Ui;

/// <summary>
/// Applies Settings > Appearance to the Fluent-themed windows: light, dark or matching Windows, with the Windows
/// accent colour or DeskReminder's amber. Open windows update as soon as the settings change. The alert popup
/// keeps its own colours.
/// </summary>
public static class UiTheme
{
    // Loaded on first use: "pack://" only parses once WPF has registered the scheme (there's no WPF Application).
    private static ResourceDictionary AmberBrushes
    {
        get
        {
            if (field is not null) return field;
            _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
            return field = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/DeskReminder.Ui;component/AmberAccent.xaml", UriKind.Absolute),
            };
        }
    }
    public static ThemePreference Theme { get; private set; } = ThemePreference.System;
    public static AccentPreference Accent { get; private set; } = AccentPreference.Windows;

    private static event EventHandler? Changed;

    /// <summary>Sets the appearance; open windows follow.</summary>
    public static void Set(ThemePreference theme, AccentPreference accent)
    {
        if (theme == Theme && accent == Accent) return;
        Theme = theme;
        Accent = accent;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Applies the appearance to a window now and whenever it changes, until the window closes.</summary>
    public static void Attach(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        Apply(window);
        EventHandler handler = (_, _) => Apply(window);
        Changed += handler;
        window.Closed += (_, _) => Changed -= handler;
    }

    private static void Apply(Window window)
    {
#pragma warning disable WPF0001 // Fluent theme (light/dark) is still marked experimental.
        window.ThemeMode = Theme switch
        {
            ThemePreference.Light => ThemeMode.Light,
            ThemePreference.Dark => ThemeMode.Dark,
            _ => ThemeMode.System,
        };
#pragma warning restore WPF0001
        // The amber brushes go on the window's content, which overrides the theme's window-level brushes.
        // Changing the window's own resources after ThemeMode is set makes WPF drop its Fluent dictionaries
        // (seen in .NET 10), and the window falls back to the classic look.
        if (window.Content is not FrameworkElement content) return;
        var amber = AmberBrushes;
        foreach (var key in amber.Keys)
        {
            if (Accent == AccentPreference.Amber) content.Resources[key] = amber[key];
            else content.Resources.Remove(key);
        }
    }
}
