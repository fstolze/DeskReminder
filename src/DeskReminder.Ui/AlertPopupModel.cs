using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using DeskReminder.Infrastructure;

namespace DeskReminder.Ui;

/// <summary>Texts shown in the popup; kept free of WPF so they can be unit tested.</summary>
internal static class AlertText
{
    /// <summary>The status line of the expanded card, e.g. "Due now · 10:30 AM" or "Overdue · 25 min ago".</summary>
    public static string Status(AlertItem item, DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        var late = nowUtc - item.ScheduledUtc;
        if (item.IsTest) return $"Test popup · due {When(item.ScheduledUtc, nowUtc, zone)}";
        if (item.Overdue) return $"Overdue · {Ago(late)}";
        return late < TimeSpan.FromMinutes(1)
            ? $"Due now · {When(item.ScheduledUtc, nowUtc, zone)}"
            : $"Due {(int)late.TotalMinutes} min ago · {When(item.ScheduledUtc, nowUtc, zone)}";
    }

    /// <summary>The status line of a compact row, without the due time.</summary>
    public static string ShortStatus(AlertItem item, DateTimeOffset nowUtc)
    {
        var late = nowUtc - item.ScheduledUtc;
        if (item.IsTest) return "Test popup";
        if (item.Overdue) return $"Overdue · {Ago(late)}";
        return late < TimeSpan.FromMinutes(1) ? "Due now" : $"Due {(int)late.TotalMinutes} min ago";
    }

    public static string? Missed(AlertItem item) => item.MissedCount switch
    {
        <= 0 => null,
        1 => "Also missed 1 earlier time",
        _ => $"Also missed {item.MissedCount} earlier times",
    };

    public static string Ago(TimeSpan late) =>
        late.TotalDays >= 2 ? $"{(int)late.TotalDays} days ago"
        : late.TotalDays >= 1 ? "1 day ago"
        : late.TotalHours >= 1 ? $"{(int)late.TotalHours} h {late.Minutes} min ago"
        : $"{Math.Max(0, (int)late.TotalMinutes)} min ago";

    /// <summary>Time today, or weekday and time for another day.</summary>
    public static string When(DateTimeOffset utc, DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(utc, zone);
        var today = TimeZoneInfo.ConvertTime(nowUtc, zone).Date;
        var culture = CultureInfo.CurrentCulture;
        return local.Date == today
            ? local.ToString("t", culture)
            : local.ToString("ddd ", culture) + local.ToString("t", culture);
    }

    /// <summary>Short label for a snooze chip: "5 min", "1 hour", "2 hours", "90 min".</summary>
    public static string ChipLabel(int minutes) =>
        minutes >= 60 && minutes % 60 == 0 ? (minutes == 60 ? "1 hour" : $"{minutes / 60} hours") : $"{minutes} min";

    /// <summary>Menu label for a snooze choice: "5 minutes", "1 hour", "2 hours".</summary>
    public static string MenuLabel(int minutes) =>
        minutes >= 60 && minutes % 60 == 0 ? (minutes == 60 ? "1 hour" : $"{minutes / 60} hours")
        : minutes == 1 ? "1 minute" : $"{minutes} minutes";

    /// <summary>
    /// The three snooze chips shown on the card: 5 min, 15 min and 1 hour when they are presets, topped up from
    /// the other presets; every preset is also in the More menu.
    /// </summary>
    public static IReadOnlyList<int> Chips(IReadOnlyList<int> presets)
    {
        int[] preferred = [5, 15, 60];
        var chips = preferred.Where(presets.Contains).ToList();
        foreach (var p in presets.Order())
        {
            if (chips.Count >= 3) break;
            if (!chips.Contains(p)) chips.Add(p);
        }
        return chips.Order().ToList();
    }
}

internal abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Raise(name);
    }
}

/// <summary>One alert in the popup.</summary>
internal sealed class AlertRow : Observable
{
    private AlertItem _item;
    private string _status = "";
    private string _shortStatus = "";

    public AlertRow(AlertItem item) => _item = item;

    public AlertItem Item
    {
        get => _item;
        set
        {
            _item = value;
            Raise(nameof(Title));
            Raise(nameof(Note));
            Raise(nameof(HasNote));
            Raise(nameof(Overdue));
            Raise(nameof(Missed));
            Raise(nameof(HasMissed));
        }
    }

    public string Key => _item.Key;
    public string Title => _item.Title;
    public string? Note => _item.Note?.ReplaceLineEndings();
    public bool HasNote => !string.IsNullOrWhiteSpace(_item.Note);
    public bool Overdue => _item.Overdue;
    public string? Missed => AlertText.Missed(_item);
    public bool HasMissed => Missed is not null;
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string ShortStatus { get => _shortStatus; private set => Set(ref _shortStatus, value); }

    public void Refresh(DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        Status = AlertText.Status(_item, nowUtc, zone);
        ShortStatus = AlertText.ShortStatus(_item, nowUtc);
    }
}

/// <summary>State of one popup: the expanded alert plus compact rows for the rest.</summary>
internal sealed class AlertPopupModel : Observable
{
    public const int CompactRowsBeforeMore = 4;

    private readonly List<AlertRow> _rows = [];
    private AlertRow? _selected;
    private bool _showAll;

    public ObservableCollection<AlertRow> Others { get; } = [];

    public AlertRow? Selected { get => _selected; private set => Set(ref _selected, value); }

    public IReadOnlyList<AlertRow> Rows => _rows;
    public int Count => _rows.Count;
    public bool HasSeveral => _rows.Count > 1;
    public string HeaderText => _rows.Count > 1 ? $"DeskReminder · {_rows.Count} reminders" : "DeskReminder";
    public int HiddenCount => Math.Max(0, _rows.Count - 1 - Others.Count);
    public string MoreText => $"{HiddenCount} more";
    public bool HasHidden => HiddenCount > 0;
    public string Hint => _rows.Count > 1
        ? "Click a row to open it. Stays until each reminder is snoozed or done."
        : "Stays until each reminder is snoozed or done.";

    /// <summary>Replaces the alerts (already in due-time order, so the most urgent is first), keeping the open one.</summary>
    public void SetItems(IReadOnlyList<AlertItem> items, DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        var byKey = _rows.ToDictionary(r => r.Key, StringComparer.Ordinal);
        _rows.Clear();
        foreach (var item in items)
        {
            if (byKey.TryGetValue(item.Key, out var row)) row.Item = item;
            else row = new AlertRow(item);
            row.Refresh(nowUtc, zone);
            _rows.Add(row);
        }
        Rebuild();
    }

    public void Select(AlertRow row)
    {
        Selected = row;
        Rebuild();
    }

    public void ShowAll()
    {
        _showAll = true;
        Rebuild();
    }

    public void Refresh(DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        foreach (var r in _rows) r.Refresh(nowUtc, zone);
    }

    private void Rebuild()
    {
        if (Selected is null || !_rows.Contains(Selected)) Selected = _rows.FirstOrDefault();
        var rest = _rows.Where(r => r != Selected).ToList();
        var shown = _showAll ? rest : rest.Take(CompactRowsBeforeMore).ToList();
        if (!Others.SequenceEqual(shown))
        {
            Others.Clear();
            foreach (var r in shown) Others.Add(r);
        }
        Raise(nameof(Count));
        Raise(nameof(HasSeveral));
        Raise(nameof(HeaderText));
        Raise(nameof(HiddenCount));
        Raise(nameof(MoreText));
        Raise(nameof(HasHidden));
        Raise(nameof(Hint));
    }
}
