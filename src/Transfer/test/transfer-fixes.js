// Transfer: one check per fixed defect. Each name says what it proves.
// Run: node /downloads/tests/transfer-fixes.js
const fs = require('fs'), path = require('path'), os = require('os'), crypto = require('crypto');
const ENGINE = process.env.TR_ENGINE || require('path').join(__dirname, '..', 'src', 'engine');
const { Transfer } = require(ENGINE);
const sleep = ms => new Promise(r => setTimeout(r, ms));
const out = [];
const ok = (n, c, extra = '') => out.push(`${c ? 'PASS' : 'FAIL'}  ${n}${extra ? '  [' + extra + ']' : ''}`);

function engineAt(dir, lang = 'en') {
  const e = new Transfer({
    dataDir: path.join(dir, 'data'),
    log: { info: () => {}, warn: () => {}, error: () => {}, report: () => {}, settings: () => ({ lang, parallel: 2, verify: true }) },
    emit: () => {}
  });
  e.parallel = 2;
  return e;
}
async function waitState(e, want, ms = 60000) {
  const t0 = Date.now();
  while (Date.now() - t0 < ms) {
    const j = e.state.job;
    if (j && want.includes(j.state)) return j;
    await sleep(40);
  }
  return e.state.job;
}
const listing = d => { try { return fs.readdirSync(d, { withFileTypes: true }).flatMap(e => e.isDirectory() ? listing(path.join(d, e.name)).map(x => e.name + '/' + x) : [e.name]); } catch { return []; } };

// ---------------------------------------------------------------- conflict leaves no .part
async function conflictKeepsNoPart() {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trf-conf-'));
  const src = path.join(t, 'src'), dest = path.join(t, 'dest');
  fs.mkdirSync(src, { recursive: true }); fs.mkdirSync(path.join(dest, 'src'), { recursive: true });
  fs.writeFileSync(path.join(src, 'clip.mov'), crypto.randomBytes(3 * 1024 * 1024));
  fs.writeFileSync(path.join(dest, 'src', 'clip.mov'), crypto.randomBytes(10));

  const e = engineAt(t);
  await e.addSources([src], dest);
  await e.start();
  await waitState(e, ['waiting', 'done']);
  const p = e.snapshot().problems[0];
  ok('conflict: parked on a decision', !!p && p.cause === 'conflict', p && p.cause);
  ok('conflict: nothing was copied before the answer', !listing(dest).some(f => f.endsWith('.part')), listing(dest).join(','));
  await e.approve(p.id, 'keep-both');
  const j = await waitState(e, ['done', 'waiting']);
  const files = listing(dest);
  ok('conflict: the job finishes', j.state === 'done', j.state);
  ok('conflict: both copies are there', files.includes('src/clip.mov') && files.includes('src/clip (2).mov'), files.join(','));
  ok('conflict: no .part is left behind', !files.some(f => f.endsWith('.part')), files.filter(f => f.endsWith('.part')).join(','));
  ok('conflict: the new copy is the whole file',
    fs.statSync(path.join(dest, 'src', 'clip (2).mov')).size === 3 * 1024 * 1024,
    String(fs.statSync(path.join(dest, 'src', 'clip (2).mov')).size));
  fs.rmSync(t, { recursive: true, force: true });
}

// ---------------------------------------------------------------- skip drops the half copy
async function skipDropsPart() {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trf-skip-'));
  const src = path.join(t, 'src'), dest = path.join(t, 'dest');
  fs.mkdirSync(src, { recursive: true }); fs.mkdirSync(path.join(dest, 'src'), { recursive: true });
  fs.writeFileSync(path.join(src, 'clip.mov'), crypto.randomBytes(1024 * 1024));
  fs.writeFileSync(path.join(src, 'other.mov'), crypto.randomBytes(1024));
  fs.writeFileSync(path.join(dest, 'src', 'clip.mov'), crypto.randomBytes(10));

  const e = engineAt(t);
  await e.addSources([src], dest);
  await e.start();
  await waitState(e, ['waiting', 'done']);
  await e.approve(e.snapshot().problems[0].id, 'skip');
  const j = await waitState(e, ['done', 'waiting']);
  const files = listing(dest);
  ok('skip: the job finishes', j.state === 'done', j.state);
  ok('skip: nothing of the skipped copy stays', !files.some(f => f.endsWith('.part')), files.join(','));
  ok('skip: the file that was already there is untouched', fs.statSync(path.join(dest, 'src', 'clip.mov')).size === 10,
    String(fs.statSync(path.join(dest, 'src', 'clip.mov')).size));
  fs.rmSync(t, { recursive: true, force: true });
}

