using DeskReminder.Core;
using DeskReminder.Infrastructure;
using static DeskReminder.Tests.Zones;

namespace DeskReminder.Tests;

public sealed class JsonStateRepositoryTests : IDisposable
{
    private static readonly DateTimeOffset Now = EasternAt(2026, 12, 15, 10, 0, -5);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DeskReminderTests", Guid.NewGuid().ToString("N"));
    private readonly ManualClock _clock = new(Now, Eastern);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private JsonStateRepository NewRepo() => new(_dir, _clock);

    private static StateDocument SampleState(string title = "Stretch")
    {
        var clock = new ManualClock(Now, Eastern);
        var engine = new ReminderEngine(new StateDocument(), clock);
        engine.Add(Drafts.Daily(11, 0, title));
        engine.Add(new ReminderDraft("Call back", "Ask about the invoice", new OneTimeSchedule(Now.AddMinutes(5))));
        engine.Add(Drafts.Weekly(DayOfWeek.Friday, 16, 0));
        clock.Advance(TimeSpan.FromHours(1));
        var occ = engine.Reconcile().NewlyPending;
        engine.Snooze(occ[0].Key, TimeSpan.FromMinutes(10));
        engine.Settings = engine.Settings with { MonitorMode = MonitorMode.All, CompatibilityMode = true };
        return engine.Snapshot();
    }

    [Fact]
    public void Empty_directory_creates_new_state()
    {
        var result = NewRepo().Load();
        Assert.Equal(LoadStatus.Created, result.Status);
        Assert.Empty(result.Document.Reminders);
    }

    [Fact]
    public void Appearance_settings_round_trip_and_default_when_missing()
    {
        var repo = NewRepo();
        repo.Load();
        var state = SampleState();
        repo.Save(state with { Settings = state.Settings with { Theme = ThemePreference.Dark, Accent = AccentPreference.Amber } });

        var loaded = NewRepo().Load().Document.Settings;
        Assert.Equal(ThemePreference.Dark, loaded.Theme);
        Assert.Equal(AccentPreference.Amber, loaded.Accent);

        // Files saved before these settings existed get the defaults: match Windows, Windows accent.
        var defaults = new AppSettings();
        Assert.Equal(ThemePreference.System, defaults.Theme);
        Assert.Equal(AccentPreference.Windows, defaults.Accent);
    }
    [Fact]
    public void Save_and_load_round_trip()
    {
        var state = SampleState();
        var repo = NewRepo();
        repo.Load();
        repo.Save(state);

        var result = NewRepo().Load();
        Assert.Equal(LoadStatus.Loaded, result.Status);
        Assert.Equal(state.Reminders, result.Document.Reminders);
        Assert.Equal(state.Occurrences, result.Document.Occurrences);
        Assert.Equal(state.Settings.MonitorMode, result.Document.Settings.MonitorMode);
        Assert.Equal(state.Settings.SnoozePresetsMinutes, result.Document.Settings.SnoozePresetsMinutes);
    }

