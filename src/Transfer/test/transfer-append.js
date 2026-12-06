// Transfer: adding files while a job runs must append to that job, never replace it.
// Also: a cancelled job must not leave its .part files behind.
// Run: node /downloads/tests/transfer-append.js
const fs = require('fs'), path = require('path'), os = require('os'), crypto = require('crypto');
const ENGINE = process.env.TR_ENGINE || require('path').join(__dirname, '..', 'src', 'engine');
const { Transfer } = require(ENGINE);

const sleep = ms => new Promise(r => setTimeout(r, ms));
const out = [];
const ok = (n, c, extra = '') => out.push(`${c ? 'PASS' : 'FAIL'}  ${n}${extra ? '  [' + extra + ']' : ''}`);
const MB = 1024 * 1024;

function engineAt(dir) {
  const logs = [];
  const e = new Transfer({
    dataDir: path.join(dir, 'data'),
    log: {
      info: m => logs.push('info ' + m), warn: m => logs.push('warn ' + m), error: m => logs.push('error ' + m),
      report: () => {}, settings: () => ({ lang: 'en', parallel: 1, verify: false })
    },
    emit: () => {}
  });
  e.parallel = 1;
  e.verify = false;
  e.logs = logs;
  return e;
}

async function waitState(e, want, ms = 60000) {
  const t0 = Date.now();
  while (Date.now() - t0 < ms) {
    const j = e.state.job;
    if (j && want.includes(j.state)) return j;
    await sleep(50);
  }
  return e.state.job;
}

// Waits for the state the test is about, instead of sleeping a fixed time and hoping the
// disk is slow enough to still be copying. Mid-job means the job is running with one file
// finished and the rest still outstanding: that is the moment adding must append, and it is
// a state the engine reports, not a duration this test guesses at.
async function waitMidJob(e, ms = 30000) {
  const t0 = Date.now();
  while (Date.now() - t0 < ms) {
    const j = e.state.job;
    if (j && j.state === 'running') {
      const done = j.files.filter(f => f.state === 'done').length;
      const left = j.files.filter(f => f.state === 'pending' || f.state === 'copying').length;
      if (done > 0 && left > 0) return true;
    }
    await sleep(5);
  }
  return false;
}

function destFiles(dest) {
  const out = [];
  (function walk(d, rel) {
    for (const e of fs.readdirSync(d, { withFileTypes: true })) {
      const full = path.join(d, e.name), r = rel ? path.join(rel, e.name) : e.name;
      if (e.isDirectory()) walk(full, r); else out.push(r);
    }
  })(dest, '');
  return out.sort();
}

// ---------------------------------------------------------------- 1. append while running
async function appendWhileRunning() {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'tr-append-'));
  const a = path.join(t, 'first'), b = path.join(t, 'second'), dest = path.join(t, 'dest');
  fs.mkdirSync(a, { recursive: true }); fs.mkdirSync(b, { recursive: true }); fs.mkdirSync(dest, { recursive: true });
  for (let i = 0; i < 6; i++) fs.writeFileSync(path.join(a, `a${i}.bin`), crypto.randomBytes(20 * MB));
  for (let i = 0; i < 3; i++) fs.writeFileSync(path.join(b, `b${i}.bin`), crypto.randomBytes(64 * 1024));

  const e = engineAt(t);
  const id1 = await e.addSources([a], dest);
  ok('append: the first job is created', !!id1);
  await e.start();
  ok('append: the job reached a real mid-job state', await waitMidJob(e),
    e.state.job ? `${e.state.job.state}, ${e.state.job.files.filter(f => f.state === 'done').length} done` : 'no job');

  const before = e.state.job;
  const beforeDone = before.files.filter(f => f.state === 'done').map(f => f.id);
  const beforeMoving = before.files.filter(f => f.state === 'copying').length;

  const id2 = await e.addSources([b], '');
  const after = e.state.job;

  ok('append: adding keeps the same job id', id2 === id1, `id1=${id1} id2=${id2}`);
  ok('append: the new files join the job', after.files.length === 9, `${after.files.length} files`);
  ok('append: nothing that had finished went back to pending',
    beforeDone.every(id => after.files.find(f => f.id === id && f.state === 'done')),
    `${beforeDone.length} were done`);
  ok('append: the job is still running, not replaced', after.state === 'running', after.state);
  ok('append: the destination was kept', after.dest === dest, after.dest);

  // a second add, straight away, must not disturb the files already moving either
  const c = path.join(t, 'third');
  fs.mkdirSync(c, { recursive: true });
  fs.writeFileSync(path.join(c, 'c0.bin'), crypto.randomBytes(4096));
  const id3 = await e.addSources([c], '');
  ok('append: a second add keeps the job too', id3 === id1 && e.state.job.files.length === 10, `${e.state.job.files.length} files`);

  if (e.state.job.files.length !== 10) {
    ok('append: the job finishes', false, 'the running job was replaced, so it can never finish');
    ok('append: every file copied, the first six included', false, e.state.job.files.length + ' files left in the job');
    fs.rmSync(t, { recursive: true, force: true });
    return;
  }
  const j = await waitState(e, ['done', 'waiting', 'cancelled'], 45000);
  ok('append: the job finishes', j.state === 'done', j.state);
  const done = j.files.filter(f => f.state === 'done').length;
  ok('append: every file copied, the first six included', done === 10, `${done}/10 done, moving-at-add=${beforeMoving}`);
  const files = destFiles(dest);
  ok('append: all ten files are in the destination', files.length === 10, files.length + ' files');
  ok('append: no .part left behind', !files.some(f => f.endsWith('.part')), files.filter(f => f.endsWith('.part')).join(','));
  fs.rmSync(t, { recursive: true, force: true });
}

