# MatboHub 0.2.18 -> the Rust build: what is still missing

Written 22 December 2026, against the WebView build at `ui/` and `src/MatboHub.Windows`.
Every row is something the old Hub does that the Rust one does not do yet, or does partly.
Status is what the code on `rust/gpui-home` actually does today, not what is planned.

## The window

| # | Old Hub (0.2.18) | Rust build | Where the old one lives |
| --- | --- | --- | --- |
| 1 | Home: billboard with arrows and dots, sections, cards | done | `ui/js/pages/home.js` |
| 2 | App page: icon, facts, notes, screenshots, version history, rollback | done - icon, facts, notes, the app's own screenshots fetched once from the catalog, install and update, the roll-back button with its second press, and a version history at the foot of the page: the newest version the catalog names with its date, the one on this machine, and the one it replaced which is still on disk, each older row carrying its own restore button behind the same second press | `ui/js/pages/detail.js` |
| 3 | Apps page: every app in one list | done - the same three groups as the WebView build, without the billboard, with the update-all and check tools | `ui/js/pages/apps.js` |
| 4 | Search box that filters | done - the box takes the keyboard, filters by name and id, Escape clears it, and both the home page and the apps page follow it | `ui/js/app.js` |
| 5 | Themes page: six palettes with previews | done - six palettes, each previewing itself, plus the accent row with its switch; the pick is remembered | `ui/js/pages/themes.js` |
| 6 | Settings: accent colour, UI size 80-125%, animation toggle, follow the system appearance | done - interface size, the animation switch, the accent (on the Themes page, where the old build kept it), the updates and reports sections, and the palette following the system until the person picks one | `ui/js/pages/settings.js` |
| 7 | Settings: update interval, channel, check now | done - the page shows the interval the refresh thread really uses, read from the same constant (five minutes), a Check now button, and the channel as two buttons: stable, the default, and beta, which adds the catalog's prerelease entries. The pick is remembered | `ui/js/pages/settings.js` |
| 8 | Settings: report switch and the send-report button | done - the button writes the report and sends it to the log worker when the build carries the report key (the same worker and the same shape the WebView build uses), and the switch under it lets a failure go by itself, with the rules written down in `mh-core::autoreport` and tested | `ui/js/pages/settings.js` |
| 9 | What's new inside the Hub, above Settings | done - the updates page, opened by the billboard's second button, listing what is waiting with the check and update-all tools | `ui/js/pages/updates.js` |
| 10 | Language switch, live, Arabic and English | done for the rail and every string the page uses; Arabic mirrors the rail | `ui/js/i18n.js` |
| 11 | Page transitions and the card-to-page morph | changed by the owner's decision - two motions only: the page transition and the small grow on hover; the staggered card entrance was removed on purpose | `ui/css/motion.css` |
| 12 | Card hover magnify | partial - the card brightens; GPUI 0.3 has no transform on a plain element (only SVG), so a true grow cannot be drawn yet; the alternatives are a lift (shadow) or a border that grows inward | `ui/css/motion.css` |
| 13 | Billboard auto-slides about every 2 seconds | done - it turns every six seconds and stops while the pointer is on it | `ui/js/pages/home.js` |

## The engine

