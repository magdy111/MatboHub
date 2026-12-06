// A finished job has nowhere left to be pointed. The Change control leaves the card, so a
// click where it used to be cannot repoint a job whose files are already where they went.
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

(async () => {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trdest-'));
  process.env.TR_DATA = path.join(t, 'data');
  process.env.TR_ENDPOINT = 'https://127.0.0.1:1/';
  const src = path.join(t, 'src'); fs.mkdirSync(src);
  fs.writeFileSync(path.join(src, 'a.bin'), Buffer.alloc(8 * 1024 * 1024, 3));
  const dest = path.join(t, 'dest'); fs.mkdirSync(dest);
  const other = path.join(t, 'other'); fs.mkdirSync(other);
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
    const r = g('bDest').getBoundingClientRect();
    return {
      state: (S.snap && S.snap.job && S.snap.job.state) || 'none',
      shown: !g('bDest').classList.contains('hide'),
      box: { x: Math.round(r.x), y: Math.round(r.y), w: Math.round(r.width), h: Math.round(r.height) },
      dest: (S.snap && S.snap.job && S.snap.job.dest) || ''
    };
  });

  await pg.evaluate(async s => { await post('/api/add', { paths: [s] }); }, path.join(src, 'a.bin'));
  await pg.evaluate(async d => { await post('/api/dest', { dest: d }); }, dest);
  const ready = await ui();
  ok('a job that can still be pointed somewhere offers Change', ready.shown);
  await pg.evaluate(() => post('/api/start'));
  for (let i = 0; i < 200; i++) { if ((await ui()).state === 'done') break; await sleep(50); }
  await sleep(250);
  const done = await ui();
  ok('a finished job offers no Change control', !done.shown);
  // the click lands where the control used to be
  if (ready.box.w) await pg.mouse.click(ready.box.x + ready.box.w / 2, ready.box.y + ready.box.h / 2);
  await sleep(250);
  const after = await ui();
  ok('a click there does not repoint the finished job', after.dest === done.dest && after.dest === dest, `dest=${after.dest}`);
  // and the engine itself refuses nothing here: the control is what must not be offered
  ok('the job still shows where its files went', done.dest === dest, done.dest);

  await b.close();
  srv.close();
  const failed = out.filter(l => l.startsWith('FAIL')).length;
  console.log(failed ? `${failed} FAILED` : 'all passed');
  process.exit(failed ? 1 : 0);
})();