// ---------------------------------------------------------------- 2. pause, add, resume
async function appendWhilePaused() {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'tr-paused-'));
  const a = path.join(t, 'a'), b = path.join(t, 'b'), dest = path.join(t, 'dest');
  fs.mkdirSync(a, { recursive: true }); fs.mkdirSync(b, { recursive: true }); fs.mkdirSync(dest, { recursive: true });
  for (let i = 0; i < 3; i++) fs.writeFileSync(path.join(a, `a${i}.bin`), crypto.randomBytes(48 * MB));
  fs.writeFileSync(path.join(b, 'b0.bin'), crypto.randomBytes(1024));

  const e = engineAt(t);
  const id = await e.addSources([a], dest);
  await e.start();
  await sleep(80);
  e.pause();
  await sleep(150);
  ok('paused add: the job really was paused', e.state.job.state === 'paused', e.state.job.state);
  const id2 = await e.addSources([b], '');
  ok('paused add: same job, new files queued', id2 === id && e.state.job.files.length === 4 && e.state.job.state === 'paused',
    `${e.state.job.files.length} files, ${e.state.job.state}`);
  e.resume();
  if (e.state.job.files.length !== 4) {
    ok('paused add: all four copy after resume', false, 'the paused job was replaced');
    fs.rmSync(t, { recursive: true, force: true });
    return;
  }
  const j = await waitState(e, ['done', 'waiting'], 45000);
  ok('paused add: all four copy after resume', j.state === 'done' && j.files.every(f => f.state === 'done'),
    j.state + ' ' + j.files.filter(f => f.state === 'done').length + '/4');
  fs.rmSync(t, { recursive: true, force: true });
}

// ---------------------------------------------------------------- 3. cancel leaves nothing behind
async function cancelCleansParts() {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'tr-cancel-'));
  const a = path.join(t, 'a'), dest = path.join(t, 'dest');
  fs.mkdirSync(a, { recursive: true }); fs.mkdirSync(dest, { recursive: true });
  for (let i = 0; i < 6; i++) fs.writeFileSync(path.join(a, `a${i}.bin`), crypto.randomBytes(48 * MB));

  const e = engineAt(t);
  await e.addSources([a], dest);
  await e.start();
  await sleep(120);
  // The snapshot is taken at the moment the cancel is sent. What lands between the snapshot
  // and the cancel taking effect is a file that was already in flight, so the claim to prove
  // is that every file finished before the cancel is still in the destination afterwards.
  const doneAtCancel = e.state.job.files.filter(f => f.state === 'done').map(f => f.rel);
  const mid = doneAtCancel.length;
  const parts = (e.state.job.parts || []).length;
  await e.cancel();
  await sleep(300);
  const files = destFiles(dest);
  const stray = files.filter(f => f.endsWith('.part'));
  ok('cancel: it really was mid-job', mid < 6, `${mid}/6 done, ${parts} part file(s) open`);
  ok('cancel: no .part is left in the destination', stray.length === 0, stray.join(','));
  ok('cancel: the job remembers no part files', (e.state.job.parts || []).length === 0, String((e.state.job.parts || []).length));
  const kept = doneAtCancel.filter(rel => files.includes(rel));
  ok('cancel: the files that did finish are still there', kept.length === mid,
    `${kept.length}/${mid} kept of ${files.length} files`);
  fs.rmSync(t, { recursive: true, force: true });
}

// ---------------------------------------------------------------- 4. a finished job starts fresh
async function newJobAfterDone() {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'tr-new-'));
  const a = path.join(t, 'a'), b = path.join(t, 'b'), dest = path.join(t, 'dest');
  fs.mkdirSync(a, { recursive: true }); fs.mkdirSync(b, { recursive: true }); fs.mkdirSync(dest, { recursive: true });
  fs.writeFileSync(path.join(a, 'a0.bin'), crypto.randomBytes(1024));
  fs.writeFileSync(path.join(b, 'b0.bin'), crypto.randomBytes(1024));

  const e = engineAt(t);
  const id1 = await e.addSources([a], dest);
  await e.start();
  await waitState(e, ['done'], 30000);
  const id2 = await e.addSources([b], dest);
  ok('done job: adding after it finished starts a new job', id2 !== id1 && e.state.job.files.length === 1,
    `${id1} -> ${id2}, ${e.state.job.files.length} files`);
  fs.rmSync(t, { recursive: true, force: true });
}

(async () => {
  await appendWhileRunning();
  await appendWhilePaused();
  await cancelCleansParts();
  await newJobAfterDone();
  console.log(out.join('\n'));
  const bad = out.filter(l => l.startsWith('FAIL')).length;
  console.log(`\n${out.length - bad}/${out.length} passed`);
  process.exit(bad ? 1 : 0);
})().catch(e => { console.error('the test itself failed:', e); process.exit(2); });
