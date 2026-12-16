using DeskReminder.Infrastructure;

namespace DeskReminder.Windows;

/// <summary>
/// The reminder popup for one monitor. Topmost and shown without activation, using the approach verified in
/// M0: WS_EX_TOPMOST in CreateParams and SetWindowPos with SWP_NOACTIVATE. Never set Form.TopMost, which
/// activates the window. Closing does not dismiss alerts; only Snooze or Done does.
/// </summary>
internal sealed class AlertWindow : Form
{
    private static readonly int[] ReassertDelaysMs = [250, 750, 1000]; // 250 ms, 1 s and 2 s after showing
    private static readonly Color Amber = Color.FromArgb(255, 214, 0);
    private static readonly Color CardBack = Color.FromArgb(255, 250, 230);
    private static readonly Color OverdueText = Color.FromArgb(150, 0, 0);

    private readonly IReadOnlyList<int> _snoozePresets;
    private readonly bool _compatibilityMode;
    private readonly Action<string, int> _snooze;
    private readonly Action<string> _done;
    private readonly Label _header;
    private readonly FlowLayoutPanel _list;
    private readonly Label _hint;
    private readonly System.Windows.Forms.Timer _reassert = new();
    private readonly bool _highContrast = SystemInformation.HighContrast;
    private IReadOnlyList<AlertItem> _items = [];
    private Screen _screen;
    private int _reassertStep;
    private bool _closingAllowed;

