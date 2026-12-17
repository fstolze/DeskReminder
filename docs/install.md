# Installing DeskReminder

DeskReminder is a single portable program, `DeskReminder.exe`. It needs no installer, no administrator rights and no separate .NET installation. Everything it stores stays in your own user profile.

## Requirements

- Windows 10 or 11, 64-bit (x64). Developed and tested on Windows 11.
- Your organization's software policy must allow running an unsigned program from your user folders. Some managed PCs block this (for example with AppLocker or Windows Defender Application Control). If yours does, ask your IT team before going further.

## Install

1. **Get the package.** It's a file named `DeskReminder-<version>-win-x64.zip`, with a `SHA256SUMS.txt` file next to it.
2. **Check the download** (recommended). In PowerShell, in the folder with the zip, run the command below and compare the result with the zip's line in `SHA256SUMS.txt`. They must match exactly.

   ```powershell
   (Get-FileHash .\DeskReminder-1.0.0-win-x64.zip -Algorithm SHA256).Hash.ToLower()
   ```

3. **Unzip it to a folder you'll keep**, for example `%LOCALAPPDATA%\Programs\DeskReminder`. Avoid Downloads or the Desktop, because Start with Windows stops working if you later move or delete the program.
4. **Run `DeskReminder.exe`.** The program isn't code-signed, so Windows SmartScreen may show "Windows protected your PC". Choose **More info**, then **Run anyway**, but only if the file came from a source you trust and its checksum matched.
5. **The amber clock icon** appears in the notification area (it may be under the **^** arrow; you can drag it onto the taskbar to keep it visible), and the reminder list opens.

## First steps

1. **Check that popups work** in your setup. Open **Settings** and click **Test popup in 15 seconds**, then switch to the app you normally work in (for example, full-screen Citrix) and keep typing. The popup should appear on top without interrupting your typing. Click **Done**.
2. **If the popup gets hidden** behind Citrix or another full-screen app, turn on **Re-assert the on-top position** in Settings and test again.
3. **Choose where popups appear**: on the monitor you're working on (the default), on the primary monitor, or on all monitors.
4. **Turn on Start with Windows** in Settings so reminders keep working after you restart the PC. Settings shows the real status, including when startup was turned off in Task Manager.

## Update to a new version

1. Right-click the tray icon and choose **Exit**.
2. Replace `DeskReminder.exe` in your install folder with the new one.
3. Start it again. Your reminders and settings are kept, because they're stored separately from the program.

If you put the new version in a different folder, open **Settings**. It will say that Windows starts another copy; tick **Start DeskReminder when I sign in** to switch startup to the new location.

## Uninstall

1. Open **Settings**, untick **Start DeskReminder when I sign in to Windows**, and click **OK**.
2. Right-click the tray icon and choose **Exit**.
3. Delete the folder that contains `DeskReminder.exe`.
4. To also delete your reminders, settings and logs, delete `%LOCALAPPDATA%\DeskReminder`. This can't be undone.

If you deleted the program before turning off startup, remove the leftover startup entry with:

```powershell
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'DeskReminder' -ErrorAction SilentlyContinue
```

DeskReminder makes no other changes to your system.

## What DeskReminder stores, and where

| What | Where |
|---|---|
| Reminders and settings | `%LOCALAPPDATA%\DeskReminder\state.json` |
| Previous good copy (used to recover if the main file is damaged) | `%LOCALAPPDATA%\DeskReminder\state.backup.json` |
| Damaged files that were set aside, if any | `%LOCALAPPDATA%\DeskReminder\state.corrupt-<time>.json` |
| Diagnostic log (only if you turn it on; at most 7 files of 1 MB; no reminder text) | `%LOCALAPPDATA%\DeskReminder\logs\` |
| Start with Windows entry (only if you turn it on) | `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run`, value `DeskReminder` |

DeskReminder makes no network connections and sends no data anywhere.

## Command-line options

| Option | Effect |
|---|---|
| `--tray` | Start hidden in the tray (Start with Windows uses this). |
| `--test-popup SECONDS` | Show a test popup after the given number of seconds. |
| `--data-dir PATH` | Run a separate copy with its own reminders, settings and logs in `PATH`, alongside your normal copy. Meant for testing. Start with Windows isn't available for such a copy. |

Starting DeskReminder while it's already running opens the reminder list of the running copy.
