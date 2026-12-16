using DeskReminder.Core;
using DeskReminder.Infrastructure;
using static DeskReminder.Tests.Zones;

namespace DeskReminder.Tests;

/// <summary>Integration tests: service + engine + real JSON files, with a fake UI sink.</summary>
public sealed class ReminderServiceTests : IDisposable
{
    private static readonly DateTimeOffset Start = EasternAt(2026, 12, 15, 10, 0, -5);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DeskReminderTests", Guid.NewGuid().ToString("N"));
    private readonly ManualClock _clock = new(Start, Eastern);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private sealed class FakeSink(string stateFile) : IAlertSink
    {
        public List<IReadOnlyList<AlertItem>> Shown { get; } = [];
        public List<string> FileAtShow { get; } = [];
        public List<string> Problems { get; } = [];
        public IReadOnlyList<AlertItem> Current => Shown.Count == 0 ? [] : Shown[^1];

        public void ShowAlerts(IReadOnlyList<AlertItem> alerts)
        {
            Shown.Add(alerts);
            FileAtShow.Add(File.Exists(stateFile) ? File.ReadAllText(stateFile) : "");
        }

        public void ReportProblem(string message) => Problems.Add(message);
    }

    private (ReminderService Service, FakeSink Sink) NewService()
    {
        var repo = new JsonStateRepository(_dir, _clock);
        var sink = new FakeSink(repo.StatePath);
        var service = new ReminderService(repo, _clock, sink);
        Assert.NotEqual(LoadStatus.Failed, service.Start().Status);
        return (service, sink);
    }

