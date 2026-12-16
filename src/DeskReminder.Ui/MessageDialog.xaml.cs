using System.Windows;
using System.Windows.Interop;

namespace DeskReminder.Ui;

/// <summary>What a message is about; sets its icon.</summary>
public enum MessageKind { Information, Question, Warning, Error }

/// <summary>
/// DeskReminder's message box, in the Fluent style of its other windows. Buttons say what they do ("Delete",
/// "Keep running") rather than Yes and No.
/// </summary>
public sealed partial class MessageDialog : Window
{
    private bool _primary;

    /// <summary>The app's icon for dialogs; set once at startup.</summary>
    public static System.Windows.Media.ImageSource? AppIcon { get; set; }

    private MessageDialog(MessageKind kind, string heading, string body, string primary, string? secondary, bool secondaryIsDefault)
    {
#pragma warning disable WPF0001 // Fluent theme (light/dark following Windows) is still marked experimental.
        ThemeMode = ThemeMode.System;
#pragma warning restore WPF0001
        InitializeComponent();
        if (AppIcon is not null) Icon = AppIcon;
        Heading.Text = heading;
        Body.Text = body;
        Body.Visibility = string.IsNullOrEmpty(body) ? Visibility.Collapsed : Visibility.Visible;
        (KindIcon.Text, var brush) = kind switch
        {
            MessageKind.Question => ("", "Amber"),
            MessageKind.Warning => ("", "Amber"),
            MessageKind.Error => ("", "SystemFillColorCriticalBrush"),
            _ => ("", "TextFillColorSecondaryBrush"),
        };
        KindIcon.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, brush);

        PrimaryButton.Content = primary;
        if (secondary is null)
        {
            SecondaryButton.Visibility = Visibility.Collapsed;
            PrimaryButton.IsCancel = true;
        }
        else
        {
            SecondaryButton.Content = secondary;
            SecondaryButton.IsCancel = true;
        }
        // The default button gets Enter and the accent colour; for risky actions that's the safe choice.
        var defaultButton = secondary is not null && secondaryIsDefault ? SecondaryButton : PrimaryButton;
        defaultButton.IsDefault = true;
        defaultButton.SetResourceReference(StyleProperty, "AccentButtonStyle");
        Loaded += (_, _) => defaultButton.Focus();
    }

    /// <summary>Shows a message and returns true if the primary button was chosen.</summary>
    /// <param name="owner">Window handle that owns the dialog, or zero to centre it on the screen.</param>
    /// <param name="secondary">Second button (also Esc and the close button), or null for a single button.</param>
    /// <param name="secondaryIsDefault">Make the second button the default, for risky primary actions.</param>
    public static bool Show(IntPtr owner, MessageKind kind, string heading, string body, string primary = "OK",
        string? secondary = null, bool secondaryIsDefault = false)
    {
        var dialog = new MessageDialog(kind, heading, body, primary, secondary, secondaryIsDefault);
        if (owner != IntPtr.Zero) new WindowInteropHelper(dialog).Owner = owner;
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.ShowInTaskbar = true;
            dialog.Topmost = true; // not owned by anything: don't let it open behind other apps
        }
        dialog.ShowDialog();
        return dialog._primary;
    }

    /// <summary>Shows a message owned by a WPF window.</summary>
    public static bool Show(Window owner, MessageKind kind, string heading, string body, string primary = "OK",
        string? secondary = null, bool secondaryIsDefault = false) =>
        Show(owner is null ? IntPtr.Zero : new WindowInteropHelper(owner).Handle, kind, heading, body, primary, secondary, secondaryIsDefault);

    private void OnPrimary(object sender, RoutedEventArgs e)
    {
        _primary = true;
        DialogResult = true;
    }

    private void OnSecondary(object sender, RoutedEventArgs e) => DialogResult = false;
}
