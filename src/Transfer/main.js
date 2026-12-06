'use strict';
const { app, BrowserWindow, dialog, Menu, Tray, shell, nativeImage, ipcMain, screen, nativeTheme } = require('electron');
const { TrayHost } = require('./src/tray');
const path = require('path'), fs = require('fs');
const Log = require('./src/applog');
const { start } = require('./src/server');
const shellmenu = require('./src/shellmenu');
const { createPasteHook } = require('./src/pastehook');
const { appName } = require('./src/wintext');
const { fits } = require('./src/screens');

// A compositor that is not the stock one can keep the previous frame on screen while the
// window is resized, which shows as text drawn twice for as long as the drag lasts.
// TR_SOFT_COMPOSITE=1 draws the window in software instead of through the GPU. The copy
// itself runs in its own process and is not affected either way.
if (process.env.TR_SOFT_COMPOSITE === '1') app.disableHardwareAcceleration();

process.on('uncaughtException', e => Log.error('uncaught: ' + (e && e.stack || e)));
process.on('unhandledRejection', e => Log.error('unhandled: ' + (e && e.stack || e)));

const APP_NAME = 'Transfer';
const APP_NAME_AR = 'نقل';
const APP_NAME_EN = 'Transfer';
const TRAY = {
  ar: { open: 'فتح ', mini: 'الشكل المصغّر', pause: 'إيقاف مؤقت', resume: 'استئناف', quit: 'خروج', pickFiles: 'اختيار ملفات أو مجلدات', pickDir: 'اختيار مجلد النقل', pickFolder: 'اختيار مجلد' },
  en: { open: 'Open ', mini: 'Mini window', pause: 'Pause', resume: 'Resume', quit: 'Quit', pickFiles: 'Choose files or folders', pickDir: 'Choose the destination folder', pickFolder: 'Choose a folder' }
};
const lang = () => (Log.settings().lang === 'en' ? 'en' : 'ar');
const W_DEF = { width: 420, height: 420 }, W_MIN = { width: 380, height: 420 };
const MINI = { width: 340, height: 96 };
let win = null, mini = null, tray = null, server = null, engine = null, quitting = false;

const boundsFile = () => path.join(Log.dataDir(), 'window.json');
function readBounds() {
  try { const b = JSON.parse(fs.readFileSync(boundsFile(), 'utf8')); if (b && b.width >= W_MIN.width && b.height >= W_MIN.height) return b; } catch {}
  return null;
}
function writeBounds() {
  if (!win || win.isDestroyed() || win.isMinimized()) return;
  const b = win.getBounds();
  try { fs.mkdirSync(Log.dataDir(), { recursive: true }); fs.writeFileSync(boundsFile(), JSON.stringify(b)); } catch {}
}
function placeDefault() {
  const wa = screen.getPrimaryDisplay().workArea;
  return { x: wa.x + wa.width - W_DEF.width - 24, y: wa.y + wa.height - W_DEF.height - 24, ...W_DEF };
}

function createWindow(port) {
  // A saved position is only used while a monitor still reaches it.
  const saved = readBounds();
  const b = saved && fits(saved, screen.getAllDisplays().map(d => d.workArea)) ? saved : placeDefault();
  win = new BrowserWindow({
    ...b, minWidth: W_MIN.width, minHeight: W_MIN.height,
    frame: false, backgroundColor: '#202020', show: false, maximizable: false, fullscreenable: false,
    title: appName(Log.settings()), icon: path.join(__dirname, 'assets', 'app.png'),
    webPreferences: { preload: path.join(__dirname, 'preload.js'), contextIsolation: true, nodeIntegration: false, spellcheck: false }
  });
  win.loadURL('http://127.0.0.1:' + port + '/');
  win.once('ready-to-show', () => win.show());
  win.on('close', e => { if (!quitting) { e.preventDefault(); win.hide(); } });
  let t = null;
  const save = () => { clearTimeout(t); t = setTimeout(writeBounds, 400); };
  win.on('moved', save); win.on('resized', save);
  win.on('hide', writeBounds);
  win.on('closed', () => { win = null; });
}

function createMini() {
  if (mini && !mini.isDestroyed()) return mini;
  const wa = screen.getPrimaryDisplay().workArea;
  mini = new BrowserWindow({
    width: MINI.width, height: MINI.height, x: wa.x + wa.width - MINI.width - 24, y: wa.y + wa.height - MINI.height - 12,
    frame: false, resizable: false, alwaysOnTop: true, skipTaskbar: true, show: false,
    backgroundColor: '#202020', title: appName(Log.settings()),
    webPreferences: { preload: path.join(__dirname, 'preload.js'), contextIsolation: true, nodeIntegration: false }
  });
  mini.loadURL(server.url + '#mini');
  mini.on('close', e => { if (!quitting) { e.preventDefault(); mini.hide(); } });
  return mini;
}

function showMini() {
  createMini();
  if (win && !win.isDestroyed()) win.hide();
  mini.showInactive();
}
function expandFromMini() {
  if (mini && !mini.isDestroyed()) mini.hide();
  showWindow();
}
function showWindow() {
  if (!win || win.isDestroyed()) return createWindow(server.port);
  if (win.isMinimized()) win.restore();
  win.show(); win.focus();
}

