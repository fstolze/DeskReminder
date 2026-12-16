# Known limitations

DeskReminder 0.1.0. Read this before relying on DeskReminder for anything important.

## When reminders can appear

- **The PC must be on, awake and signed in, with DeskReminder running.** DeskReminder doesn't wake the PC from sleep or power it on. Reminders that fall due while it's off, asleep or not running appear as soon as it's running again, marked overdue.
- **Nothing is shown on the lock screen.** Reminders that fall due while Windows is locked appear when you unlock.
- **Timing:** a reminder normally appears within about one second of its due time (the target is two seconds). A heavily loaded PC can delay it further.
- **After a crash or forced shutdown**, an alert you'd already dealt with may appear once more. A reminder is never silently lost, but showing it exactly once across a crash isn't guaranteed.

## Staying on top

- **Topmost windows aren't absolute.** Windows doesn't guarantee that one window stays above all others. DeskReminder's popups can be hidden by:
  - other always-on-top windows
  - games or video players using exclusive full-screen mode
  - the Windows secure desktop (UAC prompts, Ctrl+Alt+Del, the lock screen)
  - software that deliberately raises its own windows
- **Citrix:** compatibility with full-screen Citrix Workspace has been checked on one setup only, with an early prototype. Other Citrix versions, settings or display layouts may behave differently, so use **Test popup** in Settings to check your own setup. If popups get hidden, turn on **Re-assert the on-top position** in Settings.
  - **Citrix Desktop Viewer menu:** opening the Desktop Viewer's own menu in a full-screen session hides popups. Working inside the session doesn't. DeskReminder puts popups back on top whenever another app comes to the front, so they reappear once the menu is used. While the menu is open, a popup may cover it.
  - **Restoring Citrix from minimized:** Citrix raises itself above other always-on-top windows shortly after it's restored. DeskReminder re-checks for a few seconds afterwards, and every 2 seconds while a popup is open, so the popup comes back within a few seconds.
- **Focus:** popups don't take keyboard focus when they appear. Once you click a popup, it has focus like any other window.
- **Monitors:** when monitors are connected, disconnected or rearranged while a popup is showing, DeskReminder moves the popup to a remaining monitor. Unusual display changes may still leave a popup in an odd position. Drag it by its top row to move it; it then stays where you put it.

## Scheduling

- **Schedules supported in this version:** once at a date and time, once after a countdown (1 minute to 365 days), every day, and on chosen days of the week (any combination, at one time of day).
- **Not yet supported** (planned as later enhancements): intervals such as "every 2 weeks", different times on different days, typed phrases such as "tomorrow at 9", sounds, changing the snooze options, history, and import or export.
- **Time zones:** a repeating reminder stays tied to the time zone it was created in. If you travel, it keeps firing at its original local time (for example, 9:00 New York time), shown converted to your current local time. Whether it should instead follow local time while travelling is still an open decision.
- **Daylight saving time:** a repeating reminder whose time doesn't exist on the spring-forward day (for example 2:30 AM) appears at the first valid time after the gap. A repeating time that happens twice on the fall-back day appears once, at the first of the two. One-time reminders at such times must be adjusted, or you're asked which of the two times you mean.

## Other

- **One copy per Windows user session.** Each user on a shared PC has their own reminders.
- **The program isn't code-signed.** Windows SmartScreen may warn about it, and some managed PCs won't allow it to run.
- **The interface is in English.** Dates and times follow your Windows regional format.
- **Accessibility:** popups and windows use standard Windows controls with accessible names, support keyboard navigation once focused, and respect high-contrast mode. They haven't yet been tested with a screen reader.
- **Data stays on this PC.** There's no sync between PCs and no cloud backup. To keep a copy, back up `%LOCALAPPDATA%\DeskReminder\state.json`.