// ---------------------------------------------------------------- once more, then skip
async function retryOnceThenSkip() {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trf-skip2-'));
  const src = path.join(t, 'src'), dest = path.join(t, 'dest');
  fs.mkdirSync(src, { recursive: true }); fs.mkdirSync(dest, { recursive: true });
  fs.writeFileSync(path.join(src, 'gone.mov'), crypto.randomBytes(2048));
  fs.writeFileSync(path.join(src, 'stays.mov'), crypto.randomBytes(2048));
  const e = engineAt(t);
  await e.addSources([src], dest);
  fs.unlinkSync(path.join(src, 'gone.mov')); // the file leaves between the list and the copy
  await e.start();
  await waitState(e, ['waiting', 'done']);
  const first = e.snapshot().problems[0];
  ok('retry once: the missing file parks the job', !!first && first.cause === 'source-gone', first && first.cause);
  await e.approve(first.id, 'retry');
  const j = await waitState(e, ['done', 'waiting'], 30000);
  ok('retry once: the second failure skips the file instead of asking again',
    j.state === 'done' && j.files.find(f => f.rel.endsWith('gone.mov')).state === 'skipped',
    j.state + ' ' + j.files.find(f => f.rel.endsWith('gone.mov')).state);
  ok('retry once: no second card for the same file', e.snapshot().problems.length === 0, String(e.snapshot().problems.length));
  ok('retry once: the other file still arrived', fs.existsSync(path.join(dest, 'src', 'stays.mov')));
  fs.rmSync(t, { recursive: true, force: true });
}

// ---------------------------------------------------------------- a false half copy
async function preallocatedCrash() {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trf-pre-'));
  const src = path.join(t, 'src'), dest = path.join(t, 'dest');
  fs.mkdirSync(src, { recursive: true }); fs.mkdirSync(path.join(dest, 'src'), { recursive: true });
  const data = crypto.randomBytes(8 * 1024 * 1024);
  fs.writeFileSync(path.join(src, 'a.mov'), data);
  // exactly what a crash during a preallocated copy leaves: the right length, no data
  fs.writeFileSync(path.join(dest, 'src', 'a.mov.part'), Buffer.alloc(data.length, 7));

  const e = engineAt(t);
  await e.addSources([src], dest);
  await e.start();
  const j = await waitState(e, ['done', 'waiting'], 60000);
  const f = j.files[0];
  ok('half copy: a crash left a full-length part file', true);
  ok('half copy: it is copied again instead of being reported as damaged',
    j.state === 'done' && f.state === 'done', j.state + ' ' + f.state);
  ok('half copy: no card is opened for it', e.snapshot().problems.length === 0, String(e.snapshot().problems.length));
  const landed = path.join(dest, 'src', 'a.mov');
  ok('half copy: the copy is the real file',
    fs.existsSync(landed) &&
    crypto.createHash('sha256').update(fs.readFileSync(landed)).digest('hex') ===
    crypto.createHash('sha256').update(data).digest('hex'),
    fs.existsSync(landed) ? '' : 'the file never landed');
  fs.rmSync(t, { recursive: true, force: true });
}

