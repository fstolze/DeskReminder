# Citrix compatibility test report (M0)

Records the phase-zero results required by [specification §5](specification.md#5-citrix-compatibility-phase-zero-gate). M0 passes only when C-01 to C-06 pass on the target workstation, or when you accept a documented fallback.

**Overall status:** Passed, as reported by the user on 2026-12-15. The M0 gate is accepted, but no logs back it up (see [Decision](#decision)).

## Environment

The values below were detected by the prototype on the development machine on 2026-12-15. Confirm or replace them with the target workstation's values. The prototype logs these details at startup.

| Item | Value |
|---|---|
| Windows edition / build | Core 26H2, build 26300.10251 *(confirm)* |
| Citrix Workspace version | Citrix Workspace 2508 (25.8.0.71) *(confirm)* |
| Citrix mode | *(desktop viewer full-screen / windowed / seamless apps)* |
| Displays and scaling | DISPLAY1 3000×2000 @ 200%; DISPLAY2 (primary) 3840×2160 @ 150%; DISPLAY3 3840×2160 @ 150% *(confirm)* |
| Citrix full-screen spans | *(which displays the remote session covers)* |
| Managed or personal device | *(managed / personal; any app restrictions)* |
| Prototype version | 0.0.1 (commit *…*) |

## How to run a test

1. Build and start the prototype: `dotnet run --project poc/DeskReminder.Poc`. Or run `poc/publish.ps1`, copy `artifacts/poc/DeskReminder.Poc.exe` to the test machine and run it there.
2. Pick the delay, the monitor and the compatibility mode, then click **Schedule test popup**.
3. Switch to the scenario under test (Notepad, Citrix windowed, Citrix full-screen…) and keep typing.
4. When the popup appears, note whether it's visible, whether your typing continued, and whether **Done** works.
5. Each run is written to `%LOCALAPPDATA%\DeskReminder\poc-logs\poc-YYYYMMDD.log`. It records the delay from the due time, the foreground window before and after the popup appeared, and visibility checks at 0.25 s, 1 s, 2 s, 5 s, 15 s, 30 s and 60 s (VISIBLE / PARTLY OBSCURED / OBSCURED, plus which window covers it). Paste the relevant lines below.

Run C-02 to C-05 **at least five times per applicable mode**.

## Results

| Test | Mode(s) | Runs passed | Visible ≤ 2 s | Focus kept | Stays visible | Done works | Result | Notes |
|---|---|---|---|---|---|---|---|---|
| C-01 Normal desktop | active | not recorded | | | | | Pass (user-reported) | |
| C-02 Citrix windowed | active | not recorded | | | | | Pass (user-reported) | |
| C-03 Citrix full-screen, single display | active, primary | not recorded | | | | | Pass (user-reported) | |
| C-04 Multi-monitor Citrix | active, primary, all | not recorded | | | | | Pass (user-reported) | |
| C-05 Z-order stability (60 s typing / window changes) | active | not recorded | | | | | Pass (user-reported) | |
| C-06 Lifecycle (monitor reconnect, desktop switch, lock/resume with overdue alert) | active | not recorded | | | | | Pass (user-reported) | |

The individual checks, run counts and modes weren't recorded.

If a test fails with compatibility mode off, repeat it with **compatibility mode on** and record both results.

## Development observations

- **2026-12-15. Focus fix.** In the first build, popups took keyboard focus even though they're shown without activation. The cause is WinForms' `Form.TopMost`, which applies topmost with `SetWindowPos` without `SWP_NOACTIVATE`. The fix uses only the `WS_EX_TOPMOST` window style. After the fix, a run with all three monitors left the foreground window (Citrix Desktop Viewer) unchanged, and all popups were VISIBLE 5/5 and topmost at 0.25 s and 2 s. This was a quick development check, not a formal C-0x run. The Citrix window state (full-screen or windowed) wasn't recorded.
- **Known cosmetic issue.** A popup created on a monitor whose scaling differs from the primary monitor's (200% vs 150%) receives several DPI-change notifications while it's being created, then settles. It hasn't caused any visible problem.

## Log excerpts

None. The only prototype log on the development machine (`poc-20261215.log`) has the three development runs from 16:34–16:35 described above, and nothing from the formal tests.

## Decision

**2026-12-15. M0 gate accepted by the user (project owner).** The user reported that all compatibility tests passed and asked to treat C-01 to C-06 as passed and proceed to M1.

Limitations of this record:
- No log excerpts, run counts, Citrix mode or display topology were captured for the formal tests, so this isn't the evidence §5's pass gate asks for.
- The only logged evidence is the single development check above: focus kept and popup fully visible over Citrix Desktop Viewer on three monitors, in an unrecorded window state.
- If a Citrix visibility or focus problem appears later, re-run the relevant C-0x test with the prototype and record the log here before changing the window design.