    [Fact]
    public void Pending_state_is_saved_before_the_popup_is_shown()
    {
        var (service, sink) = NewService();
        service.Add(Drafts.OneTime(Start.AddMinutes(1), "Stretch"));
        _clock.Advance(TimeSpan.FromMinutes(1));
        service.Tick();

        var item = Assert.Single(sink.Current);
        Assert.Equal("Stretch", item.Title);
        Assert.False(item.Overdue);
        Assert.Contains(item.Key, sink.FileAtShow[^1], StringComparison.Ordinal);
        Assert.Contains("\"state\": \"pending\"", sink.FileAtShow[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void Done_is_saved_before_the_popup_is_removed()
    {
        var (service, sink) = NewService();
        service.Add(Drafts.OneTime(Start.AddMinutes(1)));
        _clock.Advance(TimeSpan.FromMinutes(1));
        service.Tick();
        var key = Assert.Single(sink.Current).Key;

        service.Acknowledge(key);
        Assert.Empty(sink.Current);
        Assert.Contains("\"state\": \"acknowledged\"", sink.FileAtShow[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void Due_reminder_appears_within_one_tick()
    {
        var (service, sink) = NewService();
        service.Add(Drafts.OneTime(Start.AddSeconds(90)));
        _clock.Advance(TimeSpan.FromSeconds(89));
        service.Tick();
        Assert.Empty(sink.Current);
        _clock.Advance(TimeSpan.FromSeconds(1));
        service.Tick();
        Assert.Single(sink.Current);
    }

    [Fact]
    public void Several_alerts_are_shown_together_in_due_order()
    {
        var (service, sink) = NewService();
        service.Add(Drafts.OneTime(Start.AddMinutes(2), "Second"));
        service.Add(Drafts.OneTime(Start.AddMinutes(1), "First"));
        _clock.Advance(TimeSpan.FromMinutes(3));
        service.Tick();
        Assert.Equal(["First", "Second"], sink.Current.Select(i => i.Title));
    }

    [Fact]
    public void Locked_session_defers_popups_until_unlock()
    {
        var (service, sink) = NewService();
        service.Add(Drafts.OneTime(Start.AddMinutes(1)));
        service.OnSessionLocked();
        _clock.Advance(TimeSpan.FromMinutes(10));
        service.Tick();
        Assert.Empty(sink.Current);

        service.OnSessionUnlocked();
        var item = Assert.Single(sink.Current);
        Assert.True(item.Overdue);
    }

    [Fact]
    public void Restart_restores_overdue_and_snoozed_alerts()
    {
        var (first, firstSink) = NewService();
        first.Add(Drafts.OneTime(Start.AddMinutes(1), "Overdue"));
        first.Add(Drafts.OneTime(Start.AddMinutes(2), "Snoozed"));
        _clock.Advance(TimeSpan.FromMinutes(2));
        first.Tick();
        first.Snooze(firstSink.Current.Single(i => i.Title == "Snoozed").Key, TimeSpan.FromMinutes(10));
        // App closes without acknowledging "Overdue"; host is off for a while.
        _clock.Advance(TimeSpan.FromMinutes(5));

        var (second, secondSink) = NewService();
        var restored = Assert.Single(secondSink.Current);
        Assert.Equal("Overdue", restored.Title);
        Assert.True(restored.Overdue);

        _clock.Advance(TimeSpan.FromMinutes(5));
        second.Tick();
        Assert.Contains(secondSink.Current, i => i.Title == "Snoozed");
    }

    [Fact]
    public void Resume_after_sleep_coalesces_missed_recurring_instances()
    {
        var (service, sink) = NewService();
        service.Add(Drafts.Daily(9, 0));
        _clock.UtcNow = EasternAt(2026, 12, 18, 9, 30, -5);
        service.OnResume();
        var item = Assert.Single(sink.Current);
        Assert.Equal(2, item.MissedCount);
        Assert.Equal(EasternAt(2026, 12, 18, 9, 0, -5), item.ScheduledUtc);
    }

    [Fact]
    public void Save_failure_is_reported_and_alert_is_still_shown()
    {
        var (service, sink) = NewService();
        service.Add(Drafts.OneTime(Start.AddMinutes(1)));
        Directory.CreateDirectory(Path.Combine(_dir, JsonStateRepository.StateFileName + ".tmp"));
        _clock.Advance(TimeSpan.FromMinutes(1));
        service.Tick();

        Assert.Single(sink.Current);
        Assert.Contains(sink.Problems, p => p.Contains("couldn't save", StringComparison.Ordinal));
    }

    [Fact]
    public void Unreadable_state_stops_startup_without_overwriting()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, JsonStateRepository.StateFileName), "not json");
        var repo = new JsonStateRepository(_dir, _clock);
        var service = new ReminderService(repo, _clock, new FakeSink(repo.StatePath));

        var result = service.Start();
        Assert.Equal(LoadStatus.Failed, result.Status);
        Assert.False(service.IsReady);
        service.Tick(); // harmless
        Assert.Equal("not json", File.ReadAllText(repo.StatePath));
    }

    [Fact]
    public void Recovery_from_backup_is_saved_as_the_new_primary()
    {
        var (first, _) = NewService();
        first.Add(Drafts.Daily(9, 0, "Kept"));
        first.Add(Drafts.Daily(10, 0, "Second save"));
        File.WriteAllText(Path.Combine(_dir, JsonStateRepository.StateFileName), "{ broken");

        var repo = new JsonStateRepository(_dir, _clock);
        var service = new ReminderService(repo, _clock, new FakeSink(repo.StatePath));
        Assert.Equal(LoadStatus.RecoveredFromBackup, service.Start().Status);
        Assert.Contains(service.Upcoming(), u => u.Reminder.Title == "Kept");
        Assert.Equal(LoadStatus.Loaded, new JsonStateRepository(_dir, _clock).Load().Status);
    }

    [Fact]
    public void Test_popup_appears_after_delay_and_is_not_saved()
    {
        var (service, sink) = NewService();
        service.ScheduleTestAlert(TimeSpan.FromSeconds(15));
        _clock.Advance(TimeSpan.FromSeconds(14));
        service.Tick();
        Assert.Empty(sink.Current);

        _clock.Advance(TimeSpan.FromSeconds(1));
        service.Tick();
        var item = Assert.Single(sink.Current);
        Assert.True(item.IsTest);
        Assert.DoesNotContain(item.Key, File.Exists(Path.Combine(_dir, "state.json")) ? File.ReadAllText(Path.Combine(_dir, "state.json")) : "", StringComparison.Ordinal);

        service.Snooze(item.Key, TimeSpan.FromMinutes(5));
        Assert.Empty(sink.Current);
        _clock.Advance(TimeSpan.FromMinutes(5));
        service.Tick();
        service.Acknowledge(Assert.Single(sink.Current).Key);
        Assert.Empty(sink.Current);
    }

    [Fact]
    public void Clock_moving_back_does_not_replay_and_state_changed_fires()
    {
        var (service, sink) = NewService();
        var changes = 0;
        service.StateChanged += (_, _) => changes++;
        service.Add(Drafts.OneTime(Start.AddMinutes(1)));
        Assert.Equal(1, changes);

        _clock.Advance(TimeSpan.FromMinutes(1));
        service.Tick();
        service.Acknowledge(Assert.Single(sink.Current).Key);

        _clock.UtcNow = Start; // clock moved back
        service.OnTimeChanged();
        _clock.Advance(TimeSpan.FromMinutes(2));
        service.Tick();
        Assert.Empty(sink.Current);
    }

    [Fact]
    public void Confirmation_errors_leave_state_unchanged()
    {
        var (service, sink) = NewService();
        var r = service.Add(Drafts.OneTime(Start.AddMinutes(1)));
        _clock.Advance(TimeSpan.FromMinutes(1));
        service.Tick();

        Assert.Throws<ConfirmationRequiredException>(() => service.Delete(r.Id));
        Assert.Single(sink.Current);
        service.Delete(r.Id, confirmCancelActive: true);
        Assert.Empty(sink.Current);
    }
}
