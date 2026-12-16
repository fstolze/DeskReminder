# DeskReminder

A small, local Windows tray utility that schedules reminders and shows persistent, topmost popups over other applications, including full-screen Citrix Workspace sessions, without stealing keyboard focus.

> **Status:** M1 (core) complete; M2 (MVP UI) next. The M0 Citrix gate was accepted on 2026-12-15 based on the user's report; see the [test report](docs/citrix-test-report.md).

## Documentation

- [Product and technical specification](docs/specification.md) (v0.1)
- [Citrix compatibility test report](docs/citrix-test-report.md)

## Repository layout

| Path | Contents |
|---|---|
| `src/DeskReminder.Core` | Reminder model, recurrence and DST rules, alert state machine and scheduler policy. No UI or Windows dependencies; the clock is injected (`TimeProvider`). |
| `src/DeskReminder.Infrastructure` | JSON state file with atomic writes and backup recovery, Start with Windows registration (current user), opt-in diagnostics log. |
| `tests/DeskReminder.Tests` | xUnit tests for Core and Infrastructure. |
| `poc/DeskReminder.Poc` | M0 Citrix compatibility prototype (throwaway). |

## Build and test

Requirements: Windows 10/11 x64 and the .NET 10 SDK (version pinned in `global.json`). NuGet versions are pinned in `packages.lock.json` files.

```powershell
dotnet build
```

```powershell
dotnet test
```

CI runs the same build and tests on Windows for every push to `main` and every pull request (`.github/workflows/ci.yml`).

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
