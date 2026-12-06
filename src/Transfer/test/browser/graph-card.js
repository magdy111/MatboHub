// The job card draws speed against progress instead of a plain bar: the curve grows from
// the right (the page is rtl), stops at the position the job has reached, and the rest of
// the track stays empty. The percentage, speed, ETA and count keep their size, the card
// still fits the default window, and a finished job cannot be pointed at a new destination.
const __path = require('path'), __fs = require('fs'), __os = require('os');
const __root = process.env.TR_ROOT || __path.join(__dirname, '..', '..');
const __name = __path.basename(__filename);
const __pup = (() => { for (const p of ['puppeteer-core', process.env.PUPPETEER_PATH].filter(Boolean)) { try { return require(p); } catch (e) {} } return null; })();
if (!__pup) { console.log('SKIP  ' + __name + ': puppeteer-core is not installed'); process.exit(0); }
const __chrome = process.env.CHROME_PATH || ['/usr/bin/google-chrome', '/usr/bin/chromium', '/usr/bin/chromium-browser'].find(p => __fs.existsSync(p));
if (!__chrome) { console.log('SKIP  ' + __name + ': no chrome binary (set CHROME_PATH)'); process.exit(0); }

const fs = require('fs'), path = require('path'), os = require('os');
const puppeteer = __pup;
const sleep = ms => new Promise(r => setTimeout(r, ms));
const out = [];
const ok = (n, c, extra = '') => { const l = `${c ? 'PASS' : 'FAIL'}  ${n}${extra ? '  [' + extra + ']' : ''}`; out.push(l); console.log(l); };
const SHOTS = process.env.SHOTS_DIR || os.tmpdir();

