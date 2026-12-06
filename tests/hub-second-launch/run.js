// A second launch of the Hub must bring the running window forward, not open a second Hub and
// not exit silently. This checks the wiring: the copy that loses the lock asks, the copy that
// owns it listens and raises the window, and neither path can raise a window from a start
// with Windows (--tray), which is meant to stay out of the way.
const fs = require("fs");
const path = require("path");

const root = path.join(__dirname, "..", "..", "src", "MatboHub.Windows");
const app = fs.readFileSync(path.join(root, "App.xaml.cs"), "utf8");
const si = fs.readFileSync(path.join(root, "Services", "SingleInstance.cs"), "utf8");
const problems = [];

if (!/Local\\MatboHub\.Raise/.test(si)) problems.push("SingleInstance.cs: the event is not per user session");

const lose = app.slice(app.indexOf("if (!TakeSingleInstance())"), app.indexOf("InstallService.AdoptIfInstallerCopy"));
if (!/SingleInstance\.Raise\(\)/.test(lose)) problems.push("App.xaml.cs: the copy that loses the lock never asks the running one");
if (!/--tray/.test(lose)) problems.push("App.xaml.cs: a start with Windows would raise a window");
if (!/Environment\.Exit\(0\)/.test(lose)) problems.push("App.xaml.cs: the second copy does not leave");

const listenAt = app.indexOf("SingleInstance.Listen");
const win = app.slice(listenAt, app.indexOf("InstallService.AdoptIfInstallerCopy"));
if (!/TryEnqueue\(ShowMainWindow\)/.test(win)) problems.push("App.xaml.cs: the window is not raised on the UI thread");
const uiAt = app.indexOf("DispatcherQueue.GetForCurrentThread");
if (uiAt < 0 || uiAt > listenAt) problems.push("App.xaml.cs: the UI queue is not captured before the listener starts");

if (!/SingleInstance\.Stop\(\)/.test(app)) problems.push("App.xaml.cs: the listener is not stopped on shutdown");
if (!/TryOpenExisting/.test(si)) problems.push("SingleInstance.cs: asking a copy that is not running must not throw");
if (!/IsBackground = true/.test(si)) problems.push("SingleInstance.cs: the listener would keep the process alive");

// An update must not pop a window the user had put away: the hand-off reads the tray state, passes
// --tray to the launcher, and the launcher passes it on to the new copy (and to a restore).
const handoff = app.slice(app.indexOf("public static bool StartUpdateHandoff"), app.indexOf("private static void ApplyStateOverride"));
if (!/IsInTray\(\)/.test(handoff)) problems.push("App.xaml.cs: the update hand-off never reads the tray state");
if (!/if \(inTray\) startInfo\.ArgumentList\.Add\("--tray"\)/.test(handoff)) problems.push("App.xaml.cs: the launcher is not told the Hub was in the tray");
if (!/Array\.Exists\(args, a => a\.Equals\("--tray"/.test(app)) problems.push("App.xaml.cs: the launcher mode does not read --tray");
const ul = fs.readFileSync(path.join(root, "Services", "UpdateLauncher.cs"), "utf8");
if ((ul.match(/if \(tray\) startInfo\.ArgumentList\.Add\("--tray"\)/g) || []).length < 2) problems.push("UpdateLauncher.cs: the new copy or the restored copy would open a window from the tray");
if (!/Main is null \|\| !Main\.AppWindow\.IsVisible/.test(app)) problems.push("App.xaml.cs: the tray state is not the window being out of sight");

if (problems.length) { console.error("FAIL\n  " + problems.join("\n  ")); process.exit(1); }
console.log("ok: a second launch raises the running window");
