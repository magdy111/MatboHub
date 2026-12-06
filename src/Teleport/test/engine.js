const fs = require('fs'), path = require('path'), os = require('os'), assert = require('assert'), crypto = require('crypto');
const { Transfer } = require('../src/engine');
const log = { info() {}, warn() {}, error() {}, report() {} };
const sleep = ms => new Promise(r => setTimeout(r, ms));
const sha = p => crypto.createHash('sha256').update(fs.readFileSync(p)).digest('hex');

async function waitState(t, want, ms = 30000) {
  const t0 = Date.now();
  while (Date.now() - t0 < ms) {
    const j = t.state.job;
    if (j && want.includes(j.state)) return j;
    await sleep(50);
  }
  throw new Error('timeout waiting for ' + want + ', state ' + (t.state.job && t.state.job.state));
}

(async () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'tr-'));
  const src = path.join(root, 'src'), dest = path.join(root, 'dest');
  fs.mkdirSync(path.join(src, 'sub', 'deep'), { recursive: true });
  for (let i = 0; i < 12; i++) fs.writeFileSync(path.join(src, 'f' + i + '.bin'), crypto.randomBytes(300 * 1024));
  fs.writeFileSync(path.join(src, 'sub', 'a.txt'), 'hello');
  fs.writeFileSync(path.join(src, 'sub', 'deep', 'b.txt'), 'deeper');
  const before = {};
  for (const f of fs.readdirSync(src)) if (f.endsWith('.bin')) before[f] = [sha(path.join(src, f)), fs.statSync(path.join(src, f)).mtimeMs];

  const t = new Transfer({ dataDir: path.join(root, 'data'), log, parallel: 3 });
  await t.addSources([src], dest);
  assert.equal(t.state.job.files.length, 14, '14 files found');
  await t.start();
  await waitState(t, ['done']);
  assert.deepEqual(fs.readdirSync(dest), ['src'], 'the folder itself is copied into the destination');
  assert.equal(fs.readdirSync(path.join(dest, 'src')).length, 12 + 1, 'top level copied');
  assert.equal(fs.readFileSync(path.join(dest, 'src', 'sub', 'deep', 'b.txt'), 'utf8'), 'deeper');
  const files = t.state.job.files;
  assert(files.every(f => f.state === 'done'), 'all done');
  assert(files.every(f => f.hash), 'every file has a verified hash');
  for (const f of files) assert.equal(sha(path.join(dest, f.rel)), sha(f.src), 'copied bytes identical');
  console.log('copy + verify: PASS', files.length, 'files');

  for (const f of fs.readdirSync(src)) if (f.endsWith('.bin')) {
    assert.equal(sha(path.join(src, f)), before[f][0], 'source hash unchanged');
    assert.equal(fs.statSync(path.join(src, f)).mtimeMs, before[f][1], 'source mtime unchanged');
  }
  console.log('source never modified: PASS');

  const t2 = new Transfer({ dataDir: path.join(root, 'data2'), log, parallel: 1 });
  const dest2 = path.join(root, 'dest2');
  await t2.addSources([path.join(src, 'f0.bin')], dest2);
  const size0 = fs.statSync(path.join(src, 'f0.bin')).size;
  fs.mkdirSync(dest2, { recursive: true });
  const part = path.join(dest2, 'f0.bin.part');
  fs.writeFileSync(part, fs.readFileSync(path.join(src, 'f0.bin')).subarray(0, Math.floor(size0 * 0.6)));
  await t2.start();
  await waitState(t2, ['done']);
  assert.equal(sha(path.join(dest2, 'f0.bin')), sha(path.join(src, 'f0.bin')), 'resumed copy is identical');
  assert(t2.state.job.files[0].resumedFrom > 0, 'resumed from a byte offset');
  console.log('resume from partial: PASS, from byte', t2.state.job.files[0].resumedFrom);

  const t3 = new Transfer({ dataDir: path.join(root, 'data3'), log, parallel: 1 });
  // Big enough that no disk copies it inside the window below, and the pause is taken the moment
  // the first bytes are seen, not after a fixed sleep: a fast runner disk used to finish the job first.
  const big = path.join(root, 'big.bin');
  const chunk = crypto.randomBytes(1024 * 1024);
  fs.writeFileSync(big, Buffer.concat(Array.from({ length: 96 }, () => chunk)));
  await t3.addSources([big], path.join(root, 'dest3'));
  await t3.start();
  const tStart = Date.now();
  while (!(t3.state.job.files[0].done > 0) && t3.state.job.state === 'running' && Date.now() - tStart < 20000) await sleep(2);
  assert.equal(t3.state.job.state, 'running', 'still copying when the first bytes were seen');
  t3.pause();
  await sleep(300);
  assert.equal(t3.state.job.state, 'paused');
  const t4 = new Transfer({ dataDir: path.join(root, 'data3'), log, parallel: 1 });
  assert.equal(t4.state.job.state, 'paused', 'comes back paused after a restart');
  await t4.start();
  await waitState(t4, ['done']);
  assert.equal(sha(path.join(root, 'dest3', 'big.bin')), sha(big), 'finished after restart');
  console.log('restart + resume: PASS');

  const t5 = new Transfer({ dataDir: path.join(root, 'data5'), log, parallel: 1 });
  const dest5 = path.join(root, 'dest5'); fs.mkdirSync(dest5, { recursive: true });
  fs.writeFileSync(path.join(dest5, 'f1.bin'), 'the old one');
  await t5.addSources([path.join(src, 'f1.bin')], dest5);
  await t5.start();
  await waitState(t5, ['waiting']);
  const pr = t5.snapshot().problems[0];
  assert.equal(pr.cause, 'conflict');
  assert.equal(fs.readFileSync(path.join(dest5, 'f1.bin'), 'utf8'), 'the old one', 'existing file untouched while waiting');
  await t5.approve(pr.id, 'keep-both');
  await waitState(t5, ['done']);
  assert.equal(fs.readFileSync(path.join(dest5, 'f1.bin'), 'utf8'), 'the old one', 'existing file still untouched');
  assert(fs.existsSync(path.join(dest5, 'f1 (2).bin')), 'second copy kept under a second name');
  console.log('conflict -> keep both: PASS');

  const t6 = new Transfer({ dataDir: path.join(root, 'data6'), log, parallel: 1 });
  const dest6 = path.join(root, 'dest6');
  const okFile = path.join(root, 'ok.bin'); fs.writeFileSync(okFile, 'fine');
  const gone = path.join(root, 'gone.bin'); fs.writeFileSync(gone, 'here for now');
  await t6.addSources([okFile, gone], dest6);
  fs.unlinkSync(gone);
  await t6.start();
  await waitState(t6, ['waiting', 'done'], 30000);
  const snap6 = t6.snapshot();
  assert(fs.existsSync(path.join(dest6, 'ok.bin')), 'the good file still landed');
  assert.equal(snap6.problems.length, 1, 'the missing one became one problem with a proposal');
  assert(snap6.problems[0].what.length > 10, 'the problem says what it will do');
  console.log('failure does not stop the queue: PASS ->', snap6.problems[0].cause);
  await t6.approve(snap6.problems[0].id, 'skip');
  await waitState(t6, ['done']);
  console.log('approve skip: PASS');

  console.log('ALL PASS');
})().catch(e => { console.error('FAIL', e); process.exit(1); });
