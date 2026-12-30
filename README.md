# Ready Bill Reminder

A compact Windows bill reminder that lives in the system tray. It glows when a bill needs attention, so a reminder is hard to miss.

**GitHub:** https://github.com/seenixh/ReadyBillReminder · **Download:** [latest release](https://github.com/seenixh/ReadyBillReminder/releases/latest)

- **Left pane:** **Due now** (bills whose reminder has started, plus anything due today or overdue) with a **Pay** button. Below it, **Upcoming**: each bill shows "Due in N days · date", plus "Paid $X on date" if it was paid in the last month. It sorts by date due, date paid, or name, and the button next to the sort flips the order. Drag the divider to resize the left side; double-click it to reset.
- **Right pane:** a month calendar with every bill on its due date: paid (✓ green), due or overdue (amber/red), and future repeats (gray).
- **Tray:** minimize or close the window and it keeps running in the tray. The icon pulses **amber** when bills are due and **red** when one is overdue (or just turns that color, if you switch the flashing off). Right-click it and choose **Dismiss glow**.
- **Desktop widget:** a small **Bills due** card on the desktop, with the bills due in the next 30 days and a mini calendar.
- **A little celebration:** optionally, confetti, fireworks or another short animation (with its own sound, if you like) plays each time you mark a bill paid.
- **Backups and export:** daily automatic backups to a folder you choose, plus export and restore of everything in one file.

## Screenshots

![The main window: bills due now, upcoming bills and a month calendar](docs/screenshots/main-window.png)

<table>
  <tr>
    <td align="center" valign="top" width="36%">
      <img src="docs/screenshots/widget.png" alt="The desktop widget in the Black &amp; gold theme: bills due, the next 30 days and a mini calendar"><br>
      <sub>The desktop widget (Black &amp; gold theme)</sub>
    </td>
    <td align="center" valign="top">
      <img src="docs/screenshots/mark-paid.png" alt="Mark as paid, with the amount due already filled in"><br>
      <sub>Mark as paid, with the amount due filled in</sub><br><br>
      <img src="docs/screenshots/settings.png" alt="Settings, open at the Reminders page"><br>
      <sub>Settings</sub>
    </td>
  </tr>
</table>

![The main window in the Black & gold theme](docs/screenshots/main-window-black-gold.png)

<sub>The bills in these screenshots are made-up examples.</sub>

## Install

