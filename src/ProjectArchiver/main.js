'use strict';
const { app, BrowserWindow, dialog, Menu, Tray, Notification, nativeImage, shell } = require('electron');
const path = require('path');
const os = require('os');
const { start } = require('./src/server');

// Everything this app writes on a machine lives in one folder: the Chromium profile,
// settings.json, the log and the auto-report queue. Nothing goes to Program Files,
// the registry, a service or a scheduled task.
const dataRoot = process.env.LOCALAPPDATA || path.join(os.homedir(), '.local', 'share');
app.setPath('userData', path.join(dataRoot, 'ProjectArchiver'));

// No background networking and no spellcheck: the only request this app makes on its
// own is the log report in src/applog.js, to the Worker named there.
app.commandLine.appendSwitch('disable-background-networking');
app.commandLine.appendSwitch('disable-component-update');
const { titles, words } = require('./src/dialogtext');
async function pick(kind) {
  const win = BrowserWindow.getAllWindows()[0];
  const T = titles(Log.settings())[kind];
  let r;
  if (kind === 'project') r = await dialog.showOpenDialog(win, { title: T, properties: ['openFile'], filters: [{ name: 'Premiere Pro, After Effects, DaVinci Resolve', extensions: ['prproj', 'aep', 'aepx', 'drp'] }] });
  else if (kind === 'zip') r = await dialog.showOpenDialog(win, { title: T, properties: ['openFile'], filters: [{ name: 'Project Archive', extensions: ['zip'] }] });
  else if (kind === 'dir') r = await dialog.showOpenDialog(win, { title: T, properties: ['openDirectory', 'createDirectory'] });
  else { const s = await dialog.showSaveDialog(win, { title: T, defaultPath: 'Project.pa.zip', filters: [{ name: 'Project Archive', extensions: ['zip'] }] }); return s.canceled ? null : s.filePath; }
  return r.canceled ? null : r.filePaths[0];
}
const Log = require('./src/applog');
process.on('uncaughtException', e => { Log.error('uncaught: ' + (e && e.stack || e)); });
process.on('unhandledRejection', e => { Log.error('unhandled: ' + (e && e.stack || e)); });
if (!app.requestSingleInstanceLock()) app.quit();

// One window, one tray icon, one quit path. Closing the window puts the app in the tray so a
// running archive is never killed by a click on the X; quitting goes through the tray menu.
let win = null;
let tray = null;
let quitting = false;
const iconPath = path.join(__dirname, 'assets', 'app.png');

function showWindow() {
  if (!win || win.isDestroyed()) return;
  if (win.isMinimized()) win.restore();
  if (!win.isVisible()) win.show();
  win.focus();
}

function notify({ title, body }) {
  try {
    if (!Notification.isSupported()) return;
    const n = new Notification({ title: title || '', body: body || '', icon: iconPath });
    n.on('click', showWindow);
    n.show();
  } catch (e) { Log.warn('notification failed: ' + e.message); }
}

// The tray hint is shown once per machine, the first time the window goes to the tray.
function trayHint() {
  try {
    if (Log.settings().trayHintShown) return;
    Log.setSettings({ trayHintShown: true });
    const w = words(Log.settings());
    notify({ title: w.trayHintTitle, body: w.trayHintBody });
  } catch (e) { Log.warn('tray hint failed: ' + e.message); }
}

function makeTray() {
  try {
    let img = nativeImage.createFromPath(iconPath);
    if (!img.isEmpty()) img = img.resize({ width: 16, height: 16 });
    tray = new Tray(img);
    const w = words(Log.settings());
    tray.setToolTip(w.window);
    tray.setContextMenu(Menu.buildFromTemplate([
      { label: w.trayShow, click: showWindow },
      { type: 'separator' },
      { label: w.trayQuit, click: () => { quitting = true; app.quit(); } }
    ]));
    tray.on('click', showWindow);
  } catch (e) { Log.warn('tray failed: ' + e.message); tray = null; }
}

// Opening and revealing are the only things this app hands to Windows. The page may only ask
// for the project the last restore produced (the server checks that), and for one fixed link.
const openPath = p => shell.openPath(p).then(err => ({ ok: !err, error: err || '' })).catch(e => ({ ok: false, error: e.message }));
const showItem = async p => { shell.showItemInFolder(p); return { ok: true }; };
const openExternal = async url => { try { await shell.openExternal(url); return { ok: true }; } catch (e) { return { ok: false, error: e.message }; } };

app.whenReady().then(async () => {
  Menu.setApplicationMenu(null);
  const { port } = await start({ pick, notify, openPath, showItem, openExternal });
  win = new BrowserWindow({ width: 1100, height: 760, minWidth: 820, minHeight: 600, backgroundColor: '#202020', title: titles(Log.settings()).window, icon: iconPath, autoHideMenuBar: true, webPreferences: { preload: path.join(__dirname, 'preload.js'), spellcheck: false } });
  win.loadURL('http://127.0.0.1:' + port + '/');
  win.on('close', e => {
    if (quitting || !tray) return;
    e.preventDefault();
    win.hide();
    trayHint();
  });
  makeTray();
});
app.on('second-instance', showWindow);
app.on('before-quit', () => { quitting = true; });
app.on('window-all-closed', () => { if (!tray) app.quit(); });
