# Release acceptance

Tracks the release acceptance matrix from [specification §6](specification.md#release-acceptance-matrix) for version 0.1.0. A release needs every P0 row to pass. "Automated" means covered by the test suite (`dotnet test`, which also runs in CI). "Manual" means a person has to do it on a real PC.

**Overall status: not ready.** The automated parts pass. The A-09 measurements pass, except memory with the list open (153 MB against a 100 MB target), which the user accepted. The user checked the redesigned popup over Citrix during development (see [checked during the redesign](#checked-during-the-redesign)). The full manual checks still need to be run on the release package.

The whole interface was redesigned in WPF on 2026-12-16: the popup, the reminder list, the editor, settings, messages and the tray menu. Manual results from before the redesign no longer count, so the manual checks below are written for the redesigned app.

| ID | What | Automated | Manual | Status |
|---|---|---|---|---|
| A-01 | Create, edit, pause, resume, delete all schedule types; next time and saved state after restart | Pass | Not run | Partly verified |
| A-02 | 1-minute timer and several simultaneous alerts appear within 2 s; none lost or auto-dismissed | Pass | Not run | Partly verified |
| A-03 | Snooze, restart, alert returns at the saved time; Done clears only that occurrence | Pass | Not run | Partly verified |
| A-04 | Weekdays, weekly, DST gap and overlap, time-zone travel, clock moved back, all with a test clock | Pass | Not needed | **Pass** |
| A-05 | Sleep, lock or end the app across a due time; alerts restored and coalesced; nothing on the lock screen | Pass | Not run | Partly verified |
| A-06 | Failed or interrupted save, damaged main file, recovery from backup; never silently replaced; no replays | Pass | Not needed | **Pass** |
| A-07 | Tray, Exit, Start with Windows on and off, single instance, portable start on a clean PC | Partly | Not run | Partly verified |
| A-08 | C-01 to C-06 with the real app; mouse and keyboard; mixed DPI | – | Partly, user-reported | Partly verified: popup stays visible over Citrix (see below) |
| A-09 | No network traffic, no reminder text in diagnostics, no elevation, idle resources, 1,000 reminders | – | Measured | **Pass**, with memory over target and accepted (see notes) |
| A-10 | P1 only: quick entry, custom recurrence, history and export | Selected days and typed times: pass | Not run | Partly built: selected days of the week, typed times and quick picks |

## What the automated tests cover

The [tests project](../tests/DeskReminder.Tests) has 121 tests:

- **A-01:** add, update, pause, resume and delete; validation of every field; next-time calculation for every schedule type; saving and reloading through a new engine and through real files (`ReminderEngineTests`, `JsonStateRepositoryTests`). The editor's rules: Once, Countdown and Repeat; day sets stored in their simplest form; a new reminder's suggested time; an unchanged one-time date and time keeping its exact instant, so a title-only edit doesn't cancel an alert (`EditorModelTests`).
- **A-02:** a due reminder appears within one 1-second tick; several due reminders are shown together in order; acknowledging one copy is harmless to repeat (`ReminderServiceTests`). A reminder counts as overdue only after 5 minutes (`ReminderEngineTests`).
- **A-03:** snooze returns after its deadline, including across a restart; Done completes only the current occurrence; a repeating reminder stays enabled (`ReminderEngineTests`, `ReminderServiceTests`). The popup's snooze buttons and texts: which presets become buttons, their labels, and the due and overdue wording (`UiTextTests`).
- **A-04:** weekdays, weekly, DST gap and overlap, wall-clock time across DST, host time-zone change, clock moved back and forward (`RecurrenceTests`, `TimeResolverTests`, `ReminderEngineTests`). In the editor, a time skipped by the clocks going forward is rejected, and a time that happens twice asks which one is meant (`EditorModelTests`).
- **A-05:** popups held back while locked and shown on unlock; restart after the PC was off restores overdue and snoozed alerts; resume after sleep combines missed repeats (`ReminderServiceTests`).
- **A-06:** damaged and structurally invalid files, recovery from backup with the damaged file kept, both files invalid blocks saving and leaves files untouched, failed save leaves the old file intact, invalid state never written, file with a byte-order mark, and the saved state is written before the popup shows it (`JsonStateRepositoryTests`, `ReminderServiceTests`). The Appearance settings are saved and reloaded, and older files get the defaults (`JsonStateRepositoryTests`).
- **A-07, in part:** Start with Windows registration and status, including Task Manager's off switch and another copy's path (`StartupRegistrationTests`).
- **A-10, in part:** selected days fire only on the chosen days, with validation and saving (`SelectedDaysTests`); typed times such as "930", "2:15 PM" and "9p" are understood and nonsense is rejected (`EditorModelTests`).
- **Reminder list:** grouping into showing now, today, tomorrow, later, done and paused; search by title or note; the "soon" highlight and snoozed text (`UiTextTests`).

## Checked during the redesign

These checks were done on 2026-12-16 during development, not as the formal manual checks below.

**Reported by the user, over full-screen Citrix:**

| Check | Result |
|---|---|
| Working inside the Citrix session with a popup showing | Popup stays visible |
| Opening and closing the Citrix Desktop Viewer menu | Popup hidden while the menu is open, then comes back on top |
| Minimizing and restoring Citrix | Popup comes back on top within a few seconds |
| Dragging the popup by its header | Works; it stays where it's put |
| List window active and inactive | Background stays neutral (no wallpaper tint) |
| Popup, list, editor, settings, tray menu and dialogs | Look and work as designed |

**Checked by Claude in separate test copies (`--data-dir`):**

- Popups appear without taking focus: the foreground window, including Citrix, kept focus each time, and the popup's window style matches the WinForms popup that M0 verified.
- Done, a snooze button and opening a compact row in the popup; the changes are saved.
- The editor creates a reminder (Weekend at "930a"), and all three modes display correctly.
- Pausing from the list's ⋯ menu, search, and the editor opening on top of the list.
- Settings saves; the tray menu opens; Exit asks first, and "Keep running" leaves the app running.
- The list in dark and light, with the Windows accent and with amber.
- The release package builds and its exe shows the popup.

## A-09 measurements

Measured on 2026-12-16 on the development PC (Windows 11, 12 logical CPUs, Intel Iris Xe). I ran the Release build with `--data-dir`, so a separate copy holding 1,000 generated reminders (400 daily, 300 weekdays, 200 weekly, 100 one-time) ran without touching real data.

| Check | Result | Target |
|---|---|---|
| Idle CPU over 60 s, in the tray | 0.017 % of the machine (0.21 % of one core); 0.04 % with the list open | under 1 % |
| Memory, idle in the tray | 64 MB working set (19 MB private) | under 100 MB |
| Memory with the list of 1,000 open | 153 MB working set | under 100 MB: **not met, accepted** |
| List of 1,000 reminders opened | about 1 s, including starting the second process that asks for it | no noticeable lag |
| Network | 0 TCP connections and 0 UDP endpoints, checked idle and with the list open | none |
| Diagnostics content | With diagnostics on, a reminder titled and noted with marker text was shown: the log held only event names, keys and timings, and no marker text | no reminder text |
| Elevation | Runs as a normal user; writes only to `%LOCALAPPDATA%` and the user's own Run key | no administrator rights |
| Delivery time (bonus) | A reminder went pending 465 ms after its due time | within 2 s |

Notes:
- **Network:** checked with open-connection snapshots, not a packet capture. The code contains no networking calls.
- **Memory with the WPF list:** WPF's GPU rendering added about 300 MB on this PC, the same with 6 reminders as with 1,000. The app now renders its windows in software, which brought the list from 371 MB to 153 MB with no visible difference. The rest is WPF itself; the list only creates the rows on screen. The earlier WinForms list used 76 MB. The user accepted 153 MB on 2026-12-16.
- **Diagnostics content and delivery time** were measured before the redesign. The redesign didn't change what's logged or how alerts are scheduled, but re-check them if convenient.
- **Measurement fix:** the first attempt found a real bug. A `state.json` with a UTF-8 byte-order mark couldn't be loaded. It's fixed, and a test covers it.

## Manual checks still needed

Run these with the release package on the PC you'll use DeskReminder on, then record the results here. Use **Settings > Test popup** or `--test-popup 15` for popups on demand.

1. **A-01, reminders and the editor:**
   - Create one reminder of each kind: **Once** (with a date and time), **Countdown** (use a quick pick such as 15 min) and **Repeat** (try the Weekdays, Weekend and Every day links and individual day toggles).
   - Type times in different forms, for example "930", "2:15 PM" and "9p", and check the **Next** line.
   - Edit one, pause and resume one (⋯ menu or right-click), and delete one: the dialog defaults to **Cancel**.
   - Exit and restart; check that the list matches.
2. **A-02, several alerts:** create a 1-minute countdown and five reminders due at the same minute.
   - All appear within about 2 s in one popup: the most urgent in full, the others as compact rows, and "N more" once there are more than four rows.
   - Nothing closes until you act. The X and Alt+F4 only show the footer message.
   - Wait 5 minutes: the status changes from "Due" to a red "Overdue".
3. **A-03, snooze and done:**
   - Snooze with a chip (5 min), with **More**, from a compact row's snooze button, and with **Snooze all**.
   - Exit and restart DeskReminder, and check that the snoozed alerts return on time.
   - Click Done on a repeating reminder and check that it's still active in the list with a next time.
4. **A-05, sleep, lock and restart:** with an alert due in 2 minutes:
   - Lock the PC past the due time, then unlock: the alert appears marked overdue. Nothing shows on the lock screen.
   - Repeat with sleep, then resume.
   - Repeat by exiting DeskReminder, then starting it again.
5. **A-07, tray and startup:**
   - Right-click the tray icon: check every menu item, that the menu closes when you click elsewhere or press Esc, and that Exit asks first with **Keep running** as the default.
   - Turn Start with Windows on, sign out and back in, and check that DeskReminder is running. Turn it off again.
   - Start DeskReminder twice; the second start should bring up the first copy's list.
   - Run the zip's exe from a fresh folder on a PC without .NET installed.
6. **A-08, Citrix, keyboard and displays:**
   - Run the Citrix checks C-01 to C-06 from [specification §5](specification.md#5-citrix-compatibility-phase-zero-gate) with the release package: popups visible over full-screen Citrix, typing not interrupted, placement correct on each monitor.
   - Repeat the three cases above (working in the session, the Desktop Viewer menu, minimize and restore).
   - Keyboard, once the popup is clicked: Tab reaches each button, Enter and Space press it, and Alt+D presses Done on the open reminder. In the list: arrow keys, Enter to edit, Delete to delete, Ctrl+N and Ctrl+F.
   - With two monitors at different scaling (for example 100 % and 150 %), check that the popup, list and editor are sharp and correctly sized on each, and when a window is moved between them.
7. **Appearance and accessibility:**
   - In **Settings > Appearance**, switch Theme (Match Windows, Light, Dark) and Accent color (Windows accent color, DeskReminder amber) with the list open: it should update as soon as you save. Check the editor and a dialog in each.
   - Turn on Windows high contrast: the popup switches to system colors and every window stays readable.
   - With Narrator, check that the popup's buttons, the list rows, the day toggles and the dialogs read sensible names.