1. Download **`ReadyBillReminder-Setup-<version>.exe`** from the [latest release](https://github.com/seenixh/ReadyBillReminder/releases/latest) and run it. It installs just for you (no administrator prompt) into `%LOCALAPPDATA%\Programs\Ready Bill Reminder` and adds a Start menu entry.
2. From then on it starts quietly in the tray each time you sign in to Windows (you can turn this off in Settings › General).
3. **Recommended:** Windows 11 hides new tray icons. Open **Settings › Personalization › Taskbar › Other system tray icons** and turn **Ready Bill Reminder** on so the glow is always visible. The app has a button for this.

A portable `ReadyBillReminder.exe` is also attached to each release; it is a single self-contained file (no .NET install needed).

### Updates

The app checks GitHub for a new release about once a day. Settings › **Updates** shows your version and when it last checked; you can check right away there, read what's new, and download and install a new version with one click, or skip it.

With **Install updates by themselves** on (the default), a new version is downloaded in the background and checked: its size and SHA-256 must match what GitHub published for it, and it must be a newer Ready Bill Reminder. It then goes in with nothing shown, either once the PC has been left alone for a few minutes with no Ready Bill Reminder window open or when you exit the app. The app comes back in the tray, and the desktop widget returns. If an update ever doesn't go in, the app says so once and tries again by itself a day later. With the setting off, a message in the tray and a bar in the main window tell you about a new version, and nothing is downloaded until you choose to. An installed copy updates with the release's installer; the portable `ReadyBillReminder.exe` replaces itself. Your bills and settings are kept either way.

The update check is a plain, anonymous request to the public GitHub API; nothing about you or your bills is sent.

### Uninstall

**Settings › Apps › Installed apps › Ready Bill Reminder › Uninstall.** Your bills are left in `%APPDATA%\BillReminder` in case you reinstall; delete that folder to remove them too.

## Using it

| To… | Do this |
|---|---|
| Add a bill | **Add bill** (or Ctrl+N), or click a calendar day › *Add a bill due this day* |
| Set the reminder | *Notify me*: **N days before** the due date, or pick the reminder **date** directly. Optionally tick **At a set time** (otherwise your default time, 9:00 AM, is used). The dialog spells out exactly when you'll be reminded and the next few due dates. |
| Repeat | One time, Weekly, Bi-weekly, Monthly, Every 2 months, Yearly, or Custom (every N days/weeks/months/years) |
| Mark paid | **Pay** on a bill that's due (it shows "✓ Mark paid" when you point at it), or right-click / **⋯** on any bill. Enter the amount paid (optional; it starts with the amount due, if you entered one on the desktop widget) and the date. Repeating bills move to their next due date. |
| See payment history | Click a bill in **Upcoming**: it opens to list every date you paid it and the amount (if entered). Click it again or press Esc to close. |
| Undo a payment | Right after marking paid, click **Undo** on the green bar at the top. Later: open the bill's history and click **Undo** next to the latest payment, or right-click › **Undo paid status**. |
| Stop paying a bill | Right-click (or ⋯) › **Hide**, or **Hide** in the Edit window. Hidden bills keep their history but never remind you and leave Due now and the calendar. Tick **Show hidden bills** under Upcoming to see them, then right-click › **Unhide**. |
| Fix a mistake | Right-click › **Edit** or **Delete** |
| Stop the glow | Right-click the tray icon › **Dismiss glow**. It comes back with that bill's next reminder. To stop the flashing for good, untick **Settings › Reminders › Flash the icon in the system tray while a bill is due**: the icon then stays still, orange while a bill is due and red when one is overdue. |
| Desktop widget | Shows the bills due with **Pay** buttons. Point at one and a **Due** button appears next to **Pay**: click it to type what you owe this time (say, this month's credit card statement) and press Enter (Esc cancels). The amount then shows next to **Pay** in the bill's color, **Pay** fills it in as the amount paid, and it's added to the widget's total; click the amount to change it, or clear it to remove it. It applies only to that due date: once it's paid, next time starts fresh. Then **Next 30 days**: every other bill due within 30 days, soonest first. Two show at first: drag the small bar under the list to show more or fewer (always whole bills), or all the way up to hide it (drag it back down, or use **⋯ › Show next 30 days**, to bring it back). Scroll with the mouse wheel or the scroll bar's arrows to see the rest, one bill at a time, and point at one to see its amount. Its outline turns amber/red when bills are due/overdue. Drag to move, double-click to open the app, ⋯ for options. The calendar button opens a mini month calendar (blue dot = unpaid bill that day, black dot = paid; point at a date to list its bills). Sizes: Small, Medium (default), Large, Extra large. It sits behind your apps (Win+D shows it) unless you click the **pin** button on it (or choose **Keep on top** in its ⋯ menu); the pin turns blue while it's kept on top. Turn it on/off from the tray menu or **Settings › Desktop widget**. |
| Celebrate a payment | **Settings › Paid animation**: tick **Play an animation when I mark a bill paid**, then pick one: Confetti, Fireworks, Coin shower, "Paid" stamp, Balloons, Check mark, or Surprise me (a different one each time). **Speed**: Normal, Fast (1.5×) or Faster (2×). **Where**: Full screen, or Only inside the app or widget (just the window you marked it paid in: the main window, the widget or the reminder pop-up). Tick **Play a sound with it** for its matching sound (cannon pops and a party horn, whistling rockets and bangs, a cash register and clinking coins, a stamp's thud, a little chime tune, a "ding-ding"). **Preview** plays it right away with the options chosen. Clicks always go straight through it. |
| Back up automatically | **Settings › Backup & data**: tick **Back up my data automatically every day**, **Choose…** a folder (another drive or a synced folder such as OneDrive is safest), set the time, and how many backups to keep (30 by default; older ones are deleted). The first backup is made as soon as you save. If the PC is off or asleep at backup time, it backs up when it's back. If a backup fails (say, an unplugged drive), the tray says so and it tries again every hour. **Back up now** makes one on the spot. |
| Export, or move to another PC | In **Settings › Backup & data**, **Export data…** saves your bills, payment history and settings to one file. **Restore from file…** loads an export, a backup or a `bills.json` in place of what's in the app. It asks first and saves your current data as a copy in the data folder. Window positions and the backup settings of the PC you restore on are kept. |
| See or save the logs | **Settings › Logs** shows the newest entries (tick **Only errors and warnings** for just the problems). **Save logs…** asks where to save, then puts the logs and what a problem report needs (the app's and Windows' versions, the settings that matter) into one text file there. That's all it does: nothing is sent anywhere. **Show log file** opens the folder the log is in. Personal details are masked (see [Your data](#your-data)). |
| Find a setting | **Settings** (the gear in the main window, or the tray menu) has seven pages, listed on the left: **General** (theme, start-up, tray), **Reminders**, **Desktop widget**, **Paid animation**, **Backup & data**, **Logs**, and **Updates**. Ctrl+Tab goes to the next page. Nothing changes until you click **Save** (the theme previews right away; **Cancel** puts it back). |
| Change the look | **Settings › General › Theme**: Light, Light gray, Medium gray, Dark gray, Dark, or Black & gold. The change shows as soon as you pick one; **Cancel** puts the old theme back. |

## Why the reminders can be trusted

- **Clock-based, not timer-based.** Every 15 seconds (and right after waking from sleep, unlocking, a clock or time-zone change, or any edit) the app asks *"what should be showing right now?"*. Sleep, hibernate, and long uptimes can't make it drift.
- **Missed reminders are caught up.** If the PC was off when a reminder was due, it appears as soon as the app starts. Each reminder is recorded on disk so it is shown once, not repeated after a restart.
- **Daily nudges until paid** (Settings › Reminders). When this is off, you're still reminded once more on the due date.
- **A pop-up that stays put.** Windows notifications can be swallowed by Do Not Disturb/Focus. The corner pop-up stays until you close it.
- **Correct dates.** A bill due on the 31st comes back to the 31st after February. Feb 29 is handled. Every edit re-checks the schedule.
- **Starts with Windows** and only one copy runs at a time (a second launch just opens the first).
- **Safe saving.** Every change is written to disk immediately and atomically, so a crash or power cut can't corrupt the file. The previous version is kept as `bills.json.bak`, plus a dated copy for each of the last 30 days. A damaged file is recovered automatically from the newest good backup.

## Your data

Everything is in `%APPDATA%\BillReminder\` (Settings › Backup & data › *Open data folder*):

- `bills.json`: your bills, payments, and settings (plain JSON)
- `bills.json.bak`, `backups\`: automatic backups
- `bills.before-restore-<date>.json`: what was in the app before each **Restore from file**
- `log.txt`, `log.txt.old`: the log: errors and crashes with their details, warnings, and what the app was doing. Personal details are masked as they're written: user, PC and account names, email and IP addresses, and folders (`C:\…\*.json`). Your bills' names and amounts are never in it. A log left by a version before 1.8.0 is masked the first time a newer one starts.

The daily backups you turn on in Settings go to the folder you choose, named `ReadyBillReminder-backup-<date>-<time>.json`. Backups and exports use the same format as `bills.json`, so any of them can be restored.

## Building from source

Requires the .NET 10 SDK and, for the installer, [Inno Setup 6](https://jrsoftware.org/isdl.php).

```powershell
dotnet test                                                    # dates, reminders, storage, releases, logs
powershell -ExecutionPolicy Bypass -File tools\publish.ps1     # tests, the .exe, the installer and its checksum in dist\
dotnet run --project src\BillReminder.App -- --data-dir .\sample-data   # try it on a separate data folder
```

`--data-dir <folder>` runs a separate copy with its own data, and it never registers itself to start with Windows, which makes it handy for testing. `--tray` starts hidden in the tray.

To try updates without touching a real install, build a test installer (`tools\publish.ps1 -TestInstaller`, or `ISCC.exe /DAppVersion=<v> /DTestBuild installer\ReadyBillReminder.iss`). It installs as "Ready Bill Reminder Test", adds no startup entry, and starts the app only for a `/DATADIR="<folder>"` test copy. A copy with `--data-dir` also reads `READYBILL_TEST_API` (a stand-in for GitHub's latest-release URL, such as a local server on 127.0.0.1), `READYBILL_TEST_VERSION` (the version it acts as) and `READYBILL_TEST_QUICK=1` (checks and quiet moments in seconds instead of hours and minutes). These are ignored without `--data-dir`.

### Making a release

1. Bump `<Version>` in `src/BillReminder.App/BillReminder.App.csproj`.
2. Run `tools\publish.ps1`.
3. Create a GitHub release tagged `v<version>` and attach the three files from `dist\`: `ReadyBillReminder-Setup-<version>.exe`, its `.sha256`, and `ReadyBillReminder.exe`, with those names (installed copies update with the installer, portable ones with the `.exe`, and versions before 1.7.0 check the `.sha256`). Copies pick it up within a day.

### Icon

The icon (a gold calendar page with a black header and a black "$", standing on its own with no tile or border) is drawn in code in `src/BillReminder.App/Services/IconFactory.cs`, which also makes the tray icon and its glow. After changing it, regenerate the program icon with `dotnet run --project tools/IconTool -- ico src/BillReminder.App/Assets/app.ico`.

### Paid animations

The animations are drawn in code in `src/BillReminder.App/Celebrations/`, and their sounds are made in code too (`src/BillReminder.Core/Sounds.cs`), so there are no image or audio files. Each animation lists the moments its sounds belong to (a rocket bursting, a coin landing), so they stay in step at any speed. To check them without clicking through the app, `dotnet run --project tools/AnimationPreview -- <output folder> [width] [height]` saves, per animation, a sheet of snapshots, its sound as a `.wav`, and a picture of the sound's loudness over time, and prints how long a frame and the sound take to make. Use a small size such as `320 300` to see how they look inside the widget.

## Project layout

```
src/BillReminder.Core/    Platform-neutral logic: bills, recurrence math, reminder rules, JSON storage, backups and export, release parsing, the log and its masking
src/BillReminder.App/     Windows app (WPF): windows, dialogs, tray icon and glow, scheduler, startup, updater, paid animations
tests/                    xUnit tests for the core
installer/                Inno Setup script
tools/                    publish.ps1 (release build), IconTool (draws app.ico and icon previews), AnimationPreview (animation snapshots)
design/                   icon option sheets
```

## Android later

`BillReminder.Core` has no Windows dependencies, so an Android app (.NET MAUI) can reuse the same bill, recurrence, and reminder logic and the same `bills.json` format. Android needs its own delivery mechanism for dependable alerts: exact alarms (`AlarmManager.setExactAndAllowWhileIdle`), a boot receiver that re-schedules after a restart, and a high-priority notification channel.

## Contributors

- **seenixh**: creator and maintainer.
- **Claude** (Anthropic's AI model, working in Claude Code): co-developer of the app's design, code, tests and documentation.
