using DeskReminder.Core;

namespace DeskReminder.Infrastructure;

/// <summary>One alert as the popup shows it.</summary>
/// <param name="Key">Occurrence key, or a "test:" key for a test popup.</param>
/// <param name="ScheduledUtc">The most recent scheduled instant (shown as "Due").</param>
/// <param name="MissedCount">Earlier instances coalesced into this alert.</param>
/// <param name="Overdue">Shown later than its scheduled time (after startup, resume or unlock).</param>
public sealed record AlertItem(
    string Key,
    Guid? ReminderId,
    string Title,
    string? Note,
    DateTimeOffset ScheduledUtc,
    int MissedCount,
    bool Overdue,
    bool IsTest);

/// <summary>Receives what the UI must display. Called on the service's (UI) thread.</summary>
public interface IAlertSink
{
    /// <summary>The complete set of alerts to display now, in due-time order. Empty means close all popups.</summary>
    void ShowAlerts(IReadOnlyList<AlertItem> alerts);

    /// <summary>A problem the user should know about (for example, a failed save).</summary>
    void ReportProblem(string message);
}

/// <summary>
/// The application's single serialized command/event loop (spec §4). Owns the engine and repository,
/// persists every change before it is shown, and reacts to lifecycle events. Not thread-safe: call every
/// member from the UI thread.
/// </summary>
public sealed class ReminderService
{
    public const string TestKeyPrefix = "test:";
    private static readonly TimeSpan PeriodicReconcile = TimeSpan.FromSeconds(60);

    private readonly JsonStateRepository _repository;
    private readonly TimeProvider _clock;
    private readonly IAlertSink _sink;
    private readonly DiagnosticLog? _diagnostics;
    private readonly List<(AlertItem Item, DateTimeOffset DueUtc)> _testAlerts = [];
    private ReminderEngine? _engine;
    private DateTimeOffset? _nextWakeUtc;
    private DateTimeOffset _lastReconcileUtc = DateTimeOffset.MinValue;
    private string _lastPublished = "";
    private int _testCounter;

    public ReminderService(JsonStateRepository repository, TimeProvider clock, IAlertSink sink, DiagnosticLog? diagnostics = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        _diagnostics = diagnostics;
    }

    /// <summary>Raised after any change to reminders, alerts or settings, so lists can refresh.</summary>
    public event EventHandler? StateChanged;

    public bool IsReady => _engine is not null;

    /// <summary>False while the session is locked: no new popups are created until unlock.</summary>
    public bool IsInteractive { get; private set; } = true;

    public ReminderEngine Engine => _engine ?? throw new InvalidOperationException("The service has not started.");

    public AppSettings Settings => Engine.Settings;

    public TimeZoneInfo LocalZone => _clock.LocalTimeZone;

    public DateTimeOffset UtcNow => _clock.GetUtcNow();

    /// <summary>
    /// Loads state. On <see cref="LoadStatus.Failed"/> the service stays not ready and the caller must show
    /// the message and stop; nothing is overwritten.
    /// </summary>
    public LoadResult Start()
    {
        var result = _repository.Load();
        if (result.Status == LoadStatus.Failed)
        {
            _diagnostics?.Write("state.load", $"status={result.Status}");
            return result;
        }

        _engine = new ReminderEngine(result.Document, _clock);
        if (_diagnostics is not null) _diagnostics.Enabled = _engine.Settings.DiagnosticsEnabled;
        _diagnostics?.Write("state.load", $"status={result.Status} reminders={_engine.Reminders.Count}");
        if (result.Status == LoadStatus.RecoveredFromBackup) Persist();
        Reconcile(force: true);
        return result;
    }

    /// <summary>Call about once a second. Cheap unless a deadline has passed.</summary>
    public void Tick()
    {
        if (_engine is null) return;
        var now = _clock.GetUtcNow();
        if (_nextWakeUtc <= now || now - _lastReconcileUtc >= PeriodicReconcile || now < _lastReconcileUtc)
        {
            Reconcile(force: false);
        }
        else
        {
            Publish(); // test alerts and the overdue label change with time alone
        }
    }

    // ---- Lifecycle ----------------------------------------------------------------------------

    public void OnSessionLocked()
    {
        IsInteractive = false;
        _diagnostics?.Write("session.lock");
    }

    public void OnSessionUnlocked()
    {
        IsInteractive = true;
        _diagnostics?.Write("session.unlock");
        Reconcile(force: true);
    }

    public void OnResume()
    {
        _diagnostics?.Write("power.resume");
        Reconcile(force: true);
    }

    public void OnTimeChanged()
    {
        _diagnostics?.Write("clock.changed");
        _engine?.OnTimeZoneDataChanged();
        Reconcile(force: true);
    }

    // ---- Commands -----------------------------------------------------------------------------

    public Reminder Add(ReminderDraft draft) => Mutate(e => e.Add(draft), "reminder.add");

    public Reminder Update(Guid id, ReminderDraft draft, bool confirmCancelActive = false) =>
        Mutate(e => e.Update(id, draft, confirmCancelActive), "reminder.update");

    public void SetEnabled(Guid id, bool enabled, bool confirmCancelActive = false) =>
        Mutate(e => { e.SetEnabled(id, enabled, confirmCancelActive); return 0; }, enabled ? "reminder.enable" : "reminder.disable");

    public void Delete(Guid id, bool confirmCancelActive = false) =>
        Mutate(e => { e.Delete(id, confirmCancelActive); return 0; }, "reminder.delete");

