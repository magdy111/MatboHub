// Transfer: the small defects, one check each. Run: node /downloads/tests/transfer-small.js [b|c|n|o]
const fs = require('fs'), path = require('path'), os = require('os'), crypto = require('crypto');
const ROOT = process.env.TR_ROOT || require('path').join(__dirname, '..');
const ENGINE = process.env.TR_ENGINE || ROOT + '/src/engine';
const { Transfer } = require(ENGINE);
const out = [];
const ok = (n, c, extra = '') => out.push(`${c ? 'PASS' : 'FAIL'}  ${n}${extra ? '  [' + extra + ']' : ''}`);
const sleep = ms => new Promise(r => setTimeout(r, ms));
async function waitState(e, want, ms = 30000) {
  const t0 = Date.now();
  while (Date.now() - t0 < ms) {
    const j = e.state.job;
    if (j && want.includes(j.state)) return j;
    await sleep(40);
  }
  return e.state.job;
}

function engineAt(dir) {
  const e = new Transfer({
    dataDir: path.join(dir, 'data'),
    log: { info: () => {}, warn: () => {}, error: () => {}, report: () => {}, settings: () => ({ lang: 'en', parallel: 2, verify: true }) },
    emit: () => {}
  });
  e.parallel = 2;
  return e;
}

// b: a pause during verification must stop the hash, not wait for the whole file.
async function hashPause() {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trs-hash-'));
  const p = path.join(t, 'big.bin');
  const bytes = crypto.randomBytes(6 * 1024 * 1024);
  fs.writeFileSync(p, bytes);
  const { sha256File } = require(ENGINE);
  const want = crypto.createHash('sha256').update(bytes).digest('hex');
  const whole = await sha256File(p);
  ok('hash: the plain hash is still the file hash', whole === want);
  let seen = 0;
  const stop = () => ++seen > 1;
  let err = null;
  try { await sha256File(p, stop); } catch (e) { err = e; }
  ok('hash: a pause during verification stops the read', !!err && err.code === 'PAUSED', err ? (err.code || err.message) : 'it read the whole file anyway');
  fs.rmSync(t, { recursive: true, force: true });
}

// c: every job state the engine can show has a label in both languages.
function labels() {
  const html = fs.readFileSync(ROOT + '/ui/index.html', 'utf8');
  const i = html.indexOf('const T = {');
  const j = html.indexOf('\n};', i);
  const T = new Function('return ' + html.slice(i + 'const T = '.length, j + 2))();
  const states = ['ready', 'needs-dest', 'running', 'paused', 'waiting', 'done', 'cancelled'];
  for (const L of ['ar', 'en']) {
    const missing = states.filter(s => !T[L] || !T[L][s]);
    ok(`labels: ${L} has a word for every job state`, missing.length === 0, missing.join(',') || 'all there');
  }
}

// n: a new job must not throw away a job whose worker is still alive.
async function clearWhileBusy() {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trs-clear-'));
  const src = path.join(t, 'src'), dest = path.join(t, 'dest');
  fs.mkdirSync(src, { recursive: true }); fs.mkdirSync(dest, { recursive: true });
  fs.writeFileSync(path.join(src, 'a.mov'), crypto.randomBytes(1024));
  const e = engineAt(t);
  await e.addSources([src], dest);
  const j = e.state.job;
  j.state = 'waiting';
  e.workers = 1;
  const r1 = await e.clear();
  ok('clear: refused while a worker is still alive', r1 === false && e.state.job === j, String(r1));
  e.workers = 0;
  const r2 = await e.clear();
  ok('clear: allowed once nothing is running', r2 === true && !e.state.job, String(r2));
  fs.rmSync(t, { recursive: true, force: true });
}

// o: a takeover with no id cannot be acknowledged, so the watchdog pastes as well.
async function pasteAck() {
  const { createPasteHook } = require(ROOT + '/src/pastehook');
  const calls = { add: 0, start: 0, ack: 0, reinject: 0 };
  const engine = { addSources: async () => { calls.add++; }, start: async () => { calls.start++; } };
  const nat = { install() {}, setEnabled() {}, ack() { calls.ack++; }, reinject() { calls.reinject++; }, uninstall() {} };
  const h = createPasteHook({
    engine, loadNative: () => nat,
    log: { info() {}, warn() {}, error() {} },
    settings: () => ({ pasteHook: true }), setSetting() {}, notify() {}
  });
  h.start();
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'trs-paste-'));
  const ev = { processName: 'explorer.exe', windowClass: 'CabinetWClass', focusClass: 'DirectUIHWND', files: ['C:\\a.mov'], folder };
  await h.onTakeover({ ...ev, ackId: null });
  ok('paste hook: a takeover with no id does not start a copy the watchdog will paste over', calls.start === 0, `add ${calls.add}, start ${calls.start}`);
  await h.onTakeover({ ...ev, ackId: 7 });
  ok('paste hook: a takeover with an id still copies', calls.start === 1 && calls.ack === 1, `start ${calls.start}, ack ${calls.ack}`);
}