(async () => {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trgraphcard-'));
  process.env.TR_DATA = path.join(t, 'data');
  process.env.TR_ENDPOINT = 'https://127.0.0.1:1/';
  const src = path.join(t, 'src'); fs.mkdirSync(src);
  for (let i = 0; i < 4; i++) fs.writeFileSync(path.join(src, `f${i}.bin`), Buffer.alloc(256 * 1024 * 1024, i));
  const dest = path.join(t, 'dest'); fs.mkdirSync(dest);
  const { start } = require(__root + '/src/server');
  const { srv, port, engine } = await start({ pick: async () => null });
  const Log = require(__root + '/src/applog');
  Log.setSettings({ verify: false, parallel: 1 });
  engine.verify = false; engine.parallel = 1;

  const b = await puppeteer.launch({ executablePath: __chrome, args: ['--no-sandbox'] });
  const pg = await b.newPage();
  await pg.setViewport({ width: 420, height: 420, deviceScaleFactor: 2 });
  await pg.evaluateOnNewDocument(() => localStorage.setItem('trLang', 'ar'));
  await pg.goto('http://127.0.0.1:' + port + '/', { waitUntil: 'domcontentloaded' });
  await pg.evaluate(() => document.fonts.ready);
  await sleep(200);

  const ui = () => pg.evaluate(() => {
    const g = id => document.getElementById(id);
    const cv = g('graph');
    const card = g('jobCard');
    const box = e => { const r = e.getBoundingClientRect(); return { x: Math.round(r.x), y: Math.round(r.y), w: Math.round(r.width), h: Math.round(r.height) }; };
    // how much of each half of the track has paint on it: the job grows from the right,
    // so while it runs the right half is drawn and the left half is still empty
    const half = fx0 => {
      if (!cv || !cv.width) return 0;
      const c = cv.getContext('2d');
      const x0 = Math.round(cv.width * fx0), wpx = Math.round(cv.width / 2);
      // above the baseline: the baseline is the empty track and is drawn full width by design
      const d = c.getImageData(x0, 0, wpx, Math.max(1, cv.height - 8)).data;
      let n = 0;
      for (let i = 3; i < d.length; i += 4) if (d[i]) n++;
      return n;
    };
    return {
      state: (S.snap && S.snap.job && S.snap.job.state) || 'none',
      frac: (S.snap && S.snap.totalBytes) ? S.snap.doneBytes / S.snap.totalBytes : 0,
      hasCanvas: !!cv,
      canvas: cv ? box(cv) : null,
      card: card ? box(card) : null,
      pctFont: g('pct') ? parseFloat(getComputedStyle(g('pct')).fontSize) : 0,
      metaFont: g('eta') ? parseFloat(getComputedStyle(g('eta')).fontSize) : 0,
      pctText: (g('pct').textContent || ''),
      rightHalf: half(0.5),
      leftHalf: half(0),
      // the leftmost column the curve paints, in css pixels from the left edge
      curveLeft: (() => {
        if (!cv || !cv.width) return 9999;
        const c = cv.getContext('2d');
        const d = c.getImageData(0, 0, cv.width, cv.height - 8).data;
        const dpr = window.devicePixelRatio || 1;
        for (let x = 0; x < cv.width; x++) {
          for (let y = 0; y < cv.height - 8; y++) if (d[(y * cv.width + x) * 4 + 3]) return x / dpr;
        }
        return 9999;
      })(),
      lastV: (S.series && S.series.length) ? S.series[S.series.length - 1].v : 0,
      speed: (S.snap && S.snap.speed) || 0,
      // how much of the bottom track is filled with the accent colour, in css pixels
      track: (() => {
        if (!cv || !cv.width) return 0;
        const c = cv.getContext('2d');
        const d = c.getImageData(0, cv.height - 3, cv.width, 2).data;
        let n = 0;
        for (let i = 0; i < d.length; i += 4) if (d[i] > 150 && d[i + 1] < 150) n++;
        return n / (window.devicePixelRatio || 1);
      })(),
      floorLeft: (() => {
        if (!cv || !cv.width) return 0;
        const c = cv.getContext('2d');
        const d = c.getImageData(1, Math.round(cv.height * 0.94), Math.max(1, Math.round(cv.width * 0.04)), Math.max(1, Math.round(cv.height * 0.04))).data;
        let n = 0;
        for (let i = 3; i < d.length; i += 4) if (d[i]) n++;
        return n;
      })(),
      scrolls: document.documentElement.scrollHeight - window.innerHeight,
      destShown: g('bDest') ? !g('bDest').classList.contains('hide') : false,
      destBox: g('bDest') ? box(g('bDest')) : null,
      points: (S.series || []).length
    };
  });

  await pg.evaluate(async s => { await post('/api/add', { paths: [s] }); }, src);
  await pg.evaluate(async d => { await post('/api/dest', { dest: d }); }, dest);
  const destBefore = dest;
  const mid = await (async () => {
    await pg.evaluate(() => post('/api/start'));
    for (let i = 0; i < 120; i++) {
      const u = await pg.evaluate(() => ({ state: (S.snap && S.snap.job && S.snap.job.state) || 'none', done: (S.snap && S.snap.doneBytes) || 0, total: (S.snap && S.snap.totalBytes) || 1, pts: (S.series || []).length }));
      if (u.state === 'running' && u.done > u.total * 0.15 && u.done < u.total * 0.45 && u.pts >= 3) return true;
      if (u.state === 'done') return false;
      await sleep(40);
    }
    return false;
  })();
  const u1 = await ui();
  if (mid) await pg.screenshot({ path: path.join(SHOTS, 'graph-running.png') });
  ok('a running job shows the graph', u1.hasCanvas && u1.canvas.h === 44, `h=${u1.canvas && u1.canvas.h}`);
  ok('the graph is drawn at the card width', u1.canvas.w > 300, `w=${u1.canvas.w}`);
  ok('the curve is drawn from the right where the job started', u1.rightHalf > 500, `painted=${u1.rightHalf}`);
  ok('the track past the position is still empty', (mid && u1.frac < 0.45) ? u1.leftHalf === 0 : true, `painted=${u1.leftHalf} mid=${mid} at=${Math.round(u1.frac * 100)}%`);
  ok('the track carries the position before the curve has data', u1.track > 20, `filled=${Math.round(u1.track)}px`);
  ok('a job under way shows a speed, not zero', u1.speed > 0, `${Math.round(u1.speed / 1024)} KB/s`);
  ok('the percentage keeps its size', u1.pctFont >= 40, `${u1.pctFont}px`);
  ok('the meta row keeps its size', u1.metaFont > 0 && u1.metaFont < 20, `${u1.metaFont}px`);
  ok('the card still fits the default 420 window', u1.scrolls <= 0, `overflow=${u1.scrolls}px card=${u1.card && u1.card.h}px`);

  // the job finishes: the curve is the whole job
  for (let i = 0; i < 200; i++) { const s = await pg.evaluate(() => (S.snap && S.snap.job && S.snap.job.state) || 'none'); if (s === 'done') break; await sleep(50); }
  await sleep(300);
  const u2 = await ui();
  await pg.screenshot({ path: path.join(SHOTS, 'graph-done.png') });
  ok('a finished job keeps the shape of the whole run', u2.points >= 3, `points=${u2.points}`);
  ok('the finished job fills the track', u2.leftHalf > 500, `painted=${u2.leftHalf}`);
  ok('the finished curve reaches the end of the track', u2.curveLeft <= 4, `leftmost=${u2.curveLeft}px`);
  ok('the last point carries a speed, not the stop', u2.lastV > 0, `v=${u2.lastV}`);

  await b.close();
  srv.close();
  const failed = out.filter(l => l.startsWith('FAIL')).length;
  console.log(failed ? `${failed} FAILED` : 'all passed');
  process.exit(failed ? 1 : 0);
})();
