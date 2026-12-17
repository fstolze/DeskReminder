# Changelog

All notable changes to DeskReminder are recorded here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

## [1.0.0] - 2026-12-16

First release: everything in the P0 scope of the [specification](docs/specification.md), with a redesigned look.

### Added

- **Tray app.** The amber clock icon, with a menu for Upcoming reminders, New reminder, Settings, Test popup and Exit. Exit warns that reminders stop until DeskReminder is started again.
- **Reminders.**
  - Create, edit, pause, resume and delete reminders, with a title (up to 200 characters) and an optional note (up to 2,000).
  - Schedules: **Once** at a date and time, **Countdown** (in days, hours and minutes), or **Repeat** on chosen days of the week (round day toggles with Weekdays, Weekend and Every day shortcuts). Quick picks fill in common times and countdowns, times can be typed freely ("9:30", "2:15 PM", "1430", "9p"), and the editor shows the next time before you save.
- **Popups.**
  - Stay on top of other windows, including full-screen Citrix, without taking keyboard focus.
  - Come back on top whenever another app comes to the front or an always-on-top window covers them, for example after the Citrix Desktop Viewer menu is used or Citrix is restored from minimized.
  - Stay until each reminder is snoozed or done. Closing the window doesn't dismiss reminders.
  - Bright yellow cards. Each reminder shows its title, note and status, with a one-line snooze row (5 min, 15 min, 1 hour, and More for every preset) and a separate Done button.
  - A reminder is marked overdue once it has gone unanswered for more than 5 minutes.
  - Several due reminders share one popup. The most urgent one is shown in full, and the others as compact rows with their own snooze and Done buttons. Click a row to open it. After four rows, the rest are behind "N more". Snooze all snoozes every reminder at once.
  - Can appear on the active window's monitor, the primary monitor, or all monitors.
  - Optional compatibility mode that re-asserts the on-top position shortly after showing.
- **Reminder list.** Reminders grouped by when they're next due (showing now, today, tomorrow, later, done, paused), with search, the next time and how long until it, and times under an hour highlighted. Follows the Windows light or dark setting. Keyboard: Enter edits, Delete deletes, Ctrl+N creates, Ctrl+F searches.
- **Messages** in the same style as the windows, with buttons that say what they do (for example **Delete** and **Cancel**, or **Exit** and **Keep running**); for risky actions the safe choice is the default.
- **Settings** for where popups appear, the on-top compatibility option, Start with Windows (with its real status) and the diagnostic log, plus a test popup and shortcuts to the log and data folders. The list, editor, settings, messages and tray menu use neutral Windows 11 styling with your Windows accent color. **Appearance** settings choose the theme (match Windows, light or dark) and the accent color (Windows accent color or DeskReminder amber); popups keep their bright yellow.
- **Missed reminders.** Reminders missed while the PC was off, asleep, locked or not running appear when you're back, marked overdue. Missed repeats of the same reminder are combined into one alert with a count.
- **Daylight saving and time zones.** DST changes are handled. Repeating reminders stay tied to the time zone they were created in.
- **Reliable storage.** Each change is saved before it's shown. A backup copy is kept, damaged files are set aside, and both files being unreadable stops startup instead of silently starting empty.
- **Start with Windows**, for the current user only, with the real status shown (including when it was turned off in Task Manager).
- **Optional diagnostic log**, limited in size and never containing reminder text.
- **Single instance.** Starting DeskReminder again opens the running copy.
- **Command-line options** `--tray`, `--test-popup SECONDS` and `--data-dir PATH`.
- **Self-contained single-file release package** with a SHA-256 checksum, plus an [install guide](docs/install.md) and [known limitations](docs/limitations.md).
- **Licensed under the [MIT License](LICENSE).**

### Fixed (during development)

- Popups took keyboard focus when shown. They now appear without activation, as first verified with the prototype.
- A `state.json` saved with a UTF-8 byte-order mark (as some editors do) couldn't be read.
