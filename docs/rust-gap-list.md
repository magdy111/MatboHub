# MatboHub 0.2.18 -> the Rust build: what is still missing

Written 22 December 2026, against the WebView build at `ui/` and `src/MatboHub.Windows`.
Every row is something the old Hub does that the Rust one does not do yet, or does partly.
Status is what the code on `rust/gpui-home` actually does today, not what is planned.

## The window

| # | Old Hub (0.2.18) | Rust build | Where the old one lives |
| --- | --- | --- | --- |
| 1 | Home: billboard with arrows and dots, sections, cards | done | `ui/js/pages/home.js` |
| 2 | App page: icon, facts, notes, screenshots, version history, rollback | partial - icon, facts, notes, install; no screenshots, no version bar, no rollback button | `ui/js/pages/detail.js` |
| 3 | Apps page: every app in one list | done - the same three groups as the WebView build, without the billboard, with the update-all and check tools | `ui/js/pages/apps.js` |
| 4 | Search box that filters | done - the box takes the keyboard, filters by name and id, Escape clears it, and both the home page and the apps page follow it | `ui/js/app.js` |
| 5 | Themes page: six palettes with previews | done - six palettes, each previewing itself, plus the accent row with its switch; the pick is remembered | `ui/js/pages/themes.js` |
| 6 | Settings: accent colour, UI size 80-125%, animation toggle, follow the system appearance | partial - the settings page has the Interface size and the animation switch, and the accent lives on the Themes page where the old build kept it; still missing: the updates and reports sections, and follow-the-system appearance | `ui/js/pages/settings.js` |
| 7 | Settings: update interval, channel, check now | partial - the page shows the interval the refresh thread really uses, read from the same constant (five minutes) and a Check now button; the channel is shown, not switchable | `ui/js/pages/settings.js` |
| 8 | Settings: report switch and the send-report button | partial - the button writes a readable report (version, machine facts, install root, installed apps, the log tail, and the crash file when the last run died) and shows where it went; nothing sends it anywhere yet, and there is no automatic-report switch | `ui/js/pages/settings.js` |
| 9 | What's new inside the Hub, above Settings | done - the updates page, opened by the billboard's second button, listing what is waiting with the check and update-all tools | `ui/js/pages/updates.js` |
| 10 | Language switch, live, Arabic and English | done for the rail and every string the page uses; Arabic mirrors the rail | `ui/js/i18n.js` |
| 11 | Page transitions and the card-to-page morph | partial - cards and billboard animate in; no morph between pages | `ui/css/motion.css` |
| 12 | Card hover magnify | partial - the card brightens; it does not grow | `ui/css/motion.css` |
| 13 | Billboard auto-slides about every 2 seconds | missing - arrows and dots only | `ui/js/pages/home.js` |

## The engine

