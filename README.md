# DeskReminder

A small, local Windows tray utility that schedules reminders and shows persistent, topmost popups over other applications, including full-screen Citrix Workspace sessions, without stealing keyboard focus.

> **Status:** M1 (core) in progress. The M0 Citrix gate was accepted on 2026-12-15 based on the user's report; see the [test report](docs/citrix-test-report.md).

## Documentation

- [Product and technical specification](docs/specification.md) (v0.1)
- [Citrix compatibility test report](docs/citrix-test-report.md)

## M0 prototype

`poc/DeskReminder.Poc` is a throwaway WinForms tray utility for the phase-zero Citrix tests. It schedules a test popup after a delay you choose and shows it topmost without activation on the active, primary, cursor or all monitors. It logs timing, focus and visibility diagnostics to `%LOCALAPPDATA%\DeskReminder\poc-logs\`.

Requirements: Windows 10/11 x64 and the .NET 10 SDK (pinned in `global.json`).

```powershell
dotnet run --project poc/DeskReminder.Poc
```

Command-line options: `--schedule SECONDS`, `--mode active|primary|cursor|all`, `--tray` (start hidden in the tray).

To build a self-contained executable for another machine, use the command below. It writes `artifacts/poc/DeskReminder.Poc.exe` and a SHA-256 checksum. The executable is unsigned.

```powershell
./poc/publish.ps1
```
