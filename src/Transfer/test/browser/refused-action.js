// A button whose request never reaches the engine must not look like it worked. Every action
// in the window (start, pause, resume, cancel, approve, new job, the settings switches) used
// to fire its request and ignore the answer, so a refusal was visible only in the log file.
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
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trrefuse-'));
  process.env.TR_DATA = path.join(t, 'data');
  process.env.TR_ENDPOINT = 'https://127.0.0.1:1/';
  const src = path.join(t, 'src'); fs.mkdirSync(src);
  fs.writeFileSync(path.join(src, 'a.bin'), Buffer.alloc(512 * 1024, 3));
  const dest = path.join(t, 'dest'); fs.mkdirSync(dest);

  const { start } = require(__root + '/src/server');
  const { srv, port, engine } = await start({ pick: async () => null });
  const Log = require(__root + '/src/applog');
  Log.setSettings({ verify: false, parallel: 1 });

  const b = await puppeteer.launch({ executablePath: __chrome, args: ['--no-sandbox'] });
  const pg = await b.newPage();
  await pg.setViewport({ width: 420, height: 470, deviceScaleFactor: 2 });
  await pg.evaluateOnNewDocument(() => localStorage.setItem('trLang', 'ar'));
  await pg.goto('http://127.0.0.1:' + port + '/', { waitUntil: 'domcontentloaded' });
  await pg.evaluate(() => document.fonts.ready);
  await sleep(200);

  const toast = () => pg.evaluate(() => {
    const el = document.getElementById('toast');
    return { hidden: el.classList.contains('hide'), text: (el.textContent || '').trim() };
  });
  const primary = () => pg.evaluate(() => document.getElementById('bPrimary').textContent);
  const clearToast = () => pg.evaluate(() => document.getElementById('toast').classList.add('hide'));

  // A job that is ready to start, so the accent button is a real action.
  await pg.evaluate(async s => { await post('/api/add', { paths: [s] }); }, path.join(src, 'a.bin'));
  await pg.evaluate(async d => { await post('/api/dest', { dest: d }); }, dest);
  for (let i = 0; i < 80 && (await primary()) !== 'ابدأ النقل'; i++) await sleep(50);
  ok('the accent button offers to start the job', (await primary()) === 'ابدأ النقل', await primary());

  // The request cannot leave the window: the button must say so, and the job must stay put.
  await clearToast();
  await pg.evaluate(() => { window.__realFetch = window.fetch; window.fetch = () => Promise.reject(new Error('offline')); });
  await pg.click('#bPrimary');
  await sleep(350);
  let s = await toast();
  ok('a start that never reaches the engine says so', !s.hidden && s.text.includes('لم يتم الأمر'), s.text);
  ok('and the job did not start behind his back', engine.state.job && engine.state.job.state !== 'running', engine.state.job ? engine.state.job.state : 'no job');

  // The same for a refusal that comes back as an error rather than a dead connection.
  await clearToast();
  await pg.evaluate(() => {
    window.fetch = (u, o) => Promise.resolve({ json: () => Promise.resolve({ error: 'refused' }) });
  });
  await pg.click('#bPrimary');
  await sleep(350);
  s = await toast();
  ok('an answer carrying an error says so too', !s.hidden && s.text.includes('لم يتم الأمر'), s.text);

  // And with the connection back, the same press works and says nothing.
  await clearToast();
  await pg.evaluate(() => { window.fetch = window.__realFetch; });
  await pg.click('#bPrimary');
  for (let i = 0; i < 200 && (!engine.state.job || engine.state.job.state === 'ready'); i++) await sleep(25);
  s = await toast();
  ok('a start that works stays quiet', s.hidden, s.hidden ? 'nothing shown' : s.text);
  ok('and the job is running', engine.state.job && engine.state.job.state === 'running', engine.state.job ? engine.state.job.state : 'no job');

  await b.close();
  srv.close();
  const failed = out.filter(l => l.startsWith('FAIL')).length;
  console.log(failed ? `\n${failed} failed` : '\nall passed');
  process.exit(failed ? 1 : 0);
})().catch(e => { console.error('FAIL  the test itself threw: ' + (e && e.message)); process.exit(1); });