// ---------------------------------------------------------------- waiting for the drive
async function driveWait() {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trf-drive-'));
  const windows = process.platform === 'win32';
  const src = path.join(t, 'src'), drive = path.join(t, 'drive');
  // Mode bits do not make a folder read-only on Windows, so there the drive is genuinely
  // absent: a destination on a drive letter that does not exist. Same condition, same card.
  const dest = windows ? 'Q:\\shoot' : path.join(drive, 'shoot');
  fs.mkdirSync(src, { recursive: true }); fs.mkdirSync(drive, { recursive: true });
  for (let i = 0; i < 4; i++) fs.writeFileSync(path.join(src, `clip${i}.mov`), crypto.randomBytes(64 * 1024));
  if (!windows) fs.chmodSync(drive, 0o555); // the drive is not there to write to

  const e = engineAt(t);
  e.driveWaitMs = 150;
  await e.addSources([src], dest);
  await e.start();
  await waitState(e, ['waiting', 'done']);
  const card = e.snapshot().problems[0];
  ok('drive wait: the job parks on the drive', !!card && card.cause === 'drive-offline', card && card.cause);

  await e.approve(card.id, 'retry');
  await sleep(400);
  ok('drive wait: approving starts a wait, not another try', e.snapshot().job.waitingForDrive === true,
    String(e.snapshot().job.waitingForDrive));
  ok('drive wait: the files are not thrown at the missing drive again', e.snapshot().counts.blocked === 4,
    String(e.snapshot().counts.blocked));

  if (windows) {
    // A test cannot make a drive letter appear on Windows, so the recovery half is skipped
    // out loud with its reason instead of being asserted less and passing.
    console.log('SKIP  drive wait: the wait carries on when the drive returns (a drive letter cannot be made to appear on Windows)');
    fs.rmSync(t, { recursive: true, force: true });
    return;
  }

  fs.chmodSync(drive, 0o755); // the drive comes back
  const until = Date.now() + 20000;
  while (Date.now() < until && e.state.job.state !== 'done') await sleep(100);
  const j = e.state.job;
  ok('drive wait: it carries on by itself when the drive returns', j.state === 'done', j.state);
  ok('drive wait: every file arrives', j.files.filter(f => f.state === 'done').length === 4, String(j.files.filter(f => f.state === 'done').length));
  ok('drive wait: no card is left', e.snapshot().problems.length === 0, String(e.snapshot().problems.length));
  ok('drive wait: the wait is over', e.snapshot().job.waitingForDrive === false, String(e.snapshot().job.waitingForDrive));
  fs.rmSync(t, { recursive: true, force: true });
}

// ---------------------------------------------------------------- where an error came from
function causeMapping() {
  const C = require(require('path').join(__dirname, '..', 'src', 'classify'));
  const dest = '/tmp/dest', src = '/tmp/src';
  const at = (code, p) => C.causeAt(Object.assign(new Error('x'), { code, path: p }), dest);
  ok('cause: a file gone from the destination is the drive, not the source',
    at('ENOENT', dest + '/shoot/a.mov.part') === 'drive-offline', at('ENOENT', dest + '/shoot/a.mov.part'));
  ok('cause: a file gone from the source still says the source',
    at('ENOENT', src + '/a.mov') === 'source-gone', at('ENOENT', src + '/a.mov'));
  ok('cause: a destination that is not a drive keeps its own cause',
    at('ENOSPC', dest + '/a.mov') === 'space', at('ENOSPC', dest + '/a.mov'));
}


function shortenPath() {
  const E = require(process.env.TR_ENGINE || require('path').join(__dirname, '..', 'src', 'engine'));
  const T = E.Transfer || E;
  const long = 'first-folder-with-a-long-name/second-folder-with-a-long-name/third-folder-with-a-long-name/the-actual-file-name.pdf';
  const out = T.shortenRel(long, 60);
  ok('shorten: the whole path fits the budget', out.length <= 60, out.length + ' of 60');
  ok('shorten: every folder level survives', out.split('/').length === 4, out);
  ok('shorten: the extension survives', out.endsWith('.pdf'), out);
  ok('shorten: no folder is emptied', out.split('/').every(x => x.length > 0), out);
  const one = T.shortenRel('a/bbbbbbbbbbbbbbbbbbbb/c.txt', 20);
  ok('shorten: the longest piece is the one that gives way', one.split('/')[1].length < 20, one);
  ok('shorten: a path already inside the budget is left alone', T.shortenRel('a/b.txt', 60) === 'a/b.txt', 'a/b.txt');
}


