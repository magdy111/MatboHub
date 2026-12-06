// A source drive that goes away is one wait for the drive, not a card per file to retry and skip.
const fs = require('fs'), path = require('path'), os = require('os');
const { Transfer } = require(path.join(__dirname, '..', 'src', 'engine'));
const C = require(path.join(__dirname, '..', 'src', 'classify'));
const sleep = ms => new Promise(r => setTimeout(r, ms));
let bad = 0;
const ok = (n, c, x = '') => { console.log(`${c ? 'PASS' : 'FAIL'}  ${n}${x ? '  [' + x + ']' : ''}`); if (!c) bad++; };

(async () => {
  ok('classify: source-offline has English and Arabic', !!C.CAUSES['source-offline'].en.cause && !!C.CAUSES['source-offline'].ar.cause);
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'tr-srcoff-'));
  const src = path.join(t, 'card'), dest = path.join(t, 'out');
  fs.mkdirSync(src, { recursive: true });
  const names = ['a.mov', 'b.mov', 'c.mov'];
  for (const n of names) fs.writeFileSync(path.join(src, n), Buffer.alloc(64 * 1024, 7));
  const e = new Transfer({
    dataDir: path.join(t, 'data'),
    log: { info: () => {}, warn: () => {}, error: () => {}, report: () => {}, settings: () => ({ lang: 'en', parallel: 2, verify: true }) },
    emit: () => {}
  });
  e.parallel = 2; e.driveWaitMs = 100;
  let gone = true;
  e.sourceOffline = async () => gone;
  await e.addSources([src], dest);
  const keep = path.join(t, 'keep'); fs.mkdirSync(keep);
  for (const n of names) { fs.renameSync(path.join(src, n), path.join(keep, n)); } // the drive vanishes
  await e.start();
  const until = Date.now() + 15000;
  while (Date.now() < until && e.state.job.state !== 'waiting') await sleep(50);
  const probs = e.snapshot().problems;
  ok('one card, and it names the source drive', probs.length === 1 && probs[0].cause === 'source-offline', probs.map(p => p.cause).join(','));
  await e.approve(probs[0].id, 'retry');
  await sleep(350);
  ok('approving waits instead of retrying and skipping', e.snapshot().counts.blocked === 3, String(e.snapshot().counts.blocked));
  for (const n of names) fs.renameSync(path.join(keep, n), path.join(src, n)); // the drive returns
  gone = false;
  const u2 = Date.now() + 15000;
  while (Date.now() < u2 && e.state.job.state !== 'done') await sleep(50);
  ok('the files carry on and finish when it returns', e.state.job.state === 'done' && fs.readdirSync(dest).length >= 1, e.state.job.state);
  fs.rmSync(t, { recursive: true, force: true });
  process.exit(bad ? 1 : 0);
})();
