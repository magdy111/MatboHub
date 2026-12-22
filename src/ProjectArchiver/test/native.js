// The native side of the app: the tray notification after a run, and the two things the
// restore page may hand to Windows (open the restored project, show it in Explorer).
// Runs against the real server with stand-ins for Electron, so it needs no desktop.
const fs = require('fs'), path = require('path'), os = require('os'), assert = require('assert'), http = require('http');
const t = fs.mkdtempSync(path.join(os.tmpdir(), 'pn-'));
process.env.LOCALAPPDATA = t;
process.env.PA_DATA = path.join(t, 'data');
process.env.PA_ENDPOINT = 'https://127.0.0.1:9';
const { start } = require('../src/server'), mk = require('./make-sample'), Log = require('../src/applog');
const s = mk(path.join(t, 'Doc'), 5, 0, 0);

const notes = [], opened = [], shown = [], links = [];
const stub = {
  pick: async k => ({ project: s.proj, save: path.join(t, 'Doc.pa.zip'), zip: path.join(t, 'Doc.pa.zip'), dir: path.join(t, 'Out') })[k],
  notify: n => notes.push(n),
  openPath: async p => { opened.push(p); return { ok: true, error: '' }; },
  showItem: async p => { shown.push(p); return { ok: true }; },
  openExternal: async u => { links.push(u); return { ok: true }; }
};

const ask = (port, p, body) => new Promise((res, rej) => {
  const data = body == null ? '' : JSON.stringify(body);
  const r = http.request({ host: '127.0.0.1', port, path: p, method: body == null ? 'GET' : 'POST', headers: { 'x-app-token': TOKEN, 'content-type': 'application/json', 'content-length': Buffer.byteLength(data) } },
    x => { let b = ''; x.on('data', c => b += c); x.on('end', () => { let j = {}; try { j = JSON.parse(b); } catch {} res({ status: x.statusCode, body: j }); }); });
  r.on('error', rej); r.end(data);
});
let TOKEN = '';

(async () => {
  const { srv, port } = await start(stub);
  // The token is not handed out by the server: the page gets it inside the HTML it is served.
  const page = await new Promise(res => { http.get({ host: '127.0.0.1', port, path: '/' }, r => { let b = ''; r.on('data', c => b += c); r.on('end', () => res(b)); }); });
  const m = page.match(/window\.__APP_TOKEN=("(?:[^"\\]|\\.)*")/);
  TOKEN = m ? JSON.parse(m[1]) : '';
  assert(TOKEN, 'the page carries the token');

  // Nothing has been restored yet: opening is refused rather than opening some other file.
  let r = await ask(port, '/api/open-project', {});
  assert.equal(r.status, 400, 'no project to open yet');

  // Archive, then restore, and the finish notification carries the numbers.
  await ask(port, '/api/archive', { project: s.proj, out: path.join(t, 'Doc.pa.zip'), verify: true, level: 0 });
  await new Promise(res => setTimeout(res, 1500));
  assert(notes.length >= 1, 'a notification after the archive');
  assert(/Doc\.pa\.zip/.test(notes[0].body), 'the notification names the archive: ' + notes[0].body);
  assert(/5/.test(notes[0].body), 'and the file count: ' + notes[0].body);

  await ask(port, '/api/restore', { zip: path.join(t, 'Doc.pa.zip'), dest: path.join(t, 'Out'), onConflict: 'ask' });
  await new Promise(res => setTimeout(res, 1500));
  assert(notes.length >= 2, 'a notification after the restore');
  assert(/Out/.test(notes[1].body), 'the restore notification names the folder: ' + notes[1].body);

  // Opening and revealing work only for the project the restore produced.
  r = await ask(port, '/api/open-project', {});
  assert.equal(r.status, 200, 'the restored project can be opened');
  assert.equal(opened.length, 1, 'the shell was asked once');
  assert(fs.existsSync(opened[0]), 'and for a file that exists: ' + opened[0]);
  assert(/^Sample\.[a-z]+$/.test(path.basename(opened[0])), 'the project file itself, not a folder: ' + opened[0]);
  r = await ask(port, '/api/show-item', {});
  assert.equal(r.status, 200, 'the project can be shown in Explorer');
  assert.equal(shown[0], opened[0], 'the same file is revealed');

  // The About link: one known address, and nothing else.
  r = await ask(port, '/api/open', { url: 'https://github.com/magdy111/MatboHub' });
  assert.equal(r.status, 200, 'the project page opens');
  r = await ask(port, '/api/open', { url: 'https://example.invalid/x' });
  assert.equal(r.status, 400, 'any other address is refused');
  assert.equal(links.length, 1, 'only the known address reached the shell');

  // The notification switch is honoured, and the version is reported for the About page.
  Log.setSettings({ notifyDone: false });
  const before = notes.length;
  await ask(port, '/api/archive', { project: s.proj, out: path.join(t, 'Quiet.pa.zip'), verify: false, level: 0 });
  await new Promise(res => setTimeout(res, 1200));
  assert.equal(notes.length, before, 'no notification when the switch is off');
  const settings = await ask(port, '/api/settings', {});
  assert(settings.body.version, 'the About page gets a version');

  console.log('NATIVE PASS (notification, open project, show item, link allowlist, switch)');
  srv.close(); process.exit(0);
})().catch(e => { console.error('NATIVE FAIL', e.message); process.exit(1); });
