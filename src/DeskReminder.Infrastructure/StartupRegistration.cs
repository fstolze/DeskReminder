using System.Runtime.Versioning;
using Microsoft.Win32;

namespace DeskReminder.Infrastructure;

public enum StartupStatus
{
    /// <summary>No Run entry exists.</summary>
    NotRegistered,
    /// <summary>Registered for this executable and allowed to start.</summary>
    Enabled,
    /// <summary>Registered, but turned off by the user in Task Manager or Settings > Apps > Startup.</summary>
    DisabledByUser,
    /// <summary>Registered for a different path (for example, an older copy that was moved).</summary>
    OtherLocation,
}

/// <summary>
/// Current-user "Start with Windows" registration via HKCU\...\Run (spec FR-09). No administrator rights are
/// needed. Status reflects what Windows will actually do, including the user's Task Manager startup toggle.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class StartupRegistration
{
    public const string DefaultRunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    public const string DefaultValueName = "DeskReminder";
    public const string StartupArgument = "--tray";

    private readonly string _runKeyPath;
    private readonly string _approvedKeyPath;
    private readonly string _valueName;

    /// <param name="runKeyPath">HKCU-relative key; overridable for tests.</param>
    /// <param name="approvedKeyPath">HKCU-relative StartupApproved key; overridable for tests.</param>
    public StartupRegistration(
        string runKeyPath = DefaultRunKeyPath,
        string approvedKeyPath = DefaultApprovedKeyPath,
        string valueName = DefaultValueName)
    {
        _runKeyPath = runKeyPath;
        _approvedKeyPath = approvedKeyPath;
        _valueName = valueName;
    }

    public static string CommandFor(string executablePath) => $"\"{executablePath}\" {StartupArgument}";

    public string? RegisteredCommand
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(_runKeyPath);
            return key?.GetValue(_valueName) as string;
        }
    }

    public StartupStatus GetStatus(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        var command = RegisteredCommand;
        if (command is null) return StartupStatus.NotRegistered;
        if (!string.Equals(ExecutableFrom(command), Path.GetFullPath(executablePath), StringComparison.OrdinalIgnoreCase))
            return StartupStatus.OtherLocation;
        return IsApprovedByUser() ? StartupStatus.Enabled : StartupStatus.DisabledByUser;
    }

    /// <summary>
    /// Registers this executable. Clears a Task Manager "disabled" flag only when <paramref name="clearUserDisable"/>
    /// is true, because that toggle belongs to the user.
    /// </summary>
    public void Enable(string executablePath, bool clearUserDisable = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        using (var key = Registry.CurrentUser.CreateSubKey(_runKeyPath, writable: true))
        {
            key.SetValue(_valueName, CommandFor(Path.GetFullPath(executablePath)), RegistryValueKind.String);
        }
        if (clearUserDisable)
        {
            using var approved = Registry.CurrentUser.OpenSubKey(_approvedKeyPath, writable: true);
            approved?.DeleteValue(_valueName, throwOnMissingValue: false);
        }
    }

    public void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_runKeyPath, writable: true);
        key?.DeleteValue(_valueName, throwOnMissingValue: false);
    }

    /// <summary>
    /// Windows stores the Task Manager startup toggle as a 12-byte value whose first byte is even when enabled
    /// (0x02, 0x06) and odd when disabled (0x03). A missing value means enabled.
    /// </summary>
    private bool IsApprovedByUser()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_approvedKeyPath);
        return key?.GetValue(_valueName) is not byte[] { Length: > 0 } data || (data[0] & 1) == 0;
    }

    internal static string ExecutableFrom(string command)
    {
        var trimmed = command.Trim();
        string path;
        if (trimmed.StartsWith('"'))
        {
            var end = trimmed.IndexOf('"', 1);
            path = end > 0 ? trimmed[1..end] : trimmed.Trim('"');
        }
        else
        {
            var space = trimmed.IndexOf(' ', StringComparison.Ordinal);
            path = space > 0 ? trimmed[..space] : trimmed;
        }
        try { return Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return path; }
    }
}
