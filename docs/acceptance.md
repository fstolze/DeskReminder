# Release acceptance

Tracks the release acceptance matrix from [specification §6](specification.md#release-acceptance-matrix) for version 0.1.0. A release needs every P0 row to pass. "Automated" means covered by the test suite (`dotnet test`, which also runs in CI). "Manual" means a person has to do it on a real PC.

**Overall status: not ready.** The automated parts pass. The A-09 measurements pass except memory with the WPF list open (153 MB against a 100 MB target). The manual checks haven't been run on the real app yet.

| ID | What | Automated | Manual | Status |
|---|---|---|---|---|
| A-01 | Create, edit, disable, re-enable, delete all schedule types; next time and saved state after restart | Pass | Not run | Partly verified |
| A-02 | 1-minute timer and several simultaneous alerts appear within 2 s; none lost or auto-dismissed | Pass | Not run | Partly verified |
| A-03 | Snooze, restart, alert returns at the saved time; Done clears only that occurrence | Pass | Not run | Partly verified |
| A-04 | Weekdays, weekly, DST gap and overlap, time-zone travel, clock moved back, all with a test clock | Pass | Not needed | **Pass** |
| A-05 | Sleep, lock or end the app across a due time; alerts restored and coalesced; nothing on the lock screen | Pass | Not run | Partly verified |
| A-06 | Failed or interrupted save, damaged main file, recovery from backup; never silently replaced; no replays | Pass | Not needed | **Pass** |
| A-07 | Tray, Exit, Start with Windows on and off, single instance, portable start on a clean PC | Partly | Not run | Partly verified |
| A-08 | C-01 to C-06 with the real app; mouse and keyboard; mixed DPI | – | Not run | Not verified |
| A-09 | No network traffic, no reminder text in diagnostics, no elevation, idle resources, 1,000 reminders | – | Measured | **Partly met:** memory with the list open is over target (see notes) |
| A-10 | P1 only: quick entry, custom recurrence, history and export | Selected days: pass | Not run | Partly built: selected days of the week only |

## What the automated tests cover

The [tests project](../tests/DeskReminder.Tests) has 85 tests:

- **A-01:** add, update, enable, disable and delete; validation of every field; next-time calculation for every schedule type; saving and reloading through a new engine and through real files (`ReminderEngineTests`, `JsonStateRepositoryTests`).
- **A-02:** a due reminder appears within one 1-second tick; several due reminders are shown together in order; acknowledging one copy is harmless to repeat (`ReminderServiceTests`).
- **A-03:** snooze returns after its deadline, including across a restart; Done completes only the current occurrence; a repeating reminder stays enabled (`ReminderEngineTests`, `ReminderServiceTests`).
- **A-04:** weekdays, weekly, DST gap and overlap, wall-clock time across DST, host time-zone change, clock moved back and forward (`RecurrenceTests`, `TimeResolverTests`, `ReminderEngineTests`).
- **A-05:** popups held back while locked and shown on unlock; restart after the PC was off restores overdue and snoozed alerts; resume after sleep combines missed repeats (`ReminderServiceTests`).
- **A-06:** damaged and structurally invalid files, recovery from backup with the damaged file kept, both files invalid blocks saving and leaves files untouched, failed save leaves the old file intact, invalid state never written, file with a byte-order mark, and the saved state is written before the popup shows it (`JsonStateRepositoryTests`, `ReminderServiceTests`).
- **A-07, in part:** Start with Windows registration and status, including Task Manager's off switch and another copy's path (`StartupRegistrationTests`).
- **A-10, selected days:** firing only on the chosen days, storing common sets in their simplest form (all days as daily, Monday to Friday as weekdays, one day as weekly), equal day sets treated as the same schedule so a title-only edit keeps an active alert, validation, and saving and reloading (`SelectedDaysTests`).

## A-09 measurements

Measured on 2026-12-16 on the development PC (Windows 11, 12 logical CPUs). I ran the Release build with `--data-dir`, so a separate copy holding 1,000 generated reminders (400 daily, 300 weekdays, 200 weekly, 100 one-time) ran without touching real data.

| Check | Result | Target |
|---|---|---|
| Idle CPU over 60 s, in the tray | 0.017 % of the machine (0.21 % of one core); 0.04 % with the list open | under 1 % |
| Memory, idle in the tray | 64 MB working set (19 MB private) | under 100 MB |
| Memory with the list of 1,000 open | 153 MB working set with the WPF list (76 MB with the earlier WinForms list) | under 100 MB: **not met** |
| List of 1,000 reminders opened | about 1 s, including starting the second process that asks for it | no noticeable lag |
| Network | 0 TCP connections and 0 UDP endpoints, checked idle and with the list open | none |
| Diagnostics content | With diagnostics on, a reminder titled and noted with marker text was shown: the log held only event names, keys and timings, and no marker text | no reminder text |
| Elevation | Runs as a normal user; writes only to `%LOCALAPPDATA%` and the user's own Run key | no administrator rights |
| Delivery time (bonus) | A reminder went pending 465 ms after its due time | within 2 s |

Notes:
- **Network:** checked with open-connection snapshots, not a packet capture. The code contains no networking calls.
- **WPF list, re-measured 2026-12-16:** WPF's GPU rendering added about 300 MB on this PC (Intel Iris Xe), the same with 6 reminders as with 1,000. The app now renders its WPF windows in software, which brought the list from 371 MB to 153 MB with no visible difference. The rest is WPF itself; the list only creates the rows on screen. The user accepted 153 MB on 2026-12-16.
- **Measurement fix:** the first attempt found a real bug. A `state.json` with a UTF-8 byte-order mark couldn't be loaded. It's fixed, and a test covers it.

## Manual checks still needed

Run these with the release package on the PC you'll use DeskReminder on, then record the results here:

1. **A-01:** create one reminder of each type, edit one, disable and re-enable one, delete one. Exit and restart; check that the list matches.
2. **A-02:** create a 1-minute countdown and two reminders due at the same minute. Check that all appear within about 2 s, in one popup, and stay until you act.
3. **A-03:** snooze an alert for 5 minutes, exit and restart DeskReminder, and check that it returns on time. Click Done on a repeating reminder and check that it's still enabled with a next time.
4. **A-05:** with an alert due in 2 minutes:
   - Lock the PC past the due time, then unlock: the alert appears marked overdue. Nothing shows on the lock screen.
   - Repeat with sleep, then resume.
   - Repeat by exiting DeskReminder, then starting it again.
5. **A-07:**
   - Check every tray menu item, and that Exit warns first.
   - Turn Start with Windows on, sign out and back in, and check that DeskReminder is running. Turn it off again.
   - Start DeskReminder twice; the second start should open the first copy's window.
   - Run the zip's exe from a fresh folder on a PC without .NET installed.
6. **A-08:**
   - With the real app (not the prototype), run the Citrix checks C-01 to C-06 from [specification §5](specification.md#5-citrix-compatibility-phase-zero-gate): popups visible over full-screen Citrix, typing not interrupted, Snooze and Done work with the mouse and with the keyboard once clicked, placement correct on each monitor and scaling.
   - Use **Settings > Test popup** or `--test-popup 15`.