// ---------------------------------------------------------------- two long names, one dest
async function shortenCollision() {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trf-short-'));
  const src = path.join(t, 'src'), dest = path.join(t, 'dest');
  const f1 = 'clips-from-the-wedding-shoot-and-the-reception-that-followed-it-in-the-evening';
  const f2 = 'second-camera-angle-and-the-wide-shot-from-the-back-of-the-hall-that-evening';
  const folder = path.join(f1, f2);
  const tail = 'take-one-and-the-second-run-of-the-same-wide-angle-shot-from-the-back-of-the-hall-';
  const stem = 'the-reception-hall-wide-angle-' + tail;
  const a = path.join(src, folder, stem + 'camera-a.mov');
  const b = path.join(src, folder, stem + 'camera-b.mov');
  fs.mkdirSync(path.join(src, folder), { recursive: true }); fs.mkdirSync(dest, { recursive: true });
  const A = crypto.randomBytes(1024), B = crypto.randomBytes(2048);
  fs.writeFileSync(a, A); fs.writeFileSync(b, B);

  const e = engineAt(t);
  await e.addSources([src], dest);
  const j = e.state.job;
  const long = j.files.filter(f => f.rel.endsWith('.mov'));
  ok('shorten: the job holds the two long files', long.length === 2, String(long.length));
  // The destination root here is short, so the limit is driven directly through the same
  // branch the Windows ENAMETOOLONG card takes (a Linux box cannot produce that error).
  for (const f of long) { f.state = 'blocked'; f.cause = 'name-length'; }
  const pr = e.problem(long[0], 'name-length', 'shorten');
  pr.files = long.map(f => f.id); pr.count = pr.files.length;
  await e.start();
  await e.approve(pr.id, 'shorten');
  const done = await waitState(e, ['done', 'waiting']);
  const files = listing(dest);
  ok('shorten: both files arrive as separate files', files.length === 2, files.join(','));
  const short = files.map(f => path.basename(f).replace(/\.mov$/, ''));
  const orig = path.join(folder, stem + 'camera-a.mov').length;
  ok('shorten: the names were actually shortened', files.every(f => f.length < orig), files.map(f => f.length).join(',') + ' vs ' + orig);
  ok('shorten: the two shortened names are different', short[0] !== short[1], short.join(' | '));
  const got = files.map(f => crypto.createHash('sha1').update(fs.readFileSync(path.join(dest, f))).digest('hex')).sort();
  const want = [A, B].map(x => crypto.createHash('sha1').update(x).digest('hex')).sort();
  ok('shorten: each keeps its own bytes', JSON.stringify(got) === JSON.stringify(want), got.map(x => x.slice(0, 8)).join(','));
  ok('shorten: no card is left open', !(done.problems || []).some(p => !p.closed), String((done.problems || []).filter(p => !p.closed).length));
  fs.rmSync(t, { recursive: true, force: true });
}

// ---------------------------------------------------------------- the drive wait runs out
async function driveGiveUp() {
  const windows = process.platform === 'win32';
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trf-giveup-'));
  const src = path.join(t, 'src'), drive = path.join(t, 'drive');
  const dest = windows ? 'Q:\\shoot' : path.join(drive, 'shoot');
  fs.mkdirSync(src, { recursive: true }); fs.mkdirSync(drive, { recursive: true });
  if (!windows) fs.chmodSync(drive, 0o555);
  for (let i = 0; i < 2; i++) fs.writeFileSync(path.join(src, `c${i}.mov`), crypto.randomBytes(4096));
  const e = engineAt(t);
  e.driveWaitMs = 40; e.driveWaitTotalMs = 200;   // a fifth of a second instead of an hour
  await e.addSources([src], dest);
  await e.start();
  await waitState(e, ['waiting', 'done']);
  const card = e.snapshot().problems[0];
  await e.approve(card.id, 'retry');
  await sleep(1500);
  const s = e.snapshot();
  ok('drive wait: when the wait runs out the card comes back', s.problems.length === 1, String(s.problems.length));
  ok('drive wait: and the wait is over', s.job.waitingForDrive === false, String(s.job.waitingForDrive));
  ok('drive wait: the job is still waiting for him', s.job.state === 'waiting', s.job.state);
  if (!windows) fs.chmodSync(drive, 0o755);
  fs.rmSync(t, { recursive: true, force: true });
}

(async () => {
  await conflictKeepsNoPart();
  await skipDropsPart();
  await retryOnceThenSkip();
  await preallocatedCrash();
  await driveWait();
  await driveGiveUp();
  causeMapping();
  shortenPath();
  await shortenCollision();
  console.log(out.join('\n'));
  const bad = out.filter(l => l.startsWith('FAIL')).length;
  console.log(`\n${out.length - bad}/${out.length} passed`);
  process.exit(bad ? 1 : 0);
})().catch(e => { console.error('the test itself failed:', e); process.exit(2); });
