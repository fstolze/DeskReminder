# Changelog

All notable changes to DeskReminder are recorded here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

## [0.1.0] - Unreleased

First release candidate: the MVP from the [specification](docs/specification.md) (P0 scope).

### Added

- **Tray app.** The amber clock icon with New reminder, Upcoming reminders, Settings, Test popup and Exit. Exit warns that reminders stop until DeskReminder is started again.
- **Reminders.**
  - Create, edit, enable, disable and delete reminders, with a title (up to 200 characters) and an optional note (up to 2,000).
  - Schedules: once at a date and time, once after a countdown, every day, or on selected days of the week, chosen with a row of day checkboxes (for example Monday, Wednesday and Friday). The editor shows the next time before you save.
- **Popups.**
  - Stay on top of other windows, including full-screen Citrix, without taking keyboard focus.
  - Come back on top whenever another app comes to the front, for example after the Citrix Desktop Viewer menu is used.
  - Stay until each reminder is snoozed (5, 10, 15, 30 or 60 minutes) or done. Closing the window doesn't dismiss reminders.
  - Several due reminders share one popup.
  - Can appear on the active window's monitor, the primary monitor, or all monitors.
  - Optional compatibility mode that re-asserts the on-top position shortly after showing.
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
