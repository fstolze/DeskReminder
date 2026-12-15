namespace DeskReminder.Poc;

internal enum MonitorMode { Active, Primary, Cursor, All }

internal sealed record PopupOptions(MonitorMode Mode, bool CompatibilityMode, bool NoActivateStyle);

internal sealed record AlertTarget(Screen Screen, string Rule);

/// <summary>One test alert occurrence, possibly mirrored on several monitors; Done on any copy closes all.</summary>
internal sealed class AlertGroup(int id, DateTimeOffset scheduledUtc, PopupOptions options)
{
    private readonly List<PopupForm> _popups = [];

    public int Id { get; } = id;
    public DateTimeOffset ScheduledUtc { get; } = scheduledUtc;
    public PopupOptions Options { get; } = options;
    public bool Acknowledged { get; private set; }

    public event Action<AlertGroup>? Completed;

    public static List<AlertTarget> ResolveTargets(MonitorMode mode)
    {
        switch (mode)
        {
            case MonitorMode.All:
                return Screen.AllScreens.Select(s => new AlertTarget(s, "all displays")).ToList();
            case MonitorMode.Primary:
                return [new AlertTarget(Screen.PrimaryScreen ?? Screen.AllScreens[0], "primary")];
            case MonitorMode.Cursor:
                return [new AlertTarget(Screen.FromPoint(Cursor.Position), "cursor")];
            default:
                var fg = Native.GetForegroundWindow();
                if (fg != IntPtr.Zero && !Native.BelongsToThisProcess(fg))
                    return [new AlertTarget(Screen.FromHandle(fg), $"active window {Diag.Describe(fg)}")];
                return [new AlertTarget(Screen.FromPoint(Cursor.Position), "fallback: cursor (no foreign foreground window)")];
        }
    }

    public void Show()
    {
        var shownUtc = DateTimeOffset.UtcNow;
        var lateMs = (shownUtc - ScheduledUtc).TotalMilliseconds;
        var fgBefore = Native.GetForegroundWindow();
        Diag.Log($"Alert #{Id} due (scheduled {ScheduledUtc.ToLocalTime():HH:mm:ss.fff}, +{lateMs:F0} ms) mode={Options.Mode} compat={Options.CompatibilityMode} noActivateStyle={Options.NoActivateStyle}");
        Diag.Log($"Alert #{Id} foreground before show: {Diag.Describe(fgBefore)}");
        Diag.LogCitrixProcesses();

        foreach (var target in ResolveTargets(Options.Mode))
        {
            var popup = new PopupForm(this, target, shownUtc);
            _popups.Add(popup);
            popup.Show(); // ShowWithoutActivation => SW_SHOWNOACTIVATE
            Native.SetWindowPos(popup.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
            Diag.Log($"Alert #{Id} shown on {target.Screen.DeviceName} via {target.Rule} at {Diag.Fmt(popup.Bounds)}, display +{(DateTimeOffset.UtcNow - ScheduledUtc).TotalMilliseconds:F0} ms after due");
        }

        var fgAfter = Native.GetForegroundWindow();
        var stolen = Native.BelongsToThisProcess(fgAfter);
        Diag.Log($"Alert #{Id} foreground after show: {Diag.Describe(fgAfter)}{(stolen ? "  ** FOCUS TAKEN BY POPUP **" : "  (focus preserved)")}");
    }

    public void Acknowledge(PopupForm source)
    {
        if (Acknowledged) return;
        Acknowledged = true;
        Diag.Log($"Alert #{Id} DONE clicked on {source.MonitorName}, {(DateTimeOffset.UtcNow - ScheduledUtc).TotalSeconds:F1} s after due; closing {_popups.Count} copy/copies");
        foreach (var p in _popups.ToList()) p.CloseAcknowledged();
        _popups.Clear();
        Completed?.Invoke(this);
    }

    public void RepositionAfterDisplayChange()
    {
        foreach (var p in _popups) p.Reposition("display change");
    }
}
