# WPF popup prototype: test steps

This prototype checks whether the redesigned popup, rebuilt in WPF, behaves like the WinForms popup tested in M0.
It must appear on top of full-screen Citrix Workspace without taking keyboard focus.

Build it with `poc\publish-wpf.ps1`, which writes `artifacts\wpf-poc\DeskReminder.WpfPoc.exe`.
Or run it from `poc\DeskReminder.WpfPoc\bin\Debug\net10.0-windows\`.

The log is at `%LOCALAPPDATA%\DeskReminder\poc-logs\wpf-poc-YYYYMMDD.log`. It records window classes and process
names only, never window titles. Key lines:

- `foreground after show: ... (focus preserved)`: the popup appeared without taking focus.
  `** FOCUS TAKEN BY POPUP **` is a failure.
- `probe ...: VISIBLE 5/5`: nothing covers the popup. `OBSCURED` or `PARTLY OBSCURED` names the window that covers it.
- `re-asserted topmost after foreground -> ...`: another window came to the front, and the popup was put back
  on top without being activated.

## Tests

| # | Steps | Pass when |
|---|---|---|
| W-1 | Schedule a popup with 1 reminder, 15 s. Switch to full-screen Citrix and keep typing. | The popup appears over Citrix. Your typing still goes to Citrix. The log says `focus preserved` and `VISIBLE`. |
| W-2 | As W-1, then click inside the Citrix session after the popup appears. Use the default options. | The popup stays visible, as the WinForms popup does. Probes stay `VISIBLE`. |
| W-3 | Open the Citrix Desktop Viewer menu while a popup is showing, then close it. | The popup comes back on top. The log shows `re-asserted topmost`, then a `VISIBLE` probe. With "Re-assert topmost" unticked, it stays hidden. |
| W-4 | Schedule 8 reminders. Click a compact row, use the snooze icon menu, use Done on rows, use "3 more" and "Snooze all". | Each action logs `SNOOZED` or `DONE`. The popup shrinks, stays centered, and closes after the last reminder. |
| W-5 | With reminders open, click the popup's X or press Alt+F4. | The popup stays open and the footer explains why. The log shows `close request blocked`. |
| W-6 | On a second monitor with a different scaling (for example 100% and 150%), use "Show on: Active window's monitor" with Citrix on each monitor. | The popup appears on the monitor Citrix is on, sharp and correctly sized. |
| W-7 | Choose "Topmost via: WPF Topmost property" and repeat W-1. | For comparison only: shows whether WPF's own Topmost property takes focus. |
| W-8 | Turn on Windows high contrast, then schedule a popup. | The popup uses the system high-contrast colors and stays readable. |

The defaults match the WinForms popup as closely as WPF allows:

- Win32 topmost.
- Hidden caption: the window keeps `WS_CAPTION` (style `0x16C80000`, the same as WinForms), and its content covers the frame.
- WPF's hidden owner window.
- Re-assert on, and compatibility mode off.

## Results

2026-12-16, reported by the user on their Citrix setup:

- **Working inside a full-screen Citrix session:** the popup stays visible with both the WPF prototype and the
  WinForms app. This is the key requirement, and it passes.
- **Opening the Citrix Desktop Viewer menu (overlay):** the popup is hidden with both. It's a known limitation and
  isn't specific to WPF.
- **With "Re-assert topmost" on:** the popup comes back after the Desktop Viewer menu is used. It's now on by
  default, and the real app should do the same.

The first version of this prototype had no caption at all. Citrix covered it when someone clicked into the session,
and the WinForms popup doesn't have that problem. "Window frame: No caption" brings that version back for comparison.
