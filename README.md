# DeskReminder

**Reminders you can't miss, even in full-screen Citrix.**

DeskReminder is a small Windows app that lives in your notification area. When a reminder is due, a bright popup appears on top of whatever you're working in, including a full-screen Citrix Workspace session. It doesn't steal your keyboard, so your typing keeps going where you meant it to. It stays until you snooze it or mark it done.

<p align="center"><img src="docs/images/popup.png" alt="A DeskReminder popup with four reminders: an overdue one shown in full with snooze buttons and Done, and three more as compact rows" width="420"></p>

Everything stays on your PC: no account, no internet connection, no administrator rights.

## What it does

- **Popups you can't miss, that don't interrupt.** They appear on top of every window, including full-screen apps and Citrix, without taking keyboard focus.
- **Nothing slips away.** A reminder stays until you choose **Snooze** or **Done**; closing the popup doesn't dismiss it. When several are due, they share one popup, with the most urgent one in front.
- **Easy to set up.** Once at a date and time, after a countdown, or repeating on the days you pick. Quick picks fill in common times, and you can type times the way you think of them: "930", "2:15 PM" or "9p".
- **Catches up after breaks.** Reminders missed while your PC was asleep, locked or off appear when you're back, marked overdue.
- **Gets daylight saving right.** Repeating reminders keep their time across clock changes.
- **Fits your Windows.** Light or dark, with your Windows accent color.

## Get started

1. **Download** `DeskReminder-<version>-win-x64.zip` from this repository's **Releases** page.
2. **Unzip it** to a folder you'll keep, for example `Documents\DeskReminder`, and run `DeskReminder.exe`. Nothing else needs installing. Windows may show a SmartScreen warning the first time, because the program isn't code-signed.
3. **Look for the clock** in the notification area next to the time. It may be hidden under the **^** arrow; drag it onto the taskbar to keep it in view.
4. **Check that popups work for you.** Right-click the clock, choose **Test popup in 15 seconds**, and switch to the app you normally work in, for example full-screen Citrix. Keep typing: the popup should appear on top without interrupting you.
5. **Start with Windows:** turn it on in **Settings**, so your reminders run whenever you're signed in.

The [install guide](docs/install.md) also covers checking the download, updating and uninstalling.

## Using DeskReminder

### Your reminders

Double-click the clock to open your reminders. They're grouped by when they're next due, and anything coming up within the hour is highlighted. Search finds reminders by title or note.

<p align="center"><img src="docs/images/list.png" alt="The reminder list in dark mode, with reminders grouped under Today, Tomorrow and Later" width="640"></p>

Double-click a reminder (or press Enter) to edit it. Use its **⋯** button or right-click it to pause, resume or delete it. Closing the window keeps DeskReminder running in the background.

### Creating a reminder

Choose **New reminder** (or press Ctrl+N), give it a title and, if you like, a note. Then pick when it should appear:

- **Once:** a date and time.
- **Countdown:** in so many days, hours and minutes, for example "in 15 minutes".
- **Repeat:** on the days of the week you tick, with shortcuts for weekdays, weekends or every day.

Before you save, the editor shows exactly when the reminder will next appear.

<p align="center"><img src="docs/images/editor.png" alt="The reminder editor set to repeat on Monday, Wednesday and Friday at 6:30 PM" width="420"></p>

### When a reminder is due

- **Snooze** with one click (5 minutes, 15 minutes or 1 hour), or choose **More** for other times. **Snooze all** pushes back every reminder in the popup at once.
- **Done** finishes that reminder. A repeating one carries on as scheduled.
- **Several reminders** share one popup: the most urgent in full, the others as rows you can click to open.
- **Move the popup** by dragging its top row.
- A reminder turns red as **overdue** once it has waited more than 5 minutes.

### The tray menu and settings

<img src="docs/images/tray-menu.png" alt="The tray menu: Upcoming reminders, New reminder, Settings, Test popup in 15 seconds, and Exit" width="220" align="right">

Right-click the clock for the menu. **Exit** stops DeskReminder and asks first, because reminders won't appear until you start it again.

In **Settings** you can choose:

- **Popups:** which monitor they appear on (the one you're working on, the primary one, or all of them).
- **Appearance:** light, dark or matching Windows, and the accent color.
- **Startup:** start DeskReminder when you sign in.
- **Diagnostics:** an optional log for troubleshooting, which never contains your reminder text.

If popups ever get hidden behind a full-screen app, turn on **Re-assert the on-top position** in Settings.

<br clear="right">

## Good to know

- **Your PC needs to be on, awake and signed in** with DeskReminder running for reminders to appear. Anything missed while it wasn't is shown when you're back.
- **No window can be guaranteed to stay above every other.** DeskReminder works hard to stay on top, and it has been tested over full-screen Citrix. The [known limitations](docs/limitations.md) explain the edge cases.
- **Your data stays on your PC,** in `%LOCALAPPDATA%\DeskReminder`. Every change is saved straight away, with a backup copy. If the file is ever damaged, DeskReminder restores the backup rather than starting over empty.
- **DeskReminder makes no network connections** and sends no data anywhere.

## More information

- [Install, update and uninstall](docs/install.md), including [command-line options](docs/install.md#command-line-options)
- [Known limitations](docs/limitations.md)
- [Changelog](CHANGELOG.md)
- [Development](docs/development.md): building from source, the code layout, packaging and releasing
- [Release acceptance checks](docs/acceptance.md) and the [product specification](docs/specification.md)

## License

DeskReminder is released under the [MIT License](LICENSE). Copyright (c) 2026 Frank Stolze.