    public AlertWindow(Screen screen, Icon icon, IReadOnlyList<int> snoozePresets, bool compatibilityMode,
        Action<string, int> snooze, Action<string> done)
    {
        _screen = screen;
        _snoozePresets = snoozePresets;
        _compatibilityMode = compatibilityMode;
        _snooze = snooze;
        _done = done;

        Text = "DeskReminder";
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Font = new Font("Segoe UI", 10.5f);
        if (!_highContrast) BackColor = Amber;

        _header = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = false,
            Font = new Font("Segoe UI", 11f, FontStyle.Bold),
            Padding = new Padding(12, 8, 12, 4),
            ForeColor = _highContrast ? SystemColors.ControlText : Color.Black,
        };
        _hint = new Label
        {
            Dock = DockStyle.Bottom,
            AutoSize = false,
            Text = "Snooze or Done each reminder. Closing this window doesn't dismiss them.",
            Padding = new Padding(12, 4, 12, 8),
            ForeColor = _highContrast ? SystemColors.ControlText : Color.Black,
        };
        _list = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(8, 0, 8, 0),
        };
        Controls.Add(_list);
        Controls.Add(_hint);
        Controls.Add(_header);

        _reassert.Tick += OnReassertTick;
        Location = new Point(screen.WorkingArea.Left, screen.WorkingArea.Top); // created on the target monitor
    }

    public string ScreenName => _screen.DeviceName;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_TOPMOST;
            return cp;
        }
    }

    /// <summary>Shows the given alerts; <paramref name="raise"/> re-asserts the topmost position (new alert arrived).</summary>
    public void SetItems(IReadOnlyList<AlertItem> items, bool raise)
    {
        _items = items;
        Rebuild();
        if (!Visible)
        {
            Show();
            Native.BringToTopNoActivate(Handle, show: true);
            StartReassert();
        }
        else if (raise)
        {
            Native.BringToTopNoActivate(Handle);
            StartReassert();
        }
    }

    public void Reposition()
    {
        _screen = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == _screen.DeviceName) ?? Screen.PrimaryScreen ?? Screen.AllScreens[0];
        Rebuild();
        if (IsHandleCreated) Native.BringToTopNoActivate(Handle);
    }

    /// <summary>Raises the popup back to the top of the topmost band without activating it.</summary>
    public void KeepOnTop()
    {
        if (IsHandleCreated && Visible && !IsDisposed) Native.BringToTopNoActivate(Handle);
    }

    public void CloseProgrammatically()
    {
        _closingAllowed = true;
        _reassert.Stop();
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_closingAllowed && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            _hint.Text = "This window stays until each reminder is snoozed or done.";
            _hint.Font = new Font(Font, FontStyle.Bold);
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        BeginInvoke(Rebuild);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _reassert.Dispose();
        base.Dispose(disposing);
    }

    private void StartReassert()
    {
        if (!_compatibilityMode) return;
        _reassertStep = 0;
        _reassert.Interval = ReassertDelaysMs[0];
        _reassert.Start();
    }

    private void OnReassertTick(object? sender, EventArgs e)
    {
        if (IsDisposed || !IsHandleCreated)
        {
            _reassert.Stop();
            return;
        }
        Native.BringToTopNoActivate(Handle);
        _reassertStep++;
        if (_reassertStep >= ReassertDelaysMs.Length) _reassert.Stop();
        else _reassert.Interval = ReassertDelaysMs[_reassertStep];
    }

    private void Rebuild()
    {
        SuspendLayout();
        _list.SuspendLayout();

        var width = LogicalToDeviceUnits(480);
        _header.Text = _items.Count == 1 ? "Reminder" : $"{_items.Count} reminders";
        _header.Height = _header.GetPreferredSize(new Size(width, 0)).Height;
        _hint.MaximumSize = new Size(width, 0);
        _hint.Height = _hint.GetPreferredSize(new Size(width, 0)).Height;

        var area = _screen.WorkingArea;
        var maxList = Math.Max((int)(area.Height * 0.7) - _header.Height - _hint.Height, LogicalToDeviceUnits(120));
        var fullWidth = width - _list.Padding.Horizontal;

        // Lay out without a scrollbar first; reserve room for one only if the cards don't fit.
        var listHeight = FillList(fullWidth);
        if (listHeight > maxList) listHeight = FillList(fullWidth - SystemInformation.VerticalScrollBarWidth - LogicalToDeviceUnits(2));

        _list.ResumeLayout();
        ClientSize = new Size(width, _header.Height + Math.Min(listHeight, maxList) + _hint.Height);
        Location = new Point(
            area.Left + Math.Max(0, (area.Width - Width) / 2),
            area.Top + Math.Max(0, (area.Height - Height) / 2));
        ResumeLayout();
    }

    /// <summary>Replaces the cards and returns the height they need.</summary>
    private int FillList(int cardWidth)
    {
        var old = _list.Controls.Cast<Control>().ToList();
        _list.Controls.Clear();
        foreach (var c in old) c.Dispose();

        var height = 0;
        foreach (var item in _items)
        {
            var card = BuildCard(item, cardWidth);
            _list.Controls.Add(card);
            height += card.GetPreferredSize(new Size(cardWidth, 0)).Height + card.Margin.Vertical;
        }
        return height;
    }

    private TableLayoutPanel BuildCard(AlertItem item, int cardWidth)
    {
        var textWidth = cardWidth - LogicalToDeviceUnits(24);
        var foreground = _highContrast ? SystemColors.WindowText : Color.Black;
        var card = new TableLayoutPanel
        {
            ColumnCount = 1,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(cardWidth, 0),
            MaximumSize = new Size(cardWidth, 0),
            Padding = new Padding(LogicalToDeviceUnits(12)),
            Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(8)),
            BackColor = _highContrast ? SystemColors.Window : CardBack,
            AccessibleName = item.Title,
            AccessibleRole = AccessibleRole.Grouping,
        };

        card.Controls.Add(new Label
        {
            Text = item.Title,
            AutoSize = true,
            MaximumSize = new Size(textWidth, 0),
            Font = new Font("Segoe UI", 13f, FontStyle.Bold),
            ForeColor = foreground,
            UseMnemonic = false,
            Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(4)),
        });

        var now = DateTimeOffset.UtcNow;
        var when = Formatting.When(item.ScheduledUtc, TimeZoneInfo.Local, now);
        var dueText = item.IsTest ? $"Test popup, due {when}"
            : item.Overdue ? $"Overdue: was due {when}"
            : $"Due {when}";
        if (item.MissedCount > 0)
            dueText += item.MissedCount == 1 ? "\nAlso missed 1 earlier time" : $"\nAlso missed {item.MissedCount} earlier times";
        card.Controls.Add(new Label
        {
            Text = dueText,
            AutoSize = true,
            MaximumSize = new Size(textWidth, 0),
            ForeColor = item.Overdue && !_highContrast ? OverdueText : foreground,
            Font = item.Overdue ? new Font(Font, FontStyle.Bold) : Font,
            UseMnemonic = false,
            Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(6)),
        });

        if (!string.IsNullOrWhiteSpace(item.Note))
        {
            var measured = TextRenderer.MeasureText(item.Note, Font, new Size(textWidth, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height;
            var maxNote = Font.Height * 8;
            card.Controls.Add(new TextBox
            {
                Text = item.Note.ReplaceLineEndings("\r\n"),
                Multiline = true,
                ReadOnly = true,
                WordWrap = true,
                BorderStyle = BorderStyle.None,
                BackColor = card.BackColor,
                ForeColor = foreground,
                ScrollBars = measured > maxNote ? ScrollBars.Vertical : ScrollBars.None,
                Width = textWidth,
                Height = Math.Min(measured + LogicalToDeviceUnits(4), maxNote),
                Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(8)),
                AccessibleName = $"Note for {item.Title}",
            });
        }

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.Right,
            Margin = Padding.Empty,
            WrapContents = false,
        };
        var done = new Button
        {
            Text = "&Done",
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            Padding = new Padding(LogicalToDeviceUnits(10), LogicalToDeviceUnits(2), LogicalToDeviceUnits(10), LogicalToDeviceUnits(2)),
            UseVisualStyleBackColor = true,
            AccessibleName = $"Done: {item.Title}",
        };
        var key = item.Key;
        done.Click += (_, _) => BeginInvoke(() => _done(key));

        var snooze = new Button
        {
            Text = "&Snooze ▾",
            AutoSize = true,
            Padding = done.Padding,
            UseVisualStyleBackColor = true,
            AccessibleName = $"Snooze: {item.Title}",
        };
        var menu = new ContextMenuStrip();
        foreach (var minutes in _snoozePresets)
        {
            var m = minutes;
            menu.Items.Add(Formatting.Minutes(m), null, (_, _) => BeginInvoke(() => _snooze(key, m)));
        }
        snooze.Click += (_, _) => menu.Show(snooze, new Point(0, snooze.Height));
        snooze.Disposed += (_, _) => menu.Dispose();

        buttons.Controls.Add(done);
        buttons.Controls.Add(snooze);
        card.Controls.Add(buttons);
        return card;
    }
}
