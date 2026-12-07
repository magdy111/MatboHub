// A drive that goes away in the middle is the source's own problem, not a file that was
// deleted and not the destination's. This checks the three things that makes true: the
// card says the drive is not connected, approving it waits on the drive the files came
// from, and the files from any other drive finish while that wait runs.
const fs = require('fs'), path = require('path'), os = require('os'), assert = require('assert'), crypto = require('crypto');
const { Transfer } = require('../src/engine');
const log = { info() {}, warn() {}, error() {}, report() {}, settings: () => ({ lang: 'en' }) };
const sleep = ms => new Promise(r => setTimeout(r, ms));

async function waitState(t, want, ms = 20000) {
  const t0 = Date.now();
  while (Date.now() - t0 < ms) {
    const j = t.state.job;
    if (j && want.includes(j.state)) return j;
    await sleep(40);
  }
  throw new Error('timeout waiting for ' + want + ', state ' + (t.state.job && t.state.job.state));
}

async function waitFor(fn, ms = 20000) {
  const t0 = Date.now();
  while (Date.now() - t0 < ms) { if (await fn()) return true; await sleep(40); }
  throw new Error('timeout waiting for a condition');
}

const blob = n => crypto.randomBytes(n);

// ---------------------------------------------------------------- the drive goes away
async function driveGoesAway() {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'tr-source-'));
  const src = path.join(root, 'src'), dest = path.join(root, 'dest');
  fs.mkdirSync(src, { recursive: true });
  const names = ['c0.mov', 'c1.mov', 'c2.mov'];
  for (const n of names) fs.writeFileSync(path.join(src, n), blob(120 * 1024));

  const t = new Transfer({ dataDir: path.join(root, 'data'), log, parallel: 2 });
  t.driveWaitMs = 40; t.driveWaitTotalMs = 8000;      // a tenth of a second instead of an hour
  await t.addSources([src], dest);
  fs.rmSync(src, { recursive: true, force: true });    // the drive is gone before a byte moves
  await t.start();
  await waitState(t, ['waiting']);

  const card = t.snapshot().problems[0];
  assert(card, 'a card is shown');
  assert.equal(card.cause, 'source-offline', 'the card names the source drive, not a deleted file: ' + card.cause);
  assert.equal(card.action, 'wait-source', 'and the answer it offers is to wait for that drive');
  assert.equal(card.count, 3, 'one card covers every file that was on it, got ' + card.count);
  assert(/drive/i.test(card.label), 'the card says the drive is the thing that is missing');

  await t.approve(card.id, 'wait-source');
  await sleep(200);
  assert.equal(t.state.job.state, 'waiting', 'the job waits rather than failing the files');

  // The drive comes back, with the same names.
  fs.mkdirSync(src, { recursive: true });
  for (const n of names) fs.writeFileSync(path.join(src, n), blob(120 * 1024));
  await waitState(t, ['done'], 20000);
  assert(t.state.job.files.every(f => f.state === 'done'), 'every file finished once the drive came back');
  assert.equal(fs.readdirSync(path.join(dest, 'src')).length, 3, 'and all three are at the destination');
  console.log('source drive goes away: PASS, 3 files carried on after it came back');
  fs.rmSync(root, { recursive: true, force: true });
}

// ------------------------------------------------- one file gone, its folder still there
async function fileGoneFolderThere() {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'tr-gone-'));
  const src = path.join(root, 'src'), dest = path.join(root, 'dest');
  fs.mkdirSync(src, { recursive: true });
  fs.writeFileSync(path.join(src, 'keep.mov'), blob(64 * 1024));
  fs.writeFileSync(path.join(src, 'gone.mov'), blob(64 * 1024));

  const t = new Transfer({ dataDir: path.join(root, 'data'), log, parallel: 1 });
  await t.addSources([src], dest);
  fs.rmSync(path.join(src, 'gone.mov'));
  await t.start();
  await waitState(t, ['waiting']);
  const card = t.snapshot().problems[0];
  assert.equal(card.cause, 'source-gone', 'a file deleted on a drive that is still there stays "gone from the source": ' + card.cause);
  assert.equal(t.state.job.files.find(f => f.rel.endsWith('keep.mov')).state, 'done', 'and the other file was copied');
  console.log('one file gone, folder there: PASS, it is not called a dead drive');
  fs.rmSync(root, { recursive: true, force: true });
}

// ------------------------------------------------- the queue is not held by that drive
async function otherDriveKeepsGoing() {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'tr-queue-'));
  const a = path.join(root, 'a'), b = path.join(root, 'b'), dest = path.join(root, 'dest');
  fs.mkdirSync(a, { recursive: true }); fs.mkdirSync(b, { recursive: true });
  fs.writeFileSync(path.join(a, 'a1.mov'), blob(64 * 1024));
  for (let i = 0; i < 4; i++) fs.writeFileSync(path.join(b, 'b' + i + '.mov'), blob(96 * 1024));

  const t = new Transfer({ dataDir: path.join(root, 'data'), log, parallel: 2 });
  t.driveWaitMs = 40; t.driveWaitTotalMs = 8000;
  await t.addSources([a, b], dest);
  fs.rmSync(a, { recursive: true, force: true });     // the first drive is the one that went away
  await t.start();
  await waitFor(() => t.state.job.files.filter(f => f.src.startsWith(b)).every(f => f.state === 'done'));
  assert.equal(t.state.job.files.find(f => f.src.startsWith(a)).state, 'blocked', 'the missing drive holds only its own file');
  const card = t.snapshot().problems[0];
  assert.equal(card.cause, 'source-offline', 'and it is on the card as a drive, not a failure of the queue');
  console.log('the rest of the queue keeps going: PASS, 4 files from the other drive finished');
  fs.rmSync(root, { recursive: true, force: true });
}

(async () => {
  await driveGoesAway();
  await fileGoneFolderThere();
  await otherDriveKeepsGoing();
  console.log('source offline: all PASS');
})().catch(e => { console.error('FAIL', e && e.stack || e); process.exit(1); });
