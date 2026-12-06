// Transfer: the failure list must group by cause. A drive that goes away blocks every
// file at once, and that has to read as one card with a count, not two thousand cards.
// Run: node /downloads/tests/transfer-group.js
const fs = require('fs'), path = require('path'), os = require('os'), crypto = require('crypto');
const ENGINE = process.env.TR_ENGINE || require('path').join(__dirname, '..', 'src', 'engine');
const { Transfer } = require(ENGINE);

const sleep = ms => new Promise(r => setTimeout(r, ms));
const out = [];
const ok = (n, c, extra = '') => out.push(`${c ? 'PASS' : 'FAIL'}  ${n}${extra ? '  [' + extra + ']' : ''}`);

function engineAt(dir, lang = 'en') {
  const e = new Transfer({
    dataDir: path.join(dir, 'data'),
    log: { info: () => {}, warn: () => {}, error: () => {}, report: () => {}, settings: () => ({ lang, parallel: 4, verify: false }) },
    emit: () => {}
  });
  e.parallel = 4; e.verify = false; e.driveWaitMs = 200;
  return e;
}
async function waitState(e, want, ms = 120000) {
  const t0 = Date.now();
  while (Date.now() - t0 < ms) {
    const j = e.state.job;
    if (j && want.includes(j.state)) return j;
    await sleep(50);
  }
  return e.state.job;
}

// ------------------------------------------------------------ 1. two thousand files, one card
async function driveGoesAway() {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'tr-group-'));
  const windows = process.platform === 'win32';
  const src = path.join(t, 'src'), dir = path.join(t, 'dest');
  // Mode bits do not make a folder read-only on Windows, so there the destination is on a
  // drive letter that does not exist: a drive that really is gone, not one pretending to be.
  const dest = windows ? 'Q:\\dest' : dir;
  fs.mkdirSync(src, { recursive: true }); fs.mkdirSync(dir, { recursive: true });
  for (let i = 0; i < 2000; i++) fs.writeFileSync(path.join(src, `f${i}.bin`), crypto.randomBytes(512));
  if (!windows) fs.chmodSync(dest, 0o555); // a destination nothing can be written into, like a drive that is gone

  const e = engineAt(t);
  await e.addSources([src], dest);
  await e.start();
  const j = await waitState(e, ['waiting', 'done'], 90000);
  const snap = e.snapshot();
  ok('group: the job parks on a decision', j.state === 'waiting', j.state);
  ok('group: 2000 files are blocked', snap.counts.blocked === 2000, String(snap.counts.blocked));
  ok('group: one card, not 2000', snap.problems.length === 1, snap.problems.length + ' cards');
  ok('group: the card carries the count', snap.problems[0] && snap.problems[0].count === 2000, String(snap.problems[0] && snap.problems[0].count));
  ok('group: the card names the cause', snap.problems[0] && snap.problems[0].cause === 'drive-offline', snap.problems[0] && snap.problems[0].cause);
  ok('group: the card has a name to show', !!(snap.problems[0] && snap.problems[0].file), snap.problems[0] && snap.problems[0].file);
  ok('group: the whole card is small', JSON.stringify(snap.problems).length < 1200, JSON.stringify(snap.problems).length + ' bytes');

  if (windows) {
    console.log('SKIP  group: one click resumes every file, and the card closes (a drive letter cannot be made to appear on Windows)');
    fs.rmSync(t, { recursive: true, force: true });
    return;
  }

  // the drive comes back, and one click takes the whole card
  fs.chmodSync(dest, 0o755);
  await e.approve(snap.problems[0].id, 'retry');
  const until = Date.now() + 180000;
  while (Date.now() < until && e.state.job.state !== 'done') await sleep(200);
  const done = e.state.job;
  ok('group: one click resumes every file', done.state === 'done', done.state + ' ' + done.files.filter(f => f.state === 'done').length + '/2000');
  ok('group: every file arrived', done.files.filter(f => f.state === 'done').length === 2000, String(done.files.filter(f => f.state === 'done').length));
  ok('group: no card is left open', e.snapshot().problems.length === 0, String(e.snapshot().problems.length));
  fs.rmSync(t, { recursive: true, force: true });
}

