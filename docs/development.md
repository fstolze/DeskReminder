# Development

## Build and test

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

## Repository layout

| Path | Contents |
|---|---|
| `src/DeskReminder.Core` | Reminder model, recurrence and DST rules, alert states and scheduling policy. No UI or Windows dependencies; the clock is injected, so time-based behavior is fully testable. |
| `src/DeskReminder.Infrastructure` | JSON storage with atomic writes and backup recovery, Start with Windows registration, the diagnostic log, and `ReminderService`, the app's single update loop (saves before showing, handles lock, resume and clock changes). |
| `src/DeskReminder.Windows` | The tray app, `DeskReminder.exe`: the tray icon (a WinForms NotifyIcon, as WPF has none), single instance, Windows events, and wiring for the WPF windows. |
| `src/DeskReminder.Ui` | All of the user interface in WPF: the alert popup, the reminder list, the editor, settings, messages and the tray menu. |
| `tests/DeskReminder.Tests` | Unit and integration tests for Core and Infrastructure, and the view logic of the WPF windows. |
| `scripts/` | Release packaging and release-notes scripts. |
| `poc/DeskReminder.Poc`, `poc/DeskReminder.WpfPoc` | The prototypes that tested popup behavior over Citrix, first in WinForms, then in WPF. They aren't part of the app. |

The popup must stay on top of full-screen Citrix without taking keyboard focus. How that works, and why it's done the way it is, is described in the comments of `src/DeskReminder.Ui/AlertPopup.xaml.cs` and in the WPF prototype's [test notes](../poc/DeskReminder.WpfPoc/TESTING.md).

## Packaging

```powershell
./scripts/publish-release.ps1
```

This runs the tests, then writes `artifacts/release/DeskReminder-<version>-win-x64.zip` and `SHA256SUMS.txt`. The zip holds the self-contained `DeskReminder.exe` (about 165 MB, as .NET and WPF are included) and the install guide, limitations, changelog and license. Building the same commit again produces an identical exe. The script only writes local files.

## Continuous integration

`.github/workflows/ci.yml` runs on every push to `main` and every pull request: a locked restore, a Release build with warnings treated as errors, the tests, and the release package. The package is kept for 14 days as a build artifact that only people with access to the repository can download.

## Releasing

1. **Run the hands-on checks** in [acceptance.md](acceptance.md) and record the results.
2. **Set the version** in `src/DeskReminder.Windows/DeskReminder.Windows.csproj`, and in `CHANGELOG.md` replace `Unreleased` with the release date (`YYYY-MM-DD`). Commit and push.
3. **Tag the release and push the tag**, for example:

   ```powershell
   git tag v1.0.0
   ```

   ```powershell
   git push origin v1.0.0
   ```

4. **Review the draft.** `.github/workflows/release.yml` checks that the tag matches the project version and that the changelog section is dated, then builds, tests and packages. It creates a **draft** GitHub release with the zip, the checksums and notes taken from the changelog. Versions with a suffix, such as `0.2.0-beta.1`, are marked as pre-releases.
5. **Publish it** by opening the draft on GitHub, checking it and clicking **Publish release**. While the repository is private, only people with access to it can see or download the release.