| # | Old Hub | Rust build | Where the old one lives |
| --- | --- | --- | --- |
| 14 | Download with resume, SHA-256, unpack, swap, roll back | done (`mh-engine`, 28 tests) | `src/MatboHub.Windows/Services/DownloadEngine.cs` |
| 15 | Download split across several connections | done - pieces of 2 MB, up to 8 connections, above 4 MB; each piece resumes from its own last byte and a server without ranges falls back to one connection | `src/MatboHub.Windows/Services/DownloadService.cs` |
| 16 | Size shown before a big download starts | done - on the card, from the catalog, before the button is pressed; the line under a running download adds the speed and the time left | `ui/js/components/card.js` |
| 17 | Install into Program Files through the helper service | partial - installs into Program Files when writable, the Hub's own folder otherwise; no helper, so no elevation | `src/MatboHub.Windows/Services/HelperClient.cs` |
| 18 | Start menu shortcut, entry in Installed apps | missing | `src/MatboHub.Windows/Services/InstallService.cs` |
| 19 | Reads the apps already installed by the old Hub | done - reads its `installed.json` | `src/MatboHub.Windows/Services/InstalledStore.cs` |
| 20 | Self-update: download, close, relaunch on the new version | missing | `src/MatboHub.Windows/Services/AutoUpdate.cs` |
| 21 | Rollback to the previous version | done - the app page offers `Roll back to <version>` when that version is still on disk, and asks for a second press before it does it; one step back | `mh-engine::installer::roll_back` |
| 22 | Automatic error reports to the private logs repository | partial - the report file is written on request, with the machine's facts and the log tail; nothing uploads it and nothing sends one by itself | `src/MatboHub.Windows/Services/AutoReport.cs` |
| 23 | Hardware facts in the report (CPU, RAM, GPU, disk) | partial - processor, cores, memory, system version and build architecture come from `mh_platform::hardware` (sysinfo, in-process); no GPU and no disk | `src/MatboHub.Windows/Services/Hardware.cs` |
| 24 | An explanation of an error in Arabic before the report is sent | missing | `src/MatboHub.Windows/Services/ErrorExplainer.cs` |
| 25 | Crash recorded before the process ends | done - panic hook writes and syncs a crash file, plus a start marker for runs that die without a panic | - |
| 26 | Catalog read from the repository, with a signature check | done - RSA PKCS#1 v1.5 over SHA-256, the same scheme as `sign.mjs`; refuses an unsigned fetched catalog | `src/MatboHub.Windows/Services/CatalogKey.cs` |
| 27 | New apps appear without a Hub update | partial - the window now takes a fresher catalog while it is open, so a new app appears without a restart; the catalog on main is still unsigned until the next release, so a fetched copy is refused until then and the log says so | `src/MatboHub.Windows/Services/CatalogClient.cs` |

## The system

| # | Old Hub | Rust build | Where the old one lives |
| --- | --- | --- | --- |
| 28 | Tray icon that lights up on an update, keeps running when the window closes | partial - the icon is up beside the clock and its tooltip counts the updates waiting; no menu and no click yet, and closing the window still quits | `src/MatboHub.Windows/Tray.cs` |
| 29 | Native notification when something installs or an update is ready | missing - GPUI can post one, nothing does | - |
| 30 | Progress on the taskbar button / dock icon | missing - progress is on the card only | - |
| 31 | Window position remembered, checked against the screens | done | `src/MatboHub.Windows/Services/WindowState.cs` |
| 32 | Page and scroll position restored | done | - |
| 33 | The Builder, five steps with a live log | missing | `ui/js/pages/builder.js` |
| 34 | Owner-only features unlocked on his machine only | missing | `src/MatboHub.Windows/Services/BuilderGate.cs` |
| 35 | First run on the Mac removes the old scattered apps, keeps their data | done - `mh_platform::legacy` recognises an app by its bundle identifier, moves the `.app` to `Application Support/MatboHub/Replaced Apps`, touches no data or preferences, and moves nothing until the Hub's own copy of that app is installed and working | `mac/Sources/MatboHub/Retire.swift` |
| 36 | Only apps that fit this machine are shown | partial - filtered by the catalog's platform key, no hardware check | `src/MatboHub.Windows/Models/Registry.cs` |
| 37 | Offline: the last catalog and the installed apps still work | partial - the built-in and cached catalog work offline; nothing says the list is old | - |
| 38 | A frame log for measuring smoothness | missing | `perf.txt` |
| 39 | Updates check every few minutes and on coming back online | done - the Hub checks at launch, every five minutes while it is open, and every thirty seconds after a check that could not reach the network, which is how it notices the connection coming back | `src/MatboHub.Windows/Services/AutoUpdateGate.cs` |

## What the Rust build adds

- One codebase for Windows and both Mac architectures, built by CI.
- The engine, the data and the motion are testable without a window (36 + 28 + 23 tests).
- A real crash file with a backtrace, and a start marker that notices a run which never opened.
- The window is fitted to the screens that exist instead of to a remembered size.
