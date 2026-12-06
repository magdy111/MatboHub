// Two copies of Video Assets on one machine write the same index file, so one of them loses the
// other's notes and favourites. This checks the wiring that stops the second copy: it takes the
// lock before anything is read or written, it asks the running copy for the window, and the copy
// that owns the lock raises its window on the UI thread.
const fs = require("fs");
const path = require("path");

const root = path.join(__dirname, "..", "..", "src", "VideoAssets");
const app = fs.readFileSync(path.join(root, "App.xaml.cs"), "utf8");
const win = fs.readFileSync(path.join(root, "MainWindow.xaml.cs"), "utf8");
const si = fs.readFileSync(path.join(root, "Services", "SingleInstance.cs"), "utf8");
const problems = [];

const takeAt = app.indexOf("SingleInstance.Take()");
const loadAt = app.indexOf("Workspace.Load()");
if (takeAt < 0) problems.push("App.xaml.cs: nothing stops a second copy");
if (loadAt >= 0 && takeAt > loadAt) problems.push("App.xaml.cs: the lock is taken after the settings and the index are read");
if (!/SingleInstance\.Raise\(\)/.test(app)) problems.push("App.xaml.cs: the second copy does not ask for the window");
if (!/Environment\.Exit\(0\)/.test(app)) problems.push("App.xaml.cs: the second copy does not leave");

const listenAt = app.indexOf("SingleInstance.Listen");
if (listenAt < 0) problems.push("App.xaml.cs: the running copy never listens");
if (!/TryEnqueue\(\(\) => Main\?\.BringForward\(\)\)/.test(app)) problems.push("App.xaml.cs: the window is not raised on the UI thread");
const uiAt = app.indexOf("DispatcherQueue.GetForCurrentThread");
if (uiAt < 0 || uiAt > listenAt) problems.push("App.xaml.cs: the UI queue is not captured before the listener starts");
if (!/SingleInstance\.Stop\(\)/.test(app)) problems.push("App.xaml.cs: the lock and the listener are not released on shutdown");
if (!/public void BringForward\(\)/.test(win)) problems.push("MainWindow.xaml.cs: there is no way to bring the window forward");

if (!/Local\\VideoAssets\.SingleInstance/.test(si)) problems.push("SingleInstance.cs: the lock is not per user session");
if (!/AbandonedMutexException/.test(si)) problems.push("SingleInstance.cs: a copy that crashed would lock the app out");
if (!/TryOpenExisting/.test(si)) problems.push("SingleInstance.cs: asking a copy that is not running must not throw");
if (!/IsBackground = true/.test(si)) problems.push("SingleInstance.cs: the listener would keep the process alive");

if (problems.length) { console.error("FAIL\n  " + problems.join("\n  ")); process.exit(1); }
console.log("ok: one Video Assets at a time, and the second launch raises the window");
