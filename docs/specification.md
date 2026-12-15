# DeskReminder — Product and Technical Specification

| Version | Date | Status |
|---|---|---|
| v0.1 | 15 December 2026 | Proposed for implementation • Windows desktop utility |

> Converted from `DeskReminder_Specification.docx` (v0.1). This Markdown file is now the source of truth; record changes in this file and its git history.

## Contents

1. [Product definition](#1-product-definition)
2. [Functional requirements and interaction](#2-functional-requirements-and-interaction)
3. [Scheduling and persistence semantics](#3-scheduling-and-persistence-semantics)
4. [Technical architecture](#4-technical-architecture)
5. [Citrix compatibility: phase-zero gate](#5-citrix-compatibility-phase-zero-gate)
6. [Acceptance tests and implementation plan](#6-acceptance-tests-and-implementation-plan)

---

## 1. Product definition

**Purpose.** Provide a small, local Windows application that schedules reminders and presents persistent, conspicuous popups over the user's current applications, especially a Citrix Workspace remote desktop session. It must not depend on Windows toast notifications or software installed inside the remote session.

**Primary user scenario.** While working in a full-screen Citrix session on a Windows host, the user schedules a reminder for a break, meeting, task or follow-up. At the due time, a local popup appears on the intended display, remains until acknowledged or snoozed, and does not divert ongoing keyboard input by default.

### Scope and priorities

| Priority | Scope |
|---|---|
| **P0 — MVP** | One-time reminders, relative timers, daily/weekday/weekly recurrence, persistent topmost popups, snooze and dismiss, tray operation, local storage, missed-reminder recovery, Windows startup option, monitor selection. |
| **P1 — enhancement** | Restricted natural-language quick entry, richer recurrence (selected days and intervals), optional sound, configurable snooze presets, reminder history and import/export. |
| **Out of scope** | Cloud sync, accounts, mobile clients, calendar integration, remote-session agents, AI services, enterprise policy bypass, alarms while the host is off or asleep. |

### Success criteria

- A due reminder becomes visible within 2 seconds on an awake, unlocked host under normal load; timing is measured from the scheduled instant to initial display.
- The popup stays visible until explicit acknowledgement or snooze; it never silently expires.
- Default presentation does not steal focus. The user can interact with the popup deliberately and return to the previous task normally.
- The user's actual full-screen and multi-monitor Citrix configuration passes the compatibility gate in [section 5](#5-citrix-compatibility-phase-zero-gate) before implementation is expanded.
- No external service, network connection, administrator privilege or remote Citrix installation is required for ordinary operation, subject to corporate endpoint policy.

> **Decision boundary.** DeskReminder is a working name. Windows 11 x64, native .NET/WinForms, local-only storage and the defaults below are proposed, not yet user-approved. Full-screen Citrix visibility is a feasibility requirement, not a verified capability.

---

## 2. Functional requirements and interaction

| ID | Requirement (P0 unless noted) |
|---|---|
| FR-01 | Create, edit, disable, enable and delete reminders. Title required (1–200 characters); optional note (up to 2,000 characters). Validate before saving. |
| FR-02 | Support absolute local date/time and relative countdown (1 minute to 365 days), plus daily, weekdays (Mon–Fri) and weekly recurrence. Show next occurrence before saving. |
| FR-03 | Show upcoming reminders in ascending due-time order, with title, next time, recurrence and enabled state. Provide a quick "New reminder" action. |
| FR-04 | At due time, show a native topmost window, with title, note if present, scheduled time, Snooze and Done. Closing the popup must not silently acknowledge it. |
| FR-05 | Default snooze presets: 5, 10, 15, 30 and 60 minutes. Done completes only the current occurrence, not the recurring reminder. |
| FR-06 | Minimize or close the management window to the tray. Tray menu: New reminder, Upcoming reminders, Settings, Exit. Explicit Exit warns that alerts stop until restarted. |
| FR-07 | Offer monitor choice: active (foreground window at trigger time), primary or all displays. Fallback to cursor monitor, then primary, if needed. All-display mode mirrors a single occurrence; actions apply to all copies. |
| FR-08 | Recover pending reminders after restart, session unlock or sleep/resume. Show overdue status and coalesce recurring missed occurrences per [section 3](#3-scheduling-and-persistence-semantics). |
| FR-09 | Provide an opt-in Start with Windows setting and a "Test popup" action that schedules an alert 15 seconds later. Display the actual startup status. |
| FR-10 | **P1:** quick entry supports deterministic phrases such as "in 20 minutes", "tomorrow at 9 AM" and "weekdays at 12 PM". Always preview resolved time and recurrence; ambiguous input requires correction. No external AI. |

### UI behavior

**Management window.** Compact native list with New, Edit, Delete, Enable/Disable and Settings. A reminder editor presents title, note, schedule type, date/time or interval, recurrence, and a next-occurrence preview. Confirmation is required for deleting a reminder with an active alert.

**Reminder popup.** Centered within the chosen monitor's usable work area; resizable or scrollable for long notes. High contrast, readable at common DPI scales, accessible control labels and keyboard navigation once explicitly focused. Do not auto-focus, inject keystrokes or simulate mouse clicks. Escape/close hides neither the pending alert nor the reminder without an explicit action; a close request directs the user to Snooze or Done.

**Concurrent alerts.** One popup container per targeted monitor; present pending occurrences in due-time order with an alert count. Allow each occurrence to be acted on individually; no silent loss or automatic dismissal.

---

## 3. Scheduling and persistence semantics

### Time and recurrence rules

| Case | Proposed behavior |
|---|---|
| Absolute one-time | Resolve the selected local date/time to a UTC instant on save. Keep that instant if the host time zone changes. Reject ambiguous input until resolved; explicitly show the chosen offset for ambiguous times. |
| Relative timer / snooze | Compute a UTC due instant from the current instant plus duration. Persist it so restart does not reset the countdown. |
| Recurring schedule | Store local wall-clock time, recurrence rule and creation time zone ID. Keep it anchored to that zone even if the host travels; display the effective host-local next time. |
| DST spring forward | For a recurring time that does not exist, shift to the first valid local time after the gap. For a one-time input, reject and request a valid time. |
| DST fall back | For recurrence, use the earlier of the two UTC instants, once per scheduled local date. For one-time input, require explicit selection of the offset. |
| Overdue one-time | On startup/resume/unlock, present immediately (when interactive), with original due time and overdue label. |
| Overdue recurrence | Coalesce missed instances of each reminder into one pending alert, recording the most recent scheduled time and missed count; calculate future occurrences from the original rule, not the acknowledgement time. |
| Snoozed recurrence | Snooze only the current pending alert; the base recurrence is unchanged. If a later scheduled instance arrives while one remains pending, merge it into that reminder's pending alert without resetting the snooze; retain missed count. |
| Clock/time-zone change | Re-evaluate deadlines, recompute next recurrence using its stored zone, and reconcile persisted occurrence identifiers. Never replay acknowledged instances just because the clock moved backward. |

### State model

**Reminder definition:** `Enabled ↔ Disabled → Deleted`.

**Scheduled occurrence:** `Scheduled → Pending → Acknowledged`, or `Pending → Snoozed → Pending`.

```mermaid
stateDiagram-v2
    [*] --> Scheduled
    Scheduled --> Pending : due
    Pending --> Acknowledged : Done
    Pending --> Snoozed : Snooze
    Snoozed --> Pending : snooze expires
    Acknowledged --> [*]
```

On restart, restore durable pending and snoozed states. Disabling or deleting a reminder cancels future occurrences and, after confirmation, any active/snoozed occurrence. Editing a schedule affects future occurrences; confirm cancellation of any existing pending occurrence before applying.

**Delivery guarantee.** Persist occurrence identity and pending state before showing an alert. Persist Done/Snooze before removing its popup. On abnormal termination, a pending alert may reappear; no claim of exactly-once rendering across a crash. Do not mark delivery as complete merely because a window was shown.

**Lock and sleep.** Do not display reminder contents on the secure lock screen. Alerts due while unavailable remain pending and are reconciled when the interactive desktop becomes available. No automatic wake-from-sleep or power-on behavior in MVP.

---

## 4. Technical architecture

### Components and boundaries

| Component | Responsibility |
|---|---|
| `DeskReminder.Core` | Pure reminder model, recurrence calculation, occurrence state machine, scheduler policy and clock abstraction (`TimeProvider`). No WinForms dependency. |
| `DeskReminder.Infrastructure` | Versioned JSON repository, atomic writes, recovery/backup, startup registration and optional local diagnostics. |
| `DeskReminder.Windows` | .NET 10 LTS WinForms executable; editor, list, tray, popup presenter, monitor/DPI handling, Windows lifecycle and Win32 interop. |
| `DeskReminder.Tests` | Unit tests for Core, persistence and recovery tests; Windows-only integration and manual Citrix compatibility tests. |

**Scheduling implementation.** Use an in-process scheduler with a single serialized command/event loop and a bounded periodic reconciliation (e.g. 1 second while active). Trigger reconciliation on startup, resume, unlock and relevant clock changes. UI updates must be marshaled to the UI thread. Avoid timer-per-reminder designs and busy polling. Inject a clock for deterministic tests; use UTC for deadlines and local wall time for recurrence calculations.

**Data model.**

- **Reminder:** UUID, title, note, enabled, schedule type, `dueUtc` or recurrence rule, `timeZoneId`, `createdUtc`/`updatedUtc`.
- **Occurrence:** UUID or deterministic key (reminder ID + scheduled UTC instant), `dueUtc`, state, `snoozeUntilUtc`, `missedCount`, `lastScheduledUtc` and `acknowledgedUtc`.
- **Settings:** `schemaVersion`, `startupEnabled`, `monitorMode`, `snoozePresets`, `popupPlacement`, `compatibilityMode`.

Store timestamps in ISO 8601 and validate IDs, timestamps, enums and field lengths.

**Persistence.** Store under `%LOCALAPPDATA%\DeskReminder\` (`state.json` and last-known-good backup). Write to a temporary file on the same volume, flush and atomically replace; retain a valid backup. Serialize all mutations. If primary state is corrupt, recover from backup and notify the user. If both are invalid, preserve files, show an actionable error and do not silently reset. Failed saves leave existing state intact. Bound history retention (default 30 days for completed records; preserve a durable recurrence watermark to prevent replays).

### Nonfunctional requirements

- Single instance per interactive user, using an appropriate per-user/session mutex and a second-launch activation signal.
- Local-only by default; no network calls, telemetry, embedded browser, secrets, hooks into Citrix or external reminder services. Avoid logging reminder content; diagnostics are opt-in and bounded.
- Per-monitor DPI awareness; support mixed 100–200% DPI and display reconnects. Use standard Windows accessibility and high-contrast behavior.
- Target idle CPU under 1% and working set under 100 MB on a representative Windows 11 host; measure rather than assume. Handle 1,000 stored reminders without noticeable UI lag.
- Publish a self-contained win-x64 release; no administrator rights for per-user operation where allowed. Portable executable plus optional current-user startup registration. Build and test with pinned SDK/dependencies; publish SHA-256 checksum and document signing status. Respect endpoint software policy.

---

## 5. Citrix compatibility: phase-zero gate

### Window management design

Use a native owned/unowned top-level alert window as appropriate for the WinForms tray application. Set topmost status via WinForms `TopMost` and, where necessary, Win32 `SetWindowPos(HWND_TOPMOST)` with `SWP_NOACTIVATE`. Show without activation by default (e.g. `ShowWithoutActivation` and suitable window styles). Clicking an alert should allow ordinary interaction without injecting input into the remote session.

Windows topmost ordering is not an absolute guarantee over other topmost applications, exclusive full-screen surfaces, secure desktops or endpoint restrictions. Citrix may reassert its own Z-order or alter monitor layout. Do not promise universal compatibility.

### Proof of concept (build first)

Implement a minimal C# WinForms tray/test utility with a 15-second delayed popup, a monitor selector, Done button, and local timestamped diagnostics. Test ordinary topmost/no-activation behavior first. If needed, evaluate a bounded compatibility mode that reasserts topmost position without activation at show time and on a small number of retries (e.g. 250 ms, 1 s, 2 s); stop on acknowledgement or session unavailability. No indefinite Z-order contest, Citrix process manipulation, keyboard hooks, privilege escalation or policy circumvention.

| Test | Procedure / expected result |
|---|---|
| C-01 Normal desktop | Switch to Notepad or browser; popup visible within 2 s, no keyboard focus loss. |
| C-02 Citrix windowed | Use Citrix in a window; alert appears over remote content, dismisses locally. |
| C-03 Citrix full-screen | Test single display; alert visible, persistent and locally actionable. Remote typing continues until user clicks alert. |
| C-04 Multi-monitor Citrix | Full-screen across the actual two displays, if configured; test active, primary and all-display modes; correct placement and shared acknowledgement. |
| C-05 Z-order stability | Continue typing and changing remote windows for 60 s; alert remains visible. Repeat while changing active local/remote window. |
| C-06 Lifecycle | Disconnect/reconnect monitor, switch between Citrix and local desktop, and resume/unlock with an overdue test alert. Reposition/recover correctly. |

**Pass gate.** Run C-01 through C-06 on the target Windows/Citrix workstation (record Windows build, Workspace version, display topology and DPI). For C-02–C-05, perform at least five successful repeated triggers per applicable mode; verify focus preservation, persistence and correct dismissal. Record actual results in the repository.

**Failure gate.** If full-screen compatibility fails, record whether the alert is obscured, displaced or inaccessible. Evaluate supported Citrix windowed mode or permitted display configuration as a fallback. Do not proceed to a full build on the premise that compatibility is proven. Obtain the user's agreement if a fallback changes the core experience.

---

## 6. Acceptance tests and implementation plan

### Release acceptance matrix

| ID | Acceptance test |
|---|---|
| A-01 | Create, edit, disable, re-enable and delete all MVP schedule types; verify next due time and persisted state after restart. |
| A-02 | Schedule a 1-minute timer and multiple simultaneous alerts; each becomes visible within 2 s on an awake, unlocked host; none is lost or auto-dismissed. |
| A-03 | Snooze, restart, then wait for the persisted deadline; alert returns. Done clears only that occurrence; a recurring definition remains enabled. |
| A-04 | Use injected clock to test weekdays, weekly rules, DST gap/overlap, time-zone travel and backward clock changes; results match section 3 without replay. |
| A-05 | Sleep, lock or terminate app across due time; resume/start restores one-time and coalesced recurring alerts; no content shown on lock screen. |
| A-06 | Crash/fail during persistence, corrupt primary JSON, recover backup; invalid state is never silently replaced. Completed records are not replayed during ordinary restart. |
| A-07 | Verify tray behavior, explicit Exit, startup enable/disable, single instance and portable launch on a clean supported host. |
| A-08 | Execute C-01–C-06 on the target environment; document outcomes. Verify mouse and keyboard interaction, mixed-DPI layout and local-only alert handling. |
| A-09 | Verify no network traffic during ordinary operations, no sensitive text in diagnostics, and no elevation required where policy permits. Measure idle resource use and behavior with 1,000 reminders. |
| A-10 | **P1 only:** exercise quick-entry grammar, invalid/ambiguous times, custom recurrence and optional history/export; preview must agree with scheduler. |

### Delivery milestones

| Milestone | Exit criteria |
|---|---|
| M0 — feasibility | Minimal popup POC; Citrix test report; user accepts verified behavior or documented fallback. |
| M1 — core | Reminder model, recurrence engine, persistence and recovery; deterministic automated tests pass. |
| M2 — MVP UI | Tray, management/editor, popup, snooze and monitor settings; lifecycle handling and integration tests pass. |
| M3 — release | Acceptance matrix passes; self-contained Windows release, checksum, README, installation/uninstallation guide and limitations. |
| M4 — optional | P1 enhancements only after MVP use and explicit prioritization. |

**Repository deliverables.** Solution and project sources, unit/integration tests, pinned SDK configuration, CI build/test workflow on Windows, specification, Citrix test report, release packaging script, README and changelog. Proposed open-source license: MIT, subject to confirmation. Do not publish binaries or create a public repository without explicit approval.

### Open decisions

- Confirm managed versus personal workstation restrictions.
- Exact Citrix mode/version and monitor configuration.
- Whether to enable sound or auto-start by default (both proposed off).
- Whether recurrence should stay anchored to its creation time zone (proposed) or follow local time while traveling.

Phase zero is mandatory before treating Citrix support as established.
