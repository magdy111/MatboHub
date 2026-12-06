// The speed history behind the graph: bounded, decimated, and sent to the window as a
// delta. The graph is drawn against progress, so the history has to survive a two-hour job
// at a fixed cost, and the window must never be sent the whole series four times a second.
//
// Run: node test/graph-series.js
const fs = require('fs'), path = require('path'), os = require('os');
const { Transfer } = require('../src/engine');

const out = [];
const ok = (n, c, extra = '') => { const l = `${c ? 'PASS' : 'FAIL'}  ${n}${extra ? '  [' + extra + ']' : ''}`; out.push(l); console.log(l); };
const sleep = ms => new Promise(r => setTimeout(r, ms));

(async () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'trgraph-'));
  const log = { info() {}, warn() {}, error() {}, report() {} };

  // 1. the buffer never grows past its size, and the first point is kept
  const t = new Transfer({ dataDir: path.join(root, 'd1'), log, parallel: 1 });
  let now = 0;
  for (let i = 0; i < 5000; i++) { t.recordSample(i * 1024 * 1024, now); now += 300; }
  ok('the history stops at 388 points', t.seriesN <= 388, `n=${t.seriesN}`);
  ok('the first point is still the start of the job', t.seriesP[0] === 0, `p0=${t.seriesP[0]}`);
  ok('progress only goes forward', (() => { for (let i = 1; i < t.seriesN; i++) if (t.seriesP[i] < t.seriesP[i - 1]) return false; return true; })());
  ok('the sampling interval grew instead of the buffer', t.seriesMs > 250, `ms=${t.seriesMs}`);
  const bytes = t.seriesP.byteLength + t.seriesV.byteLength;
  ok('the history costs the same for any length of job', bytes === 388 * 8 * 2, `${bytes} bytes`);

  // 2. what a push carries: the whole series once, then only the new points
  const first = t.seriesSlice();
  ok('the first slice is the whole series', first.from === 0 && first.p.length === t.seriesN, `from=${first.from} n=${first.p.length}`);
  // reading is pure: an API reply carrying a snapshot must not swallow points the window
  // has not been sent yet. push() is what moves the marker.
  const again = t.seriesSlice();
  ok('reading twice gives the same slice', again.from === first.from && again.p.length === first.p.length, `n=${again.p.length}`);
  t.seriesSent = t.seriesN; t.seriesReset = false;
  t.recordSample(999999999, now += 100000);
  const delta = t.seriesSlice();
  ok('one new point is one number pair', delta.p.length === 1, `n=${delta.p.length}`);
  const payload = JSON.stringify({ from: delta.from, p: delta.p, v: delta.v });
  ok('a delta push is tiny', payload.length < 80, `${payload.length} bytes`);

  // 3. the first push of a job carries the whole series, and the size is bounded
  const t2 = new Transfer({ dataDir: path.join(root, 'd2'), log, parallel: 1 });
  let now2 = 0;
  for (let i = 0; i < 388; i++) { t2.recordSample(i * 1000, now2); now2 += 260; }
  const whole = t2.seriesSlice();
  const wholeBytes = JSON.stringify(whole).length;
  ok('a full first push stays small', wholeBytes < 8000, `${wholeBytes} bytes for ${whole.p.length} points`);

  // 4. a real job fills the history from real progress, and a new job starts a new one
  const src = path.join(root, 'src'); fs.mkdirSync(src, { recursive: true });
  for (let i = 0; i < 8; i++) fs.writeFileSync(path.join(src, `f${i}.bin`), Buffer.alloc(8 * 1024 * 1024, i));
  const t3 = new Transfer({ dataDir: path.join(root, 'd3'), log, parallel: 1 });
  const pushes = [];
  t3.emit = s => pushes.push(s);
  await t3.addSources([src], path.join(root, 'dest3'));
  ok('a new job starts with an empty history', t3.seriesN === 0, `n=${t3.seriesN}`);
  await t3.start();
  await sleep(1500);
  ok('a running job records points', t3.seriesN > 0, `n=${t3.seriesN}`);
  const sizes = pushes.slice(1).map(s => JSON.stringify(s.series || {}).length);
  const biggest = Math.max(...sizes, 0);
  ok('later pushes carry a delta, not the series', biggest < 200, `biggest=${biggest} bytes over ${sizes.length} pushes`);
  const last = pushes[pushes.length - 1].series;
  ok('the series in a push is the same history', last.from + last.p.length <= t3.seriesN, `from=${last.from} n=${last.p.length}`);

  await t3.clear();
  ok('clearing the job clears the history', t3.seriesN === 0, `n=${t3.seriesN}`);

  const failed = out.filter(l => l.startsWith('FAIL')).length;
  console.log(failed ? `${failed} FAILED` : 'all passed');
  process.exit(failed ? 1 : 0);
})();
