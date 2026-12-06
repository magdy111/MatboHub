// TR_SOFT_COMPOSITE: the window is drawn in software only when the variable asks for it, and
// the request is made before the app is ready (Electron ignores it after that).
const fs = require('fs'), path = require('path'), os = require('os');
const { execFileSync } = require('child_process');

const __path = require('path'), __fs = require('fs');
const __root = process.env.TR_ROOT || __path.join(__dirname, '..', '..');
const __name = __path.basename(__filename);
const MAIN = process.env.SC_MAIN || __path.join(__dirname, '..', '..', 'main.js');

function run(env) {
  const out = execFileSync(process.execPath, ['-e', `
    const Module = require('module');
    const seq = [];
    const noop = () => {};
    const fakeApp = {
      requestSingleInstanceLock: () => true,
      on: noop, quit: noop, setAppUserModelId: noop,
      getPath: () => ${JSON.stringify(os.tmpdir())},
      getAppPath: () => ${JSON.stringify(path.dirname(MAIN))},
      disableHardwareAcceleration: () => seq.push('disableHardwareAcceleration'),
      whenReady: () => { seq.push('whenReady'); return new Promise(() => {}); },
      isPackaged: false, getVersion: () => '1.0.4'
    };
    const fake = {
      app: fakeApp,
      BrowserWindow: class { constructor() { this.webContents = { send: noop, on: noop }; } on() {} loadURL() {} once() {} isDestroyed() { return false; } show() {} hide() {} setTitle() {} },
      dialog: { showOpenDialog: async () => ({ canceled: true, filePaths: [] }) },
      Menu: { setApplicationMenu: noop, buildFromTemplate: () => ({}) },
      Tray: class { setToolTip() {} setContextMenu() {} on() {} destroy() {} },
      shell: { showItemInFolder: noop, openExternal: noop },
      nativeImage: { createFromPath: () => ({ isEmpty: () => true, resize: () => ({ isEmpty: () => true }) }) },
      ipcMain: { on: noop, handle: noop },
      screen: { getPrimaryDisplay: () => ({ workArea: { x: 0, y: 0, width: 1920, height: 1080 }, scaleFactor: 1 }) },
      nativeTheme: { shouldUseDarkColors: true },
      Notification: class { show() {} }
    };
    const orig = Module._load;
    Module._load = function (req) { if (req === 'electron') return fake; return orig.apply(this, arguments); };
    process.env.TR_DATA = require('fs').mkdtempSync(require('path').join(require('os').tmpdir(), 'sc-'));
    try { require(${JSON.stringify(MAIN)}); } catch (e) { seq.push('threw: ' + e.message); }
    process.stdout.write(JSON.stringify(seq));
  `], { env: { ...process.env, ...env }, maxBuffer: 1 << 24 }).toString();
  return JSON.parse(out);
}

const off = run({ TR_SOFT_COMPOSITE: '' });
const on = run({ TR_SOFT_COMPOSITE: '1' });
const out = [];
const ok = (n, c, extra = '') => out.push(`${c ? 'PASS' : 'FAIL'}  ${n}${extra ? '  [' + extra + ']' : ''}`);

ok('without the variable the GPU path is left alone', !off.includes('disableHardwareAcceleration'), off.join(' > '));
ok('with the variable the window is drawn in software', on.includes('disableHardwareAcceleration'), on.join(' > '));
ok('the request comes before the app is ready', on.indexOf('disableHardwareAcceleration') > -1 && on.indexOf('disableHardwareAcceleration') < on.indexOf('whenReady'), on.join(' > '));
ok('nothing throws while loading the app', !on.some(s => s.startsWith('threw')) && !off.some(s => s.startsWith('threw')), on.filter(s => s.startsWith('threw')).join(''));

console.log(out.join('\n'));
const bad = out.filter(l => l.startsWith('FAIL')).length;
console.log(bad ? `\n${bad} FAILED` : '\nall passed');
process.exit(bad ? 1 : 0);
