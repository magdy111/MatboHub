// The cancel control: it exists, it is not the biggest thing on the card, one click does not
// throw the job away, the second one does, and the labels are right in both languages.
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
const SIZE = 3 * 1024 * 1024 * 1024;
const out = [];
const ok = (n, c, extra = '') => out.push(`${c ? 'PASS' : 'FAIL'}  ${n}${extra ? '  [' + extra + ']' : ''}`);


(async () => {
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trcancel-'));
  process.env.TR_DATA = path.join(t, 'data');
  process.env.TR_ENDPOINT = 'https://127.0.0.1:1/';
  const src = path.join(t, 'library.pkg');
  fs.writeFileSync(src, ''); fs.truncateSync(src, SIZE);
  const dest = path.join(t, 'dest'); fs.mkdirSync(dest);
  const { start } = require(__root + '/src/server');
  const { srv, port, engine } = await start({ pick: async () => null });
  const Log = require(__root + '/src/applog');
  Log.setSettings({ verify: false, parallel: 1 });
  engine.verify = false; engine.parallel = 1;

  const b = await puppeteer.launch({ executablePath: __chrome, args: ['--no-sandbox'] });
  const pg = await b.newPage();
  await pg.setViewport({ width: 420, height: 640, deviceScaleFactor: 2 });
  await pg.evaluateOnNewDocument(() => localStorage.setItem('trLang', 'ar'));
  await pg.goto('http://127.0.0.1:' + port + '/', { waitUntil: 'domcontentloaded' });
  await pg.evaluate(() => document.fonts.ready);
  await sleep(200);

  const state = () => (engine.state.job ? engine.state.job.state : null);
  const btn = () => pg.evaluate(() => {
    const c = document.getElementById('bCancel'), p = document.getElementById('bPrimary');
    const cb = c.getBoundingClientRect(), pb = p.getBoundingClientRect();
    const cs = getComputedStyle(c);
    return { shown: !c.classList.contains('hide'), text: c.textContent, warn: c.classList.contains('warn'), title: c.title,
      w: Math.round(cb.width), pw: Math.round(pb.width), bg: cs.backgroundColor, hidden: c.offsetParent === null };
  });

  // nothing to cancel yet
  ok('with no job the cancel control is not on the card', !(await btn()).shown);

  await pg.evaluate(async s => { await post('/api/add', { paths: [s] }); }, src);
  await pg.evaluate(async d => { await post('/api/dest', { dest: d }); }, dest);
  await pg.evaluate(async () => { await post('/api/start'); });
  for (let i = 0; i < 200 && state() !== 'running'; i++) await sleep(25);
  await sleep(150);

  const a = await btn();
  ok('a running job has a cancel control', a.shown && !a.hidden, a.text);
  ok('it says cancel, in Arabic', a.text === 'إلغاء', JSON.stringify(a.text));
  ok('it is not the widest control on the card', a.w < a.pw, `${a.w}px against the primary button's ${a.pw}px`);
  ok('it is not the orange of the primary button', a.bg !== 'rgb(200, 112, 61)', a.bg);
  ok('it says what it will do', /يوقف النقل/.test(a.title), a.title.slice(0, 30));

  await pg.click('#bCancel');
  await sleep(200);
  const armed = await btn();
  ok('one click does not cancel a running job', state() === 'running', String(state()));
  ok('one click asks for confirmation on the control itself', armed.text === 'تأكيد الإلغاء' && armed.warn, armed.text);

  await sleep(4300);
  const expired = await btn();
  ok('the confirmation goes away if it is not used', expired.text === 'إلغاء' && !expired.warn && state() === 'running', `${expired.text}, job ${state()}`);

  await pg.click('#bCancel');
  await sleep(100);
  await pg.click('#bCancel');
  for (let i = 0; i < 200 && state() !== 'cancelled'; i++) await sleep(25);
  ok('the second click cancels the job', state() === 'cancelled', String(state()));
  await sleep(400);
  const after = await btn();
  ok('a cancelled job has nothing left to cancel', !after.shown, after.text);
  const parts = fs.readdirSync(dest).filter(f => f.endsWith('.part'));
  ok('no half-copied file is left behind', parts.length === 0, parts.join(',') || 'none');

  // English
  await pg.evaluate(async s => { await post('/api/add', { paths: [s] }); }, src);
  await pg.evaluate(async d => { await post('/api/dest', { dest: d }); }, dest);
  await pg.evaluate(async () => { await post('/api/start'); });
  for (let i = 0; i < 200 && state() !== 'running'; i++) await sleep(25);
  await pg.click('#bLang');
  await sleep(200);
  const en = await btn();
  ok('the English window says Cancel', en.text === 'Cancel', JSON.stringify(en.text));
  await pg.click('#bCancel');
  await sleep(150);
  const en2 = await btn();
  ok('and asks for confirmation in English', en2.text === 'Confirm cancel', JSON.stringify(en2.text));
  await pg.click('#bCancel');
  for (let i = 0; i < 200 && state() !== 'cancelled'; i++) await sleep(25);
  ok('the English control cancels too', state() === 'cancelled', String(state()));

  await pg.screenshot({ path: __path.join(require('os').tmpdir(), 'cancel-shots.png') }).catch(() => {});
  await pg.close(); await b.close(); srv.close();
  console.log(out.join('\n'));
  const bad = out.filter(l => l.startsWith('FAIL')).length;
  console.log(bad ? `\n${bad} FAILED` : '\nall passed');
  fs.rmSync(t, { recursive: true, force: true });
  process.exit(bad ? 1 : 0);
})().catch(e => { console.error('ERR', e.stack); process.exit(1); });
