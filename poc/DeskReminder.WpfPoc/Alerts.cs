using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace DeskReminder.WpfPoc;

internal enum MonitorMode { Active, Primary, Cursor }

/// <summary>How the popup is made topmost. Win32 is what the WinForms app does; the WPF property is measured for comparison.</summary>
internal enum TopmostMethod { Win32NoActivate, WpfTopmostProperty }

/// <summary>Window frame. The WinForms popup has a real caption (WS_CAPTION); the first prototype had none.</summary>
internal enum FrameKind { HiddenCaption, NoCaption }

/// <summary>Owner window. WPF gives a ShowInTaskbar=false window a hidden owner; a tool window needs none.</summary>
internal enum OwnerKind { WpfHiddenOwner, NoOwnerToolWindow }

internal sealed record PopupOptions(MonitorMode Mode, TopmostMethod Topmost, FrameKind Frame, OwnerKind Owner,
    bool CompatibilityMode, bool NoActivateStyle, bool ReassertOnForeground);

internal abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}

/// <summary>One due reminder in the popup.</summary>
internal sealed class AlertItem(int id, string title, string? note, DateTimeOffset dueUtc, string? repeat) : Observable
{
    /// <summary>A reminder only counts as overdue once it has gone unanswered this long.</summary>
    public static readonly TimeSpan OverdueAfter = TimeSpan.FromMinutes(5);

    private string _status = "";
    private bool _overdue;

    public int Id { get; } = id;
    public string Title { get; } = title;
    public string? Note { get; } = note;
    public bool HasNote => !string.IsNullOrWhiteSpace(Note);
    public DateTimeOffset DueUtc { get; } = dueUtc;
    public string? Repeat { get; } = repeat;
    public bool IsRepeating => Repeat is not null;

    public string Status { get => _status; private set => Set(ref _status, value); }

    /// <summary>The status without the time, for the compact rows.</summary>
    public string ShortStatus => Overdue ? Status.Split(" · ")[0] + " · " + Ago(DateTimeOffset.UtcNow - DueUtc) : Status.Split(" · ")[0];

    public bool Overdue { get => _overdue; private set => Set(ref _overdue, value); }

    public void Refresh(DateTimeOffset nowUtc)
    {
        var late = nowUtc - DueUtc;
        Overdue = late >= OverdueAfter;
        var when = Repeat ?? DueUtc.ToLocalTime().ToString("t");
        Status = Overdue ? $"Overdue · {Ago(late)}"
            : late < TimeSpan.FromMinutes(1) ? $"Due now · {when}"
            : $"Due {(int)late.TotalMinutes} min ago · {when}";
        Raise(nameof(ShortStatus));
    }

    private static string Ago(TimeSpan late) =>
        late.TotalHours >= 1 ? $"{(int)late.TotalHours} h {late.Minutes} min ago" : $"{(int)late.TotalMinutes} min ago";
}

/// <summary>State of one popup: the expanded reminder plus the compact rows.</summary>
internal sealed class PopupModel : Observable
{
    public const int CompactRowsBeforeMore = 4;

    private AlertItem? _selected;
    private bool _showAll;

    public ObservableCollection<AlertItem> Items { get; } = [];
    public ObservableCollection<AlertItem> Others { get; } = [];

    public AlertItem? Selected { get => _selected; private set => Set(ref _selected, value); }

    public string HeaderText => Items.Count > 1 ? $"DeskReminder · {Items.Count} reminders" : "DeskReminder";
    public bool HasSeveral => Items.Count > 1;
    public int HiddenCount => Math.Max(0, Items.Count - 1 - Others.Count);
    public string MoreText => $"{HiddenCount} more";
    public bool HasHidden => HiddenCount > 0;

    public void Add(IEnumerable<AlertItem> items)
    {
        foreach (var i in items) Items.Add(i);
        Rebuild(keepSelection: false);
    }

    public void Remove(AlertItem item)
    {
        Items.Remove(item);
        Rebuild(keepSelection: item != Selected);
    }

    public void Select(AlertItem item)
    {
        Selected = item;
        Rebuild(keepSelection: true);
    }

    public void ShowAll()
    {
        _showAll = true;
        Rebuild(keepSelection: true);
    }

    public void Refresh(DateTimeOffset nowUtc)
    {
        foreach (var i in Items) i.Refresh(nowUtc);
    }

    /// <summary>Most urgent first: overdue (oldest first), then by due time.</summary>
    private IEnumerable<AlertItem> Ordered() => Items.OrderByDescending(i => i.Overdue).ThenBy(i => i.DueUtc);

    private void Rebuild(bool keepSelection)
    {
        if (!keepSelection || Selected is null || !Items.Contains(Selected)) Selected = Ordered().FirstOrDefault();
        Others.Clear();
        var rest = Ordered().Where(i => i != Selected);
        foreach (var i in _showAll ? rest : rest.Take(CompactRowsBeforeMore)) Others.Add(i);
        Raise(nameof(HeaderText));
        Raise(nameof(HasSeveral));
        Raise(nameof(HiddenCount));
        Raise(nameof(MoreText));
        Raise(nameof(HasHidden));
    }

    /// <summary>Test reminders; the first one is the scheduled test, the others have mixed ages.</summary>
    public static List<AlertItem> Samples(int count, DateTimeOffset dueUtc)
    {
        (string Title, string? Note, int MinutesAgo, string? Repeat)[] all =
        [
            ("Call the dentist", "Ask about moving Thursday's appointment.", 0, null),
            ("Send the invoice", null, 25, null),
            ("Stand-up call", "Teams link in the calendar invite.", 2, "Weekdays 9:15 AM"),
            ("Take medication", null, 0, "Every day 10:00 AM"),
            ("Review pull request from the platform team before the release branch is cut", null, 12, null),
            ("Water the plants", null, 0, "Sat, Sun 8:00 AM"),
            ("Book train tickets", "Return on Sunday evening, window seat if possible.", 4, null),
            ("Back up the laptop", "Plug in the external drive first.\nThen run the backup app and wait for it to finish.\nCheck the log for errors.\nEject the drive before unplugging.\nPut the drive back in the drawer.", 0, null),
        ];
        var id = 1;
        return all.Take(Math.Clamp(count, 1, all.Length))
            .Select(a => new AlertItem(id++, a.Title, a.Note, dueUtc.AddMinutes(-a.MinutesAgo), a.Repeat))
            .ToList();
    }
}
