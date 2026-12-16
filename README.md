# DeskReminder

A small, local Windows tray utility that schedules reminders and shows persistent, topmost popups over other applications, including full-screen Citrix Workspace sessions, without stealing keyboard focus.

> **Status:** 0.1.0 release candidate (M3). The app, release package and documentation are complete. Release acceptance is **not yet passed**: the automated checks and resource measurements pass, and the hands-on checks are still to be done ([acceptance status](docs/acceptance.md)). The M0 Citrix gate was accepted on 2026-12-15 based on the user's report ([test report](docs/citrix-test-report.md)).

## Using DeskReminder

Run the app from source:

```powershell
dotnet run --project src/DeskReminder.Windows
```

- **The tray icon** (an amber clock) is the app's home. Double-click it to open the reminder list, or right-click it for **New reminder**, **Upcoming reminders**, **Settings**, **Test popup** and **Exit**. Closing the list window keeps DeskReminder running in the tray; only **Exit** stops reminders.
- **Reminders** can be once at a date and time, once after a countdown, every day, on weekdays, or once a week. The editor shows when the reminder will next appear before you save it.
- **Popups** appear on top of other windows, including full-screen Citrix, without taking your keyboard focus. Each reminder stays until you choose **Snooze** (5, 10, 15, 30 or 60 minutes) or **Done**. Closing the popup window doesn't dismiss anything. Several due reminders share one popup.
- **Settings** choose which monitor popups appear on (the active window's monitor, the primary monitor, or all monitors), turn on Start with Windows, and turn on compatibility mode if popups get hidden behind Citrix.
- **Missed reminders** (while the PC was asleep, locked or off) appear when you're back, marked overdue. A repeating reminder that was missed several times shows once, with a count.

Command-line options: `--tray` starts hidden in the tray (Start with Windows uses this); `--test-popup SECONDS` shows a test popup after the given delay. Starting DeskReminder a second time opens the copy that's already running.

## Documentation

- [Install, update and uninstall](docs/install.md)
- [Known limitations](docs/limitations.md)
- [Changelog](CHANGELOG.md)
- [Release acceptance status](docs/acceptance.md)
- [Product and technical specification](docs/specification.md) (v0.1)
- [Citrix compatibility test report](docs/citrix-test-report.md)

## Repository layout

| Path | Contents |
|---|---|
| `src/DeskReminder.Core` | Reminder model, recurrence and DST rules, alert state machine and scheduler policy. No UI or Windows dependencies; the clock is injected (`TimeProvider`). |
| `src/DeskReminder.Infrastructure` | JSON state file with atomic writes and backup recovery, Start with Windows registration (current user), opt-in diagnostics log, and `ReminderService`, the app's single update loop (save before showing, lock/resume/clock handling). |
| `src/DeskReminder.Windows` | The WinForms tray app (`DeskReminder.exe`): tray icon, reminder list, editor, settings, popups, single-instance handling. |
| `tests/DeskReminder.Tests` | xUnit tests for Core and Infrastructure, including integration tests of `ReminderService` against real state files. |
| `poc/DeskReminder.Poc` | M0 Citrix compatibility prototype (throwaway). |

## Build and test

Requirements: Windows 10/11 x64 and the .NET 10 SDK (version pinned in `global.json`). NuGet versions are pinned in `packages.lock.json` files.

```powershell
dotnet build
```

```powershell
dotnet test
```

CI runs the same build and tests on Windows for every push to `main` and every pull request (`.github/workflows/ci.yml`), then builds the release package and keeps it for 14 days as a build artifact, which only people with access to this repository can download.

## Release package

```powershell
./scripts/publish-release.ps1
```

This runs the tests, then writes `artifacts/release/DeskReminder-<version>-win-x64.zip`. The zip holds a self-contained `DeskReminder.exe` (about 111 MB, no .NET install needed) plus the install guide, limitations, changelog and license. A `SHA256SUMS.txt` file sits next to it. The executable is **not code-signed**. The build is reproducible: the same source produces a byte-identical exe. Nothing is uploaded or published.

## Data and privacy

- **Reminder data:** stored only in `%LOCALAPPDATA%\DeskReminder\state.json`, with the previous good version in `state.backup.json`. If the main file is damaged, DeskReminder restores the backup and keeps the damaged file as `state.corrupt-<time>.json`. If both files are damaged, it leaves them untouched and doesn't save until you fix them.
- **Diagnostics:** off by default. When turned on, they go to `%LOCALAPPDATA%\DeskReminder\logs\` (at most 7 files of 1 MB each) and never include reminder titles or notes.
- **Network:** DeskReminder makes no network connections.

## M0 prototype

`poc/DeskReminder.Poc` is a throwaway WinForms tray utility for the phase-zero Citrix tests. It schedules a test popup after a delay you choose and shows it topmost without activation on the active, primary, cursor or all monitors. It logs timing, focus and visibility diagnostics to `%LOCALAPPDATA%\DeskReminder\poc-logs\`.

```powershell
dotnet run --project poc/DeskReminder.Poc
```

Command-line options: `--schedule SECONDS`, `--mode active|primary|cursor|all`, `--tray` (start hidden in the tray).

To build a self-contained executable for another machine, use the command below. It writes `artifacts/poc/DeskReminder.Poc.exe` and a SHA-256 checksum. The executable is unsigned.

```powershell
./poc/publish.ps1
```

## License

DeskReminder is released under the [MIT License](LICENSE). Copyright (c) 2026 Frank Stolze.