// The icon is made in one place and owned by the host, so a rebuild (a settings change)
// replaces it instead of leaving the old one behind in the notification area.
const trayHost = new TrayHost(() => {
  const p = path.join(__dirname, 'assets', nativeTheme.shouldUseDarkColors ? 'tray-light.png' : 'tray-dark.png');
  let img = nativeImage.createFromPath(p);
  if (img.isEmpty()) img = nativeImage.createEmpty();
  const made = new Tray(img);
  const t = TRAY[lang()];
  made.setToolTip(lang() === 'ar' ? APP_NAME_AR : APP_NAME_EN);
  made.setContextMenu(Menu.buildFromTemplate([
    { label: t.open + (lang() === 'ar' ? APP_NAME_AR : APP_NAME_EN), click: showWindow },
    { type: 'separator' },
    { label: t.mini, click: showMini },
    { label: t.pause, click: () => engine && engine.pause() },
    { label: t.resume, click: () => engine && engine.resume() },
    { type: 'separator' },
    { label: t.quit, click: () => { quitting = true; app.quit(); } }
  ]));
  made.on('click', () => (win && win.isVisible() ? win.hide() : showWindow()));
  return made;
});

function buildTray() {
  tray = trayHost.build();
}

// Paths handed over by Explorer's right-click entry, or by a second launch.
function pathsFromArgv(argv) {
  const out = [];
  const skip = new Set([process.execPath, path.join(__dirname, 'main.js')]);
  for (const a of argv.slice(1)) {
    if (!a || a.startsWith('-') || a.startsWith('--')) continue;
    if (skip.has(a) || a.endsWith('electron.exe') || a.endsWith('Transfer.exe')) continue;
    if (a === '.' || a === '..') continue;
    try { if (fs.existsSync(a)) out.push(path.resolve(a)); } catch {}
  }
  return out;
}

async function handOver(paths) {
  if (!paths.length || !engine) return;
  showWindow();
  const s = Log.settings();
  await engine.addSources(paths, '');
  if (s.lastDest) engine.setDest(s.lastDest);
  Log.info(`handed over ${paths.length} path(s) from the shell`);
}

async function doPick(kind) {
  const parent = win && !win.isDestroyed() ? win : undefined;
  const T = { files: TRAY[lang()].pickFiles, dir: TRAY[lang()].pickDir, folder: TRAY[lang()].pickFolder };
  if (kind === 'srcDir') {
    const r = await dialog.showOpenDialog(parent, { title: T.folder, properties: ['openDirectory'] });
    return r.canceled ? [] : r.filePaths;
  }
  if (kind === 'dir') {
    const r = await dialog.showOpenDialog(parent, { title: T.dir, properties: ['openDirectory', 'createDirectory'] });
    return r.canceled ? null : r.filePaths[0];
  }
  const r = await dialog.showOpenDialog(parent, { title: T.files, properties: ['openFile', 'openDirectory', 'multiSelections'] });
  return r.canceled ? [] : r.filePaths;
}

if (!app.requestSingleInstanceLock()) { app.quit(); }
else {
  app.on('second-instance', (_e, argv) => { const p = pathsFromArgv(argv); if (p.length) handOver(p); else showWindow(); });
  app.whenReady().then(async () => {
    Menu.setApplicationMenu(null);
    app.setAppUserModelId('com.matbo.transfer');
    let pasteHook = null;
    const s = await start({
      pick: doPick,
      get pasteHook() { return pasteHook; },
      onSettings: () => {
        if (tray) buildTray();
        const n = appName(Log.settings());
        if (win && !win.isDestroyed()) win.setTitle(n);
        if (mini && !mini.isDestroyed()) mini.setTitle(n);
      },
      reveal: p => { try { shell.showItemInFolder(p); } catch {} },
      menu: async on => { const r = on ? await shellmenu.register(appName(Log.settings())) : await shellmenu.unregister(); const cur = Log.settings(); Log.setSettings({ contextMenu: on && r.ok }); Log.info('context menu ' + (on ? 'registered' : 'removed') + (r.ok ? '' : ' (failed)')); return r; }
    });
    server = { port: s.port, url: 'http://127.0.0.1:' + s.port + '/', srv: s.srv };
    engine = s.engine;
    pasteHook = createPasteHook({
      engine,
      log: Log,
      settings: Log.settings,
      setSetting: p => Log.setSettings(p),
      notify: () => { if (win && !win.isDestroyed()) { win.webContents.send('paste:off'); showWindow(); } }
    });
    const hookStart = pasteHook.start();
    if (!hookStart.ok) Log.info('paste hook not running: ' + hookStart.reason);
    createWindow(s.port);
    buildTray();
    const startPaths = pathsFromArgv(process.argv);
    if (startPaths.length) handOver(startPaths);
  });
  app.on('window-all-closed', () => { /* tray app: stays alive */ });
  app.on('before-quit', () => { quitting = true; trayHost.destroy(); if (engine) { engine.pause(); engine.save(true); } });
}

ipcMain.on('win:minimize', () => win && win.minimize());
ipcMain.on('win:close', () => win && win.hide());
ipcMain.on('win:mini', showMini);
ipcMain.on('win:expand', expandFromMini);
