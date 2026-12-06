// A press that cannot be carried out has to say so. Three of them used to say nothing at all:
// a picker that fails, a drop with nothing in it to copy, and a request that never reaches the
// engine. Each one is checked here through the control he actually presses.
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
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trsilent-'));
  process.env.TR_DATA = path.join(t, 'data');
  process.env.TR_ENDPOINT = 'https://127.0.0.1:1/';
  const { start } = require(__root + '/src/server');
  // A picker that cannot open is the case this file is about: the window must say so.
  let pickMode = 'throw';
  const { srv, port } = await start({ pick: async () => { if (pickMode === 'throw') throw new Error('the picker could not open'); return []; } });
  const emptyDir = path.join(t, 'empty'); fs.mkdirSync(emptyDir);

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
  const clearToast = () => pg.evaluate(() => document.getElementById('toast').classList.add('hide'));

  // 1. The picker fails: pressing "Add" or the drop zone says nothing to do it with.
  await clearToast();
  await pg.click('#empty');
  await sleep(350);
  let s = await toast();
  ok('a picker that cannot open says so instead of doing nothing', !s.hidden && s.text.includes('تعذّر الاختيار'), s.text);

  // 2. The paths expand to nothing (an empty folder): the app says so rather than looking like
  //    it took them.
  await clearToast();
  await pg.evaluate(p => addPaths([p]), emptyDir);
  await sleep(400);
  s = await toast();
  ok('a drop with nothing in it to copy says so', !s.hidden && s.text.includes('لا يوجد شيء'), s.text);

  // 3. The request never reaches the engine: the button must not be the end of the story.
  await clearToast();
  await pg.evaluate(() => { window.fetch = () => Promise.reject(new Error('offline')); });
  await pg.click('#empty');
  await sleep(350);
  s = await toast();
  ok('a request that fails says so instead of dying in the log', !s.hidden && s.text.length > 0, s.text);

  // 4. And a cancelled picker stays quiet: cancelling is not a failure.
  await pg.evaluate(() => { delete window.fetch; });
  pickMode = 'cancel';
  await pg.reload({ waitUntil: 'domcontentloaded' });
  await sleep(250);
  await clearToast();
  await pg.click('#empty');
  await sleep(350);
  s = await toast();
  ok('a cancelled picker says nothing', s.hidden, s.text);

  await b.close();
  srv.close();
  const failed = out.filter(l => l.startsWith('FAIL')).length;
  console.log(failed ? `\n${failed} failed` : '\nall passed');
  process.exit(failed ? 1 : 0);
})().catch(e => { console.error('FAIL  the test itself threw: ' + (e && e.message)); process.exit(1); });
