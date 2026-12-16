using System.Runtime.Versioning;
using DeskReminder.Infrastructure;
using Microsoft.Win32;

namespace DeskReminder.Tests;

/// <summary>Uses a throwaway HKCU test key, never the real Run key.</summary>
[SupportedOSPlatform("windows")]
public sealed class StartupRegistrationTests : IDisposable
{
    private readonly string _root = $@"Software\DeskReminderTests\{Guid.NewGuid():N}";
    private readonly StartupRegistration _startup;
    private readonly string _exe = Path.Combine(Path.GetTempPath(), "DeskReminder Test", "DeskReminder.exe");

    public StartupRegistrationTests()
    {
        _startup = new StartupRegistration($@"{_root}\Run", $@"{_root}\StartupApproved\Run", "DeskReminder");
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_root, throwOnMissingSubKey: false);
        using var parent = Registry.CurrentUser.OpenSubKey(@"Software\DeskReminderTests");
        if (parent is { SubKeyCount: 0, ValueCount: 0 })
        {
            parent.Close();
            Registry.CurrentUser.DeleteSubKey(@"Software\DeskReminderTests", throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void Not_registered_by_default()
    {
        Assert.Equal(StartupStatus.NotRegistered, _startup.GetStatus(_exe));
        Assert.Null(_startup.RegisteredCommand);
    }

    [Fact]
    public void Enable_registers_quoted_path_with_tray_argument_and_disable_removes_it()
    {
        _startup.Enable(_exe);
        Assert.Equal($"\"{_exe}\" --tray", _startup.RegisteredCommand);
        Assert.Equal(StartupStatus.Enabled, _startup.GetStatus(_exe));

        _startup.Disable();
        Assert.Equal(StartupStatus.NotRegistered, _startup.GetStatus(_exe));
        _startup.Disable(); // idempotent
    }

    [Fact]
    public void Registration_for_another_path_is_reported()
    {
        _startup.Enable(Path.Combine(Path.GetTempPath(), "old", "DeskReminder.exe"));
        Assert.Equal(StartupStatus.OtherLocation, _startup.GetStatus(_exe));
    }

    [Fact]
    public void Task_manager_disable_is_reported_and_only_cleared_on_request()
    {
        _startup.Enable(_exe);
        using (var approved = Registry.CurrentUser.CreateSubKey($@"{_root}\StartupApproved\Run"))
        {
            approved.SetValue("DeskReminder", new byte[] { 0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
        }
        Assert.Equal(StartupStatus.DisabledByUser, _startup.GetStatus(_exe));

        _startup.Enable(_exe);
        Assert.Equal(StartupStatus.DisabledByUser, _startup.GetStatus(_exe));

        _startup.Enable(_exe, clearUserDisable: true);
        Assert.Equal(StartupStatus.Enabled, _startup.GetStatus(_exe));
    }

    [Theory]
    [InlineData(@"""C:\Apps\Desk Reminder\DeskReminder.exe"" --tray", @"C:\Apps\Desk Reminder\DeskReminder.exe")]
    [InlineData(@"C:\Apps\DeskReminder.exe --tray", @"C:\Apps\DeskReminder.exe")]
    [InlineData(@"C:\Apps\DeskReminder.exe", @"C:\Apps\DeskReminder.exe")]
    public void Executable_is_parsed_from_command(string command, string expected)
    {
        Assert.Equal(expected, StartupRegistration.ExecutableFrom(command));
    }
}

public sealed class DiagnosticLogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DeskReminderTests", Guid.NewGuid().ToString("N"));
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 15, 15, 0, 0, TimeSpan.Zero));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Disabled_by_default_and_writes_nothing()
    {
        var log = new DiagnosticLog(_dir, _clock);
        log.Write("alert.shown", "key=abc");
        Assert.False(log.Enabled);
        Assert.Empty(log.Files());
    }

    [Fact]
    public void Enabled_writes_timestamped_lines()
    {
        var log = new DiagnosticLog(_dir, _clock) { Enabled = true };
        log.Write("app.start");
        log.Write("alert.shown", "key=abc delayMs=40");

        var file = Assert.Single(log.Files());
        Assert.EndsWith("diag-20261215-001.log", file, StringComparison.Ordinal);
        Assert.Equal(["2026-12-15T15:00:00.000Z app.start", "2026-12-15T15:00:00.000Z alert.shown key=abc delayMs=40"], File.ReadAllLines(file));
    }

    [Fact]
    public void Files_rotate_at_size_cap_and_old_files_are_pruned()
    {
        var log = new DiagnosticLog(_dir, _clock, maxFileBytes: 1024, maxFiles: 3) { Enabled = true };
        var details = new string('x', 200);
        for (var day = 0; day < 4; day++)
        {
            for (var i = 0; i < 12; i++) log.Write("tick", details); // ~2.8 KB per day: 3 files per day
            _clock.Advance(TimeSpan.FromDays(1));
        }

        var files = log.Files();
        Assert.Equal(3, files.Count);
        Assert.All(files, f => Assert.Contains("diag-20261218-", f, StringComparison.Ordinal)); // only the newest day survives
        Assert.All(files, f => Assert.True(new FileInfo(f).Length <= 1024));
    }
}