// d: the window, the tray and the Explorer entry use the app's language for the name.
function shellName() {
  let M = null;
  try { M = require(ROOT + '/src/wintext'); } catch (e) { /* the old code had no such module */ }
  if (!M) { out.push('FAIL  name: the app is called by its own language in the title, tray and menu  [no wintext module: fixed Arabic name]'); return; }
  ok('name: English settings give the English name', M.appName({ lang: 'en' }) === 'Transfer', M.appName({ lang: 'en' }));
  ok('name: no setting gives the Arabic name', M.appName({}) === M.NAMES.ar, M.appName({}));
  const main = fs.readFileSync(ROOT + '/main.js', 'utf8');
  ok('name: no window title is a fixed Arabic string', !/title:\s*APP_NAME_AR/.test(main));
  ok('name: the Explorer entry is not a fixed Arabic string', !/shellmenu\.register\(APP_NAME_AR\)/.test(main));
  const html = fs.readFileSync(ROOT + '/ui/index.html', 'utf8');
  ok('name: no button carries a fixed Arabic tooltip', !/title="[^"]*[\u0600-\u06FF]/.test(html));
}

// e: a saved window position is only used while a monitor still reaches it.
function windowOnScreen() {
  let M = null;
  try { M = require(ROOT + '/src/screens'); } catch (e) { /* the old code had no such module */ }
  if (!M) { out.push('FAIL  window: a saved position off every monitor is not reused  [no screens module: the position is used as saved]'); return; }
  const mon = [{ x: 0, y: 0, width: 1920, height: 1080 }];
  const w = (x, y) => ({ x, y, width: 420, height: 420 });
  ok('window: a position on the monitor is kept', M.fits(w(100, 100), mon) === true);
  ok('window: a position no monitor reaches is dropped', M.fits(w(-3000, 100), mon) === false);
  ok('window: a window half off the edge is kept', M.fits(w(-200, 100), mon) === true);
  ok('window: a monitor that has gone is dropped', M.fits(w(3000, 100), mon) === false);
}


// r: a queue resumed after a crash must not adopt a preallocated part as the finished file.
async function resumePrealloc() {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trs-resume-'));
  const src = path.join(t, 'src'), dest = path.join(t, 'dest');
  fs.mkdirSync(src, { recursive: true }); fs.mkdirSync(dest, { recursive: true });
  const bytes = crypto.randomBytes(3 * 1024 * 1024);
  fs.writeFileSync(path.join(src, 'clip.mov'), bytes);
  const e = new Transfer({
    dataDir: path.join(t, 'data'), verify: false,
    log: { info: () => {}, warn: () => {}, error: () => {}, report: () => {}, settings: () => ({ lang: 'en', parallel: 1, verify: false }) },
    emit: () => {}
  });
  e.parallel = 1;
  await e.addSources([src], dest);
  const f = e.state.job.files[0];
  // what a power cut just after preallocation leaves behind: full length, nothing written
  const part = path.join(dest, f.rel) + '.part';
  fs.mkdirSync(path.dirname(part), { recursive: true });
  fs.writeFileSync(part, Buffer.alloc(f.size));
  await e.start();
  await waitState(e, ['done', 'waiting'], 30000);
  const out = path.join(dest, f.rel);
  const got = fs.existsSync(out) ? fs.readFileSync(out) : Buffer.alloc(0);
  ok('resume: a full-length part that was never written is not adopted as the file',
    got.length === bytes.length && got.equals(bytes), got.length + ' bytes, first ' + got.subarray(0, 4).toString('hex'));
  fs.rmSync(t, { recursive: true, force: true });
}


// p: a path that is only too long is not reported as a missing file or a missing drive.
function longPathCause() {
  const C = require(ROOT + '/src/classify');
  const long = 'C:\\shoot\\' + 'a'.repeat(300) + '\\clip.mov';
  ok('paths: a path past the limit is a name problem, not a missing file', C.causeOf({ code: 'ENOENT', path: long }) === 'name-length', C.causeOf({ code: 'ENOENT', path: long }));
  ok('paths: a short missing file still says the file is gone', C.causeOf({ code: 'ENOENT', path: 'C:\\shoot\\clip.mov' }) === 'source-gone', C.causeOf({ code: 'ENOENT', path: 'C:\\shoot\\clip.mov' }));
  ok('paths: a short missing destination still says the drive', C.causeAt({ code: 'ENOENT', path: '/mnt/d/out/a.mov.part' }, '/mnt/d/out') === 'drive-offline', C.causeAt({ code: 'ENOENT', path: '/mnt/d/out/a.mov.part' }, '/mnt/d/out'));
  ok('paths: a long missing destination is the name, not the drive', C.causeAt({ code: 'ENOENT', path: long }, 'C:\\shoot') === 'name-length', C.causeAt({ code: 'ENOENT', path: long }, 'C:\\shoot'));
}