| # | Old Hub | Rust build | Where the old one lives |
| --- | --- | --- | --- |
| 14 | Download with resume, SHA-256, unpack, swap, roll back | done (`mh-engine`, 28 tests) | `src/MatboHub.Windows/Services/DownloadEngine.cs` |
| 15 | Download split across several connections | done - pieces of 2 MB, up to 8 connections, above 4 MB; each piece resumes from its own last byte and a server without ranges falls back to one connection | `src/MatboHub.Windows/Services/DownloadService.cs` |
| 16 | Size shown before a big download starts | done - on the card, from the catalog, before the button is pressed; the line under a running download adds the speed and the time left | `ui/js/components/card.js` |
| 17 | Install into Program Files through the helper service | partial - installs into Program Files when writable, the Hub's own folder otherwise; no helper, so no elevation | `src/MatboHub.Windows/Services/HelperClient.cs` |
| 18 | Start menu shortcut, entry in Installed apps | missing | `src/MatboHub.Windows/Services/InstallService.cs` |
| 19 | Reads the apps already installed by the old Hub | done - reads its `installed.json` | `src/MatboHub.Windows/Services/InstalledStore.cs` |
| 20 | Self-update: download, close, relaunch on the new version | done - the catalog's own Hub entry, a download with the same check, a staged copy, and a swap script that outlives the process, replaces the old build, restarts it and deletes itself | `src/MatboHub.Windows/Services/AutoUpdate.cs` |
| 21 | Rollback to the previous version | done - the app page offers `Roll back to <version>` when that version is still on disk, and asks for a second press before it does it; one step back | `mh-engine::installer::roll_back` |
| 22 | Automatic error reports to the private logs repository | done - the report is written and sent on request, and when the switch is on a failure goes by itself: an install that would not install, a run that crashed, a run that never opened its window. One report per distinct failure, three a day at most, forty failures remembered for the life of the machine, and one that cannot go waits for a later start instead of being dropped | `src/MatboHub.Windows/Services/AutoReport.cs` |
| 23 | Hardware facts in the report (CPU, RAM, GPU, disk) | partial - processor, cores, memory, system version, build architecture, the disk the Hub is on with its free space, and the graphics card on Windows (read from the driver's own record); a Mac will not give up the card without an external tool, so that row says it could not be read | `src/MatboHub.Windows/Services/Hardware.cs` |
| 24 | An explanation of an error in Arabic before the report is sent | missing | `src/MatboHub.Windows/Services/ErrorExplainer.cs` |
| 25 | Crash recorded before the process ends | done - panic hook writes and syncs a crash file, plus a start marker for runs that die without a panic | - |
| 26 | Catalog read from the repository, with a signature check | done - RSA PKCS#1 v1.5 over SHA-256, the same scheme as `sign.mjs`; refuses an unsigned fetched catalog | `src/MatboHub.Windows/Services/CatalogKey.cs` |
| 27 | New apps appear without a Hub update | partial - the window now takes a fresher catalog while it is open, so a new app appears without a restart; the catalog on main is still unsigned until the next release, so a fetched copy is refused until then and the log says so | `src/MatboHub.Windows/Services/CatalogClient.cs` |

## The system

| # | Old Hub | Rust build | Where the old one lives |
| --- | --- | --- | --- |
| 28 | Tray icon that lights up on an update, keeps running when the window closes | partial - the icon is up beside the clock and its tooltip counts the updates waiting; no menu and no click yet, and closing the window still quits | `src/MatboHub.Windows/Tray.cs` |
| 29 | Native notification when something installs or an update is ready | done - posted through the system's own notification centre with the app's identity | - |
| 30 | Progress on the taskbar button / dock icon | partial - progress is on the card and in the window; GPUI exposes no window handle, so the taskbar button is not driven yet | - |
| 31 | Window position remembered, checked against the screens | done | `src/MatboHub.Windows/Services/WindowState.cs` |
| 32 | Page and scroll position restored | done | - |
| 33 | The Builder, five steps with a live log | done - read, resolve, build, package, register, with the log streamed line by line, a project folder picked with the system's own dialog, cancel that kills the build, open-the-log, and a record that survives a restart; a project's git branch is not read yet | `ui/js/pages/builder.js` |
| 34 | Owner-only features unlocked on his machine only | missing | `src/MatboHub.Windows/Services/BuilderGate.cs` |
| 35 | First run on the Mac removes the old scattered apps, keeps their data | done - `mh_platform::legacy` recognises an app by its bundle identifier, moves the `.app` to `Application Support/MatboHub/Replaced Apps`, touches no data or preferences, and moves nothing until the Hub's own copy of that app is installed and working | `mac/Sources/MatboHub/Retire.swift` |
| 36 | Only apps that fit this machine are shown | partial - filtered by the catalog's platform key, no hardware check | `src/MatboHub.Windows/Models/Registry.cs` |
| 37 | Offline: the last catalog and the installed apps still work | done - the built-in and the cached catalog work offline, and when the copy in use is one the Hub could not check (the one inside the app, or a saved copy with no signature yet) one quiet line above the page says the list may be out of date; a catalog that arrives and is accepted takes the line away | - |
| 38 | A frame log for measuring smoothness | done - the window counts its frames and keeps the gap between each two of them (the last 240); three seconds after opening the log writes the count with the middle gap, the gap nine frames in ten stay under, and the slowest, so a window that drew two frames and stopped shows one enormous gap instead of a number that looks healthy | `perf.txt` |
| 39 | Updates check every few minutes and on coming back online | done - at launch and every five minutes while open; a check that cannot reach the network is retried in thirty seconds, and a catalog that arrived but was refused waits the normal five minutes | `src/MatboHub.Windows/Services/AutoUpdateGate.cs` |

## What the Rust build adds

- One codebase for Windows and both Mac architectures, built by CI.
- The engine, the data and the motion are testable without a window (36 + 28 + 23 tests).
- A real crash file with a backtrace, and a start marker that notices a run which never opened.
- The window is fitted to the screens that exist instead of to a remembered size.