// ------------------------------------------------------------ 2. conflicts group too
async function manyConflicts() {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'tr-conflict-'));
  const src = path.join(t, 'src'), dest = path.join(t, 'dest');
  fs.mkdirSync(src, { recursive: true }); fs.mkdirSync(path.join(dest, 'src'), { recursive: true });
  for (let i = 0; i < 20; i++) fs.writeFileSync(path.join(src, `f${i}.bin`), crypto.randomBytes(2048));
  for (let i = 0; i < 5; i++) fs.writeFileSync(path.join(dest, 'src', `f${i}.bin`), crypto.randomBytes(99));

  const e = engineAt(t);
  await e.addSources([src], dest);
  await e.start();
  const j = await waitState(e, ['waiting', 'done'], 90000);
  const snap = e.snapshot();
  ok('conflict group: one card for five conflicts', snap.problems.length === 1 && snap.problems[0].count === 5,
    snap.problems.length + ' cards, count ' + (snap.problems[0] && snap.problems[0].count));
  ok('conflict group: the words say many files', /Files with these names exist/.test(snap.problems[0] && snap.problems[0].label), snap.problems[0] && snap.problems[0].label);
  await e.approve(snap.problems[0].id, 'keep-both');
  const done = await waitState(e, ['done', 'waiting'], 90000);
  ok('conflict group: keep both finishes the job', done.state === 'done', done.state);
  ok('conflict group: the original five are untouched',
    fs.readFileSync(path.join(dest, 'src', 'f0.bin')).length === 99, String(fs.readFileSync(path.join(dest, 'src', 'f0.bin')).length));
  ok('conflict group: the new five got second names',
    fs.existsSync(path.join(dest, 'src', 'f0 (2).bin')) && fs.existsSync(path.join(dest, 'src', 'f4 (2).bin')));
  fs.rmSync(t, { recursive: true, force: true });
}

// ------------------------------------------------------------ 3. a single file keeps a single card
async function singleFileCard() {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'tr-one-'));
  const src = path.join(t, 'src'), dest = path.join(t, 'dest');
  fs.mkdirSync(src, { recursive: true });
  fs.mkdirSync(path.join(dest, 'src'), { recursive: true });
  for (let i = 0; i < 4; i++) fs.writeFileSync(path.join(src, `f${i}.bin`), crypto.randomBytes(1024));
  fs.writeFileSync(path.join(dest, 'src', 'f0.bin'), crypto.randomBytes(10));

  const e = engineAt(t);
  await e.addSources([src], dest);
  await e.start();
  const j = await waitState(e, ['waiting', 'done'], 60000);
  const snap = e.snapshot();
  ok('single conflict: one card, count 1', snap.problems.length === 1 && snap.problems[0].count === 1,
    snap.problems.length + ' cards, count ' + (snap.problems[0] && snap.problems[0].count));
  ok('single conflict: the words stay singular', /A file with this name exists/.test(snap.problems[0] && snap.problems[0].label),
    snap.problems[0] && snap.problems[0].label);
  await e.approve(snap.problems[0].id, 'replace');
  const done = await waitState(e, ['done', 'waiting'], 60000);
  ok('single conflict: replace finishes', done.state === 'done', done.state);
  fs.rmSync(t, { recursive: true, force: true });
}

(async () => {
  await driveGoesAway();
  await manyConflicts();
  await singleFileCard();
  console.log(out.join('\n'));
  const bad = out.filter(l => l.startsWith('FAIL')).length;
  console.log(`\n${out.length - bad}/${out.length} passed`);
  process.exit(bad ? 1 : 0);
})().catch(e => { console.error('the test itself failed:', e); process.exit(2); });