// w: who starts the drive wait, what the guard is for, and what happens when the folder is gone.
async function driveWaitContract() {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trs-drive-'));
  const windows = process.platform === 'win32';
  const src = path.join(t, 'src'), drive = path.join(t, 'drive');
  // A folder's mode bits do not make it read-only on Windows, so there the drive is made
  // genuinely absent instead: a destination on a drive letter that does not exist. The same
  // condition, produced rather than faked, and the same card and parking follow from it.
  const dest = windows ? 'Q:\\shoot' : path.join(drive, 'shoot');
  fs.mkdirSync(src, { recursive: true }); fs.mkdirSync(drive, { recursive: true });
  for (let i = 0; i < 4; i++) fs.writeFileSync(path.join(src, `clip${i}.mov`), crypto.randomBytes(64 * 1024));
  if (!windows) fs.chmodSync(drive, 0o555); // the drive is not writable

  const e = engineAt(t);
  e.driveWaitMs = 120;
  await e.addSources([src], dest);
  await e.start();
  await waitState(e, ['waiting', 'done']);
  const card = e.snapshot().problems[0];
  ok('drive: a job with no writable drive parks on a card', !!card && card.cause === 'drive-offline', card && card.cause);
  ok('drive: nothing is waiting before he answers', !e.state.job.waitingForDrive);

  // the only starter: his click on Retry
  await e.approve(card.id, 'retry');
  await sleep(200);
  ok('drive: approving Retry is what starts the wait', e.state.job.waitingForDrive === true, String(e.state.job.waitingForDrive));
  ok('drive: nothing is thrown at the missing drive while it waits', e.snapshot().counts.blocked === 4, String(e.snapshot().counts.blocked));

  // a second click on a card while the wait runs must not start a second wait
  const j = e.state.job;
  const before = e.driveWait;
  await e.waitForDrive(j, j.files);
  ok('drive: the guard keeps a second wait from starting', before === true && e.driveWait === true, String(e.driveWait));

  if (windows) {
    // Making the absent letter appear is not something a test can do on Windows, so the
    // recovery half is skipped out loud instead of being asserted less and passing.
    console.log('SKIP  drive: the wait carries on when the drive returns, and the card closes (a drive letter cannot be made to appear on Windows)');
    fs.rmSync(t, { recursive: true, force: true });
    return;
  }

  fs.chmodSync(drive, 0o755);
  const until = Date.now() + 20000;
  while (Date.now() < until && e.state.job.state !== 'done') await sleep(100);
  ok('drive: the wait carries on by itself when the drive returns', e.state.job.state === 'done', e.state.job.state);
  ok('drive: every file arrives once', e.state.job.files.filter(f => f.state === 'done').length === 4, String(e.state.job.files.filter(f => f.state === 'done').length));
  ok('drive: the card is closed', e.snapshot().problems.length === 0, String(e.snapshot().problems.length));
  fs.rmSync(t, { recursive: true, force: true });
}

// w2: the drive comes back to a folder that was there before and is gone now.
async function driveFolderGone() {
  if (process.platform === 'win32') {
    console.log('SKIP  drive gone: the folder disappears mid-wait (a folder cannot be made unwritable on Windows)');
    return;
  }

  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trs-gone-'));
  const src = path.join(t, 'src'), drive = path.join(t, 'drive'), dest = path.join(drive, 'shoot');
  fs.mkdirSync(src, { recursive: true }); fs.mkdirSync(dest, { recursive: true });
  fs.writeFileSync(path.join(src, 'a.mov'), crypto.randomBytes(4096));
  fs.chmodSync(dest, 0o555);   // the folder is there but cannot be written to
  const e = engineAt(t);
  e.driveWaitMs = 120;
  await e.addSources([src], dest);
  await e.start();
  await waitState(e, ['waiting', 'done']);
  const j = e.state.job;
  ok('drive gone: the folder was there when the copy started', j.destExisted === true, String(j.destExisted));
  fs.chmodSync(dest, 0o755);
  fs.rmSync(dest, { recursive: true, force: true });   // he deletes it, or the letter moves to another disk
  const card = e.snapshot().problems[0];
  if (card) await e.approve(card.id, 'retry');
  await sleep(600);
  ok('drive gone: the wait stops instead of carrying on', e.state.job.state === 'waiting', e.state.job.state);
  ok('drive gone: the folder is not recreated', !fs.existsSync(dest), String(fs.existsSync(dest)));
  ok('drive gone: one card says the destination folder is gone', e.snapshot().problems.some(p => p.cause === 'dest-gone'), e.snapshot().problems.map(p => p.cause).join(','));
  fs.rmSync(t, { recursive: true, force: true });
}

(async () => {
  const which = (process.argv[2] || 'bcnrpw').split('');
  for (const w of which) {
    if (w === 'b') await hashPause();
    if (w === 'c') labels();
    if (w === 'n') await clearWhileBusy();
    if (w === 'o') await pasteAck();
    if (w === 'd') shellName();
    if (w === 'e') windowOnScreen();
    if (w === 'r') await resumePrealloc();
    if (w === 'p') longPathCause();
    if (w === 'w') { await driveWaitContract(); await driveFolderGone(); }
  }
  console.log(out.join('\n'));
  const bad = out.filter(l => l.startsWith('FAIL')).length;
  console.log(`\n${out.length - bad}/${out.length} passed`);
  process.exit(bad ? 1 : 0);
})().catch(e => { console.error('the test itself failed:', e); process.exit(2); });
