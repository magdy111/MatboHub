// The accent button must not turn into another action under the finger. When a job finishes,
// the button that was Pause leaves the row; a click where it was does not clear the job.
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
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trprim-'));
  process.env.TR_DATA = path.join(t, 'data');
  process.env.TR_ENDPOINT = 'https://127.0.0.1:1/';
  const src = path.join(t, 'small'); fs.mkdirSync(src);
  fs.writeFileSync(path.join(src, 'a.bin'), Buffer.alloc(2 * 1024 * 1024, 7));
  const dest = path.join(t, 'dest'); fs.mkdirSync(dest);
  const { start } = require(__root + '/src/server');
  const { srv, port, engine } = await start({ pick: async () => null });
  const Log = require(__root + '/src/applog');
  Log.setSettings({ verify: false, parallel: 1 });
  engine.verify = false; engine.parallel = 1;

  const b = await puppeteer.launch({ executablePath: __chrome, args: ['--no-sandbox'] });
  const pg = await b.newPage();
  await pg.setViewport({ width: 420, height: 470, deviceScaleFactor: 2 });
  await pg.evaluateOnNewDocument(() => localStorage.setItem('trLang', 'ar'));
  await pg.goto('http://127.0.0.1:' + port + '/', { waitUntil: 'domcontentloaded' });
  await pg.evaluate(() => document.fonts.ready);
  await sleep(200);

  const ui = () => pg.evaluate(() => {
    const g = id => document.getElementById(id);
    const box = e => { const r = e.getBoundingClientRect(); return { x: Math.round(r.x), y: Math.round(r.y), w: Math.round(r.width), h: Math.round(r.height) }; };
    return {
      primary: { text: g('bPrimary').textContent, shown: !g('bPrimary').classList.contains('hide') && !g('bPrimary').classList.contains('gone'), gone: g('bPrimary').classList.contains('gone'), disabled: g('bPrimary').disabled, ...box(g('bPrimary')) },
      fresh: { text: g('bNew').textContent, shown: !g('bNew').classList.contains('hide'), ...box(g('bNew')) },
      cancel: { shown: !g('bCancel').classList.contains('hide') },
      job: (document.getElementById('jname').textContent || '').replace(/[\u2068\u2069]/g, ''),
      pageState: (S.snap && S.snap.job && S.snap.job.state) || 'none'
    };
  });
  const state = () => (engine.state.job ? engine.state.job.state : null);
  const waitPage = async (want, ms = 8000) => { const t0 = Date.now(); while (Date.now() - t0 < ms) { if ((await ui()).pageState === want) return true; await sleep(50); } return false; };

  // a job that runs long enough to click during, then finishes
  await pg.evaluate(async s => { await post('/api/add', { paths: [s] }); }, path.join(src, 'a.bin'));
  await pg.evaluate(async d => { await post('/api/dest', { dest: d }); }, dest);
  for (let i = 0; i < 60; i++) { const u = await ui(); if (u.primary.text === 'ابدأ النقل') break; await sleep(50); }
  const before = await ui();
  ok('before starting, the accent button offers to start', before.primary.shown && before.primary.text === 'ابدأ النقل', before.primary.text);
  ok('and there is no "new job" control yet', !before.fresh.shown, before.fresh.text);

  await pg.evaluate(async () => { await post('/api/start'); });
  for (let i = 0; i < 400 && state() !== 'done'; i++) await sleep(20);
  await waitPage('done');
  const done = await ui();
  ok('the job is done', state() === 'done', String(state()));
  ok('the accent button that was Pause is gone from the row', !done.primary.shown && done.primary.gone && done.primary.disabled, JSON.stringify(done.primary));
  ok('"new job" is its own quiet control', done.fresh.shown && done.fresh.text === 'مهمة جديدة', `${done.fresh.text}, ${done.fresh.w}px wide`);
  ok('"new job" is not the widest thing in the row', done.fresh.w < 200, `${done.fresh.w}px`);
  ok('nothing offers to cancel a finished job', !done.cancel.shown);

  // a click where the accent button used to be must not clear the finished job
  await pg.mouse.click(before.primary.x + Math.round(before.primary.w / 2), before.primary.y + Math.round(before.primary.h / 2));
  await sleep(300);
  ok('a click where Pause used to be does not clear the job', state() === 'done' && engine.state.job !== null, String(state()));

  // the quiet control does clear it
  await pg.evaluate(() => document.getElementById('bNew').click());
  for (let i = 0; i < 200 && engine.state.job !== null; i++) await sleep(25);
  await waitPage('none');
  ok('the "new job" control clears the finished job', engine.state.job === null, engine.state.job ? engine.state.job.state : 'no job');
  const after = await ui();
  ok('the row is empty again with no job', !after.primary.shown && !after.fresh.shown && !after.cancel.shown);

  // a cancelled job behaves the same way, into a fresh folder so it runs instead of waiting
  const dest3 = path.join(t, 'dest3'); fs.mkdirSync(dest3);
  await pg.evaluate(async s => { await post('/api/add', { paths: [s] }); }, path.join(src, 'a.bin'));
  await pg.evaluate(async d => { await post('/api/dest', { dest: d }); }, dest3);
  await pg.evaluate(async () => { await post('/api/start'); });
  for (let i = 0; i < 200 && state() !== 'running' && state() !== 'done'; i++) await sleep(20);
  await pg.evaluate(async () => { await post('/api/cancel'); });
  for (let i = 0; i < 200 && state() !== 'cancelled'; i++) await sleep(25);
  await waitPage('cancelled');
  const cancelled = await ui();
  ok('a cancelled job also keeps the accent button out of the row', !cancelled.primary.shown && cancelled.primary.gone, cancelled.primary.text);
  ok('and offers "new job" instead', cancelled.fresh.shown && cancelled.fresh.text === 'مهمة جديدة', cancelled.fresh.text);

  // English, into a folder that does not already hold the file, so nothing waits for a decision
  await pg.evaluate(() => document.getElementById('bNew').click());
  for (let i = 0; i < 200 && engine.state.job !== null; i++) await sleep(25);
  await pg.click('#bLang');
  await sleep(150);
  const dest2 = path.join(t, 'dest2'); fs.mkdirSync(dest2);
  await pg.evaluate(async s => { await post('/api/add', { paths: [s] }); }, path.join(src, 'a.bin'));
  await pg.evaluate(async d => { await post('/api/dest', { dest: d }); }, dest2);
  await pg.evaluate(async () => { await post('/api/start'); });
  for (let i = 0; i < 400 && state() !== 'done'; i++) await sleep(20);
  await waitPage('done');
  const en = await ui();
  ok('the English window says New job', en.fresh.text === 'New job' && en.fresh.shown, en.fresh.text);
  ok('and the accent button has left the row there too', !en.primary.shown && en.primary.gone, en.primary.text);

  await pg.screenshot({ path: __path.join(require('os').tmpdir(), 'primary-done-en.png') }).catch(() => {});
  await pg.close(); await b.close(); srv.close();
  console.log(out.join('\n'));
  const bad = out.filter(l => l.startsWith('FAIL')).length;
  console.log(bad ? `\n${bad} FAILED` : '\nall passed');
  fs.rmSync(t, { recursive: true, force: true });
  process.exit(bad ? 1 : 0);
})().catch(e => { console.error('ERR', e.stack); process.exit(1); });