    public void UpdateSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Mutate(e => { e.Settings = settings; return 0; }, "settings.update");
        if (_diagnostics is not null) _diagnostics.Enabled = settings.DiagnosticsEnabled;
    }

    /// <summary>Snoozes one alert. The change is saved before the popup is updated (spec §3).</summary>
    public void Snooze(string key, TimeSpan duration)
    {
        if (TryHandleTest(key, duration)) return;
        if (Engine.Snooze(key, duration))
        {
            _diagnostics?.Write("alert.snooze", $"key={key} minutes={duration.TotalMinutes:0}");
            Persist();
            RecomputeWake();
        }
        Publish(force: true);
        RaiseChanged();
    }

    /// <summary>Completes one alert. Saved before the popup is updated; repeated calls are harmless.</summary>
    public void Acknowledge(string key)
    {
        if (TryHandleTest(key, null)) return;
        if (Engine.Acknowledge(key))
        {
            _diagnostics?.Write("alert.done", $"key={key}");
            Persist();
        }
        Publish(force: true);
        RaiseChanged();
    }

    /// <summary>Schedules an unsaved test popup (spec FR-09).</summary>
    public void ScheduleTestAlert(TimeSpan delay)
    {
        var due = _clock.GetUtcNow() + delay;
        var key = $"{TestKeyPrefix}{++_testCounter}";
        var item = new AlertItem(key, null, "Test reminder",
            "This is a test popup from DeskReminder. Check that it is visible and that your typing was not interrupted, then click Done.",
            due, 0, false, true);
        _testAlerts.Add((item, due));
        _diagnostics?.Write("test.scheduled", $"key={key} delayS={delay.TotalSeconds:0}");
    }

    public IReadOnlyList<UpcomingItem> Upcoming() => Engine.Upcoming();

    // ---- Internals ----------------------------------------------------------------------------

    private T Mutate<T>(Func<ReminderEngine, T> action, string diagnosticEvent)
    {
        var result = action(Engine);
        _diagnostics?.Write(diagnosticEvent);
        Persist();
        Reconcile(force: true);
        RaiseChanged();
        return result;
    }

    private void Reconcile(bool force)
    {
        if (_engine is null) return;
        var result = _engine.Reconcile();
        _lastReconcileUtc = _clock.GetUtcNow();
        // Delivery guarantee: persist new pending state before any popup shows it.
        if (result.Changed) Persist();
        foreach (var o in result.NewlyPending)
            _diagnostics?.Write("alert.pending", $"key={o.Key} missed={o.MissedCount} lateMs={(_lastReconcileUtc - o.LastScheduledUtc).TotalMilliseconds:0}");
        RecomputeWake();
        Publish(force);
        if (result.Changed) RaiseChanged();
    }

    private void Persist()
    {
        if (_engine is null) return;
        try
        {
            _repository.Save(_engine.Snapshot());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            // Alerts are still shown: losing a reminder is worse than a possible repeat after a crash.
            _diagnostics?.Write("state.save.failed", ex.GetType().Name);
            _sink.ReportProblem($"DeskReminder couldn't save your reminders: {ex.Message} Changes since the last save may be lost if DeskReminder closes.");
        }
    }

    private void RecomputeWake() => _nextWakeUtc = _engine?.NextWakeUtc();

    private bool TryHandleTest(string key, TimeSpan? snooze)
    {
        if (!key.StartsWith(TestKeyPrefix, StringComparison.Ordinal)) return false;
        var index = _testAlerts.FindIndex(t => t.Item.Key == key);
        if (index >= 0)
        {
            if (snooze is { } d)
            {
                var due = _clock.GetUtcNow() + d;
                _testAlerts[index] = (_testAlerts[index].Item with { ScheduledUtc = due }, due);
            }
            else
            {
                _testAlerts.RemoveAt(index);
            }
            _diagnostics?.Write(snooze is null ? "test.done" : "test.snooze", $"key={key}");
        }
        Publish(force: true);
        return true;
    }

    private void Publish(bool force = false)
    {
        if (_engine is null || !IsInteractive) return;
        var now = _clock.GetUtcNow();
        var items = new List<AlertItem>();
        foreach (var o in _engine.Occurrences)
        {
            if (o.State != OccurrenceState.Pending) continue;
            var reminder = _engine.Reminders.FirstOrDefault(r => r.Id == o.ReminderId);
            if (reminder is null) continue;
            items.Add(new AlertItem(o.Key, reminder.Id, reminder.Title, reminder.Note, o.LastScheduledUtc,
                o.MissedCount, ReminderEngine.IsOverdue(o, now), false));
        }
        items.AddRange(_testAlerts.Where(t => t.DueUtc <= now).Select(t => t.Item));
        items.Sort((a, b) => a.ScheduledUtc.CompareTo(b.ScheduledUtc));

        var signature = string.Join('|', items.Select(i => $"{i.Key}/{i.MissedCount}/{i.Overdue}/{i.Title}/{i.Note?.GetHashCode(StringComparison.Ordinal)}"));
        if (!force && signature == _lastPublished) return;
        var newKeys = items.Select(i => i.Key).Except(_lastPublished.Split('|').Select(s => s.Split('/')[0]));
        foreach (var key in newKeys) _diagnostics?.Write("alert.show", $"key={key}");
        _lastPublished = signature;
        _sink.ShowAlerts(items);
    }

    private void RaiseChanged() => StateChanged?.Invoke(this, EventArgs.Empty);
}