    [Fact]
    public void Json_uses_readable_enums_discriminator_and_iso_timestamps()
    {
        var json = JsonStateRepository.Serialize(SampleState());
        Assert.Contains("\"schemaVersion\": 1", json, StringComparison.Ordinal);
        Assert.Contains("\"type\": \"recurring\"", json, StringComparison.Ordinal);
        Assert.Contains("\"kind\": \"daily\"", json, StringComparison.Ordinal);
        Assert.Contains("\"state\": \"snoozed\"", json, StringComparison.Ordinal);
        Assert.Contains("2026-12-15T15:00:00+00:00", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Second_save_keeps_previous_state_as_backup()
    {
        var repo = NewRepo();
        repo.Load();
        repo.Save(SampleState("First"));
        repo.Save(SampleState("Second"));

        Assert.True(File.Exists(repo.BackupPath));
        var backup = JsonStateRepository.Deserialize(File.ReadAllText(repo.BackupPath))!;
        Assert.Contains(backup.Reminders, r => r.Title == "First");
        Assert.False(File.Exists(repo.StatePath + ".tmp"));
    }

    [Fact]
    public void Corrupt_primary_recovers_from_backup_and_preserves_corrupt_file()
    {
        var repo = NewRepo();
        repo.Load();
        repo.Save(SampleState("First"));
        repo.Save(SampleState("Second"));
        File.WriteAllText(repo.StatePath, "{ not json");

        var recovering = NewRepo();
        var result = recovering.Load();
        Assert.Equal(LoadStatus.RecoveredFromBackup, result.Status);
        Assert.Contains(result.Document.Reminders, r => r.Title == "First");
        Assert.NotNull(result.Message);
        var preserved = Assert.Single(Directory.GetFiles(_dir, "state.corrupt-*.json"));
        Assert.Equal("{ not json", File.ReadAllText(preserved));

        // Saving after recovery must not overwrite the good backup with anything bad.
        recovering.Save(result.Document);
        Assert.Equal(LoadStatus.Loaded, NewRepo().Load().Status);
        Assert.Contains(JsonStateRepository.Deserialize(File.ReadAllText(repo.BackupPath))!.Reminders, r => r.Title == "First");
    }

    [Fact]
    public void Structurally_invalid_primary_is_treated_as_corrupt()
    {
        var repo = NewRepo();
        repo.Load();
        repo.Save(SampleState("First"));
        repo.Save(SampleState("Second"));
        var tooLong = SampleState() with { Reminders = [SampleState().Reminders[0] with { Title = new string('x', 201) }], Occurrences = [] };
        File.WriteAllText(repo.StatePath, JsonStateRepository.Serialize(tooLong));

        Assert.Equal(LoadStatus.RecoveredFromBackup, NewRepo().Load().Status);
    }

    [Fact]
    public void Both_files_invalid_fails_preserves_files_and_blocks_saving()
    {
        var repo = NewRepo();
        repo.Load();
        repo.Save(SampleState("First"));
        repo.Save(SampleState("Second"));
        File.WriteAllText(repo.StatePath, "garbage-primary");
        File.WriteAllText(repo.BackupPath, "{\"schemaVersion\": 99}");

        var failing = NewRepo();
        var result = failing.Load();
        Assert.Equal(LoadStatus.Failed, result.Status);
        Assert.Contains(_dir, result.Message, StringComparison.Ordinal);
        Assert.True(failing.IsSaveBlocked);
        Assert.Throws<InvalidOperationException>(() => failing.Save(new StateDocument()));
        Assert.Equal("garbage-primary", File.ReadAllText(repo.StatePath));
        Assert.Equal("{\"schemaVersion\": 99}", File.ReadAllText(repo.BackupPath));
    }

    [Fact]
    public void Unknown_enum_value_is_invalid()
    {
        var repo = NewRepo();
        repo.Load();
        repo.Save(SampleState());
        File.WriteAllText(repo.StatePath, File.ReadAllText(repo.StatePath).Replace("\"daily\"", "\"hourly\"", StringComparison.Ordinal));

        // No backup yet (only one save), so this is a hard failure rather than a silent reset.
        Assert.Equal(LoadStatus.Failed, NewRepo().Load().Status);
    }

    [Fact]
    public void Failed_save_leaves_existing_state_intact()
    {
        var repo = NewRepo();
        repo.Load();
        repo.Save(SampleState("Kept"));
        var before = File.ReadAllText(repo.StatePath);

        Directory.CreateDirectory(repo.StatePath + ".tmp"); // the temp file cannot be created
        var ex = Assert.ThrowsAny<Exception>(() => repo.Save(SampleState("Lost")));
        Assert.True(ex is IOException or UnauthorizedAccessException, $"Unexpected {ex.GetType()}");
        Directory.Delete(repo.StatePath + ".tmp");

        Assert.Equal(before, File.ReadAllText(repo.StatePath));
    }

    [Fact]
    public void Invalid_state_is_never_written()
    {
        var repo = NewRepo();
        repo.Load();
        var bad = new StateDocument { SchemaVersion = 2 };
        Assert.Throws<InvalidDataException>(() => repo.Save(bad));
        Assert.False(File.Exists(repo.StatePath));
    }

    [Fact]
    public void File_with_utf8_byte_order_mark_loads()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, JsonStateRepository.StateFileName);
        File.WriteAllText(path, JsonStateRepository.Serialize(SampleState("Bom")), new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        Assert.Equal(0xEF, File.ReadAllBytes(path)[0]);

        var result = NewRepo().Load();
        Assert.Equal(LoadStatus.Loaded, result.Status);
        Assert.Contains(result.Document.Reminders, r => r.Title == "Bom");
    }

    [Fact]
    public void Missing_primary_with_valid_backup_recovers()
    {
        var repo = NewRepo();
        repo.Load();
        repo.Save(SampleState("First"));
        repo.Save(SampleState("Second"));
        File.Delete(repo.StatePath);

        var result = NewRepo().Load();
        Assert.Equal(LoadStatus.RecoveredFromBackup, result.Status);
        Assert.Contains(result.Document.Reminders, r => r.Title == "First");
    }
}
