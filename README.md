# DeskReminder

A small Windows tray app for reminders that you can't miss. At the due time, a popup appears on top of whatever you're working in, including a full-screen Citrix Workspace session. It stays until you snooze it or mark it done, and never takes your keyboard focus.

DeskReminder runs entirely on your PC. It needs no account, no internet connection and no administrator rights, and it doesn't rely on Windows notifications or on anything installed inside a remote session.

> **Status:** version 0.1.0 is feature-complete but not released yet. The automated checks pass; the hands-on release checks are still to be done ([acceptance status](docs/acceptance.md)).

## Features

- **Flexible reminders.** Once at a date and time, after a countdown, or repeating on the days of the week you pick (for example Monday, Wednesday and Friday, or every day). The editor shows when a reminder will next appear before you save it.
- **Popups you notice, but that don't interrupt.** They stay on top of other windows, including full-screen apps, without taking your keyboard focus, so your typing goes where you meant it to go.
- **Nothing silently disappears.** Each reminder stays until you choose **Snooze** (5, 10, 15, 30 or 60 minutes) or **Done**. Closing the popup doesn't dismiss anything, and several due reminders share one popup.
- **Your choice of monitor.** Popups can appear on the monitor you're working on, the primary monitor, or all monitors.
- **Catches up after breaks.** Reminders missed while the PC was asleep, locked or off appear when you're back, marked overdue. A repeating reminder missed several times shows once, with a count.
- **Gets daylight saving right.** Repeating reminders keep their wall-clock time across DST changes and stay tied to the time zone they were created in.
- **Careful with your data.** Every change is saved before it's shown, with a backup copy and recovery from damaged files.

## Install

Download `DeskReminder-<version>-win-x64.zip` from the repository's **Releases** page, unzip it to a folder you'll keep, and run `DeskReminder.exe`. It's a single portable program that needs no .NET installation. The program isn't code-signed, so Windows SmartScreen may warn before the first run.

The [install guide](docs/install.md) covers checking the download, first steps, updating and uninstalling.

To run it from source instead, see [Development](#development).

## Using DeskReminder

- **The tray icon** (an amber clock) is the app's home. Double-click it to open the reminder list, or right-click it for **Upcoming reminders**, **New reminder**, **Settings**, **Test popup** and **Exit**. Closing the list keeps DeskReminder running in the tray; only **Exit** stops reminders.
- **Settings** choose where popups appear, the theme (match Windows, light or dark) and accent color, and turn on **Start with Windows**. If popups get hidden behind a full-screen app such as Citrix, turn on **Re-assert the on-top position**.
- **Test popup** shows a popup 15 seconds later, so you can switch to your usual work and check that popups appear the way you want.

DeskReminder also has a few [command-line options](docs/install.md#command-line-options), for example to start hidden in the tray.

Before relying on DeskReminder for anything important, read the [known limitations](docs/limitations.md). In particular, the PC must be on, awake and signed in with DeskReminder running, and no window can be guaranteed to stay above every other.

## Data and privacy

- **Reminders and settings** are stored only in `%LOCALAPPDATA%\DeskReminder\state.json`, with the previous good version in `state.backup.json`. If the main file is damaged, DeskReminder restores the backup and keeps the damaged file aside. If both are damaged, it changes nothing and tells you, so it never quietly starts over empty.
- **The diagnostic log** is off by default. When turned on, it's limited to 7 files of 1 MB and never includes reminder titles or notes.
- **DeskReminder makes no network connections** and sends no data anywhere.

## Documentation

- [Install, update and uninstall](docs/install.md)
- [Known limitations](docs/limitations.md)
- [Changelog](CHANGELOG.md)
- [Release acceptance status](docs/acceptance.md)
- [Product and technical specification](docs/specification.md)

## Development

### Build and test

You need Windows 10 or 11 (x64) and the .NET 10 SDK; the exact SDK version is pinned in `global.json`, and NuGet package versions in the `packages.lock.json` files.

```powershell
dotnet build
```

```powershell
dotnet test
```

```powershell
dotnet run --project src/DeskReminder.Windows
```

To try changes without touching your own reminders, add `-- --data-dir <folder>`. That runs a separate copy with its own data and settings, alongside your normal one.

### Repository layout

| Path | Contents |
|---|---|
| `src/DeskReminder.Core` | Reminder model, recurrence and DST rules, alert states and scheduling policy. No UI or Windows dependencies; the clock is injected, so time-based behavior is fully testable. |
| `src/DeskReminder.Infrastructure` | JSON storage with atomic writes and backup recovery, Start with Windows registration, the diagnostic log, and `ReminderService`, the app's single update loop (saves before showing, handles lock, resume and clock changes). |
| `src/DeskReminder.Windows` | The tray app, `DeskReminder.exe`: the tray icon (a WinForms NotifyIcon, as WPF has none), single instance, Windows events, and wiring for the WPF windows. |
| `src/DeskReminder.Ui` | All of the user interface in WPF: the alert popup, the reminder list, the editor, settings, messages and the tray menu. |
| `tests/DeskReminder.Tests` | Unit and integration tests for Core and Infrastructure, and the view logic of the WPF windows. |
| `scripts/` | Release packaging and release-notes scripts. |
| `poc/DeskReminder.Poc`, `poc/DeskReminder.WpfPoc` | The prototypes that tested popup behavior over Citrix, first in WinForms, then in WPF. They aren't part of the app. |

### Packaging

```powershell
./scripts/publish-release.ps1
```

This runs the tests, then writes `artifacts/release/DeskReminder-<version>-win-x64.zip` and `SHA256SUMS.txt`. The zip holds the self-contained `DeskReminder.exe` (about 111 MB) and the install guide, limitations, changelog and license. Building the same commit again produces an identical exe. The script only writes local files.

### Continuous integration

`.github/workflows/ci.yml` runs on every push to `main` and every pull request: a locked restore, a Release build with warnings treated as errors, the tests, and the release package. The package is kept for 14 days as a build artifact that only people with access to the repository can download.

### Releasing

1. **Run the hands-on checks** in [docs/acceptance.md](docs/acceptance.md) and record the results.
2. **Set the version** in `src/DeskReminder.Windows/DeskReminder.Windows.csproj`, and in `CHANGELOG.md` replace `Unreleased` with the release date (`YYYY-MM-DD`). Commit and push.
3. **Tag the release and push the tag**, for example:

   ```powershell
   git tag v0.1.0
   ```

   ```powershell
   git push origin v0.1.0
   ```

4. **Review the draft.** `.github/workflows/release.yml` checks that the tag matches the project version and that the changelog section is dated, then builds, tests and packages. It creates a **draft** GitHub release with the zip, the checksums and notes taken from the changelog. Versions with a suffix, such as `0.2.0-beta.1`, are marked as pre-releases.
5. **Publish it** by opening the draft on GitHub, checking it and clicking **Publish release**. While the repository is private, only people with access to it can see or download the release.

## License

DeskReminder is released under the [MIT License](LICENSE). Copyright (c) 2026 Frank Stolze.
