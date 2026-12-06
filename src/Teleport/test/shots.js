// Renders the real UI against the real engine and saves the screenshots used in the
// catalog and the release notes. Linux only (uses the system Chrome); never run in CI.
const puppeteer = require('puppeteer-core'), fs = require('fs'), path = require('path'), os = require('os'), crypto = require('crypto');
const { start } = require('../src/server');
const sleep = ms => new Promise(r => setTimeout(r, ms));
// Draws the 8px grid and the 24px gutter over the real screen, so alignment is
// visible instead of asserted.
const GRID = `(() => {
  if (document.getElementById('gridbox')) return;
  const box = document.createElement('div');
  box.id = 'gridbox';
  box.style.cssText = 'position:fixed;inset:0;pointer-events:none;z-index:99;' +
    'background-image:repeating-linear-gradient(to right, rgba(110,180,255,.11) 0 1px, transparent 1px 8px),' +
    'repeating-linear-gradient(to bottom, rgba(110,180,255,.11) 0 1px, transparent 1px 8px)';
  const l = document.createElement('div');
  l.style.cssText = 'position:fixed;top:0;bottom:0;width:1px;background:rgba(255,140,70,.8);left:24px;z-index:100;pointer-events:none';
  const r = document.createElement('div');
  r.style.cssText = 'position:fixed;top:0;bottom:0;width:1px;background:rgba(255,140,70,.8);right:24px;z-index:100;pointer-events:none';
  document.body.appendChild(box); document.body.appendChild(l); document.body.appendChild(r);
})()`;
const gridOn = pg => pg.evaluate(GRID);
const gridOff = pg => pg.evaluate(() => { const b = document.getElementById('gridbox'); if (b) b.remove(); document.querySelectorAll('div[style*="rgba(255,140,70"]').forEach(e => e.remove()); });

const OUT = process.env.SHOTS_OUT || '/downloads/app/shots';

(async () => {
  fs.mkdirSync(OUT, { recursive: true });
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trshots-'));
  process.env.TR_DATA = path.join(t, 'data');
  process.env.TR_ENDPOINT = 'https://127.0.0.1:1/';
  const src = path.join(t, 'مشروع الكتيب');
  fs.mkdirSync(path.join(src, 'صور'), { recursive: true });
  fs.mkdirSync(path.join(src, 'فيديو'), { recursive: true });
  const names = ['غلاف.pdf', 'نص.psd', 'صور/01.jpg', 'صور/02.jpg', 'صور/03.jpg', 'فيديو/مقدمة.mp4', 'فيديو/حلقة.mp4', 'ملاحظات.txt'];
  for (const n of names) fs.writeFileSync(path.join(src, n), crypto.randomBytes(2 * 1024 * 1024));
  for (let i = 0; i < 26; i++) fs.writeFileSync(path.join(src, 'فيديو', 'shot' + i + '.mp4'), crypto.randomBytes(30 * 1024 * 1024));

  const dest = path.join(t, 'dest');
  const answers = { files: [src], dir: dest };
  const { srv, port } = await start({ pick: async k => answers[k] });
  const url = 'http://127.0.0.1:' + port + '/';

  const b = await puppeteer.launch({ executablePath: '/usr/bin/google-chrome', args: ['--no-sandbox', '--font-render-hinting=none'], defaultViewport: { width: 420, height: 420, deviceScaleFactor: 2 } });
  const pg = await b.newPage();
  await pg.goto(url, { waitUntil: 'domcontentloaded' });
  await pg.evaluate(() => document.fonts.ready);

  // 1. running
  await pg.evaluate(async (p) => { await fetch('/api/add', { method: 'POST', body: JSON.stringify({ paths: [p] }) }); }, src);
  await pg.evaluate(async (d) => { await fetch('/api/dest', { method: 'POST', body: JSON.stringify({ dest: d }) }); }, dest);
  await pg.evaluate(async () => { await fetch('/api/start', { method: 'POST' }); });
  await pg.waitForFunction(() => parseInt(document.getElementById('pct').textContent) >= 8, { timeout: 30000 });
  await pg.screenshot({ path: path.join(OUT, 'transfer-1-main.png') });
  await gridOn(pg); await sleep(120);
  await pg.screenshot({ path: path.join(OUT, 'transfer-1-main-grid.png') });
  await gridOff(pg);
  console.log('1 main:', await pg.$eval('#pct', e => e.textContent), await pg.$eval('#jname', e => e.textContent));

  // 2. failures: pause, then a conflict plus a file that vanished
  await pg.evaluate(async () => { await fetch('/api/pause', { method: 'POST' }); });
  await pg.evaluate(async () => { await fetch('/api/clear', { method: 'POST' }); });
  fs.mkdirSync(dest, { recursive: true });
  const solo = path.join(t, 'solo');
  fs.mkdirSync(solo);
  fs.writeFileSync(path.join(solo, 'تقرير.pdf'), 'v2');
  fs.writeFileSync(path.join(dest, 'تقرير.pdf'), 'v1');
  fs.writeFileSync(path.join(solo, 'قائمة.csv'), 'a,b');
  fs.writeFileSync(path.join(solo, 'gone.bin'), 'x');
  await pg.evaluate(async (ps) => { await fetch('/api/add', { method: 'POST', body: JSON.stringify({ paths: ps }) }); }, [path.join(solo, 'تقرير.pdf'), path.join(solo, 'قائمة.csv'), path.join(solo, 'gone.bin')]);
  await pg.evaluate(async (d) => { await fetch('/api/dest', { method: 'POST', body: JSON.stringify({ dest: d }) }); }, dest);
  fs.unlinkSync(path.join(solo, 'gone.bin'));
  await pg.evaluate(async () => { await fetch('/api/start', { method: 'POST' }); });
  await pg.waitForFunction(() => document.querySelectorAll('.prob').length >= 2, { timeout: 30000 });
  await sleep(300);
  await pg.setViewport({ width: 420, height: 620, deviceScaleFactor: 2 });
  await sleep(200);
  await pg.screenshot({ path: path.join(OUT, 'transfer-2-failures.png') });
  await gridOn(pg); await sleep(120);
  await pg.screenshot({ path: path.join(OUT, 'transfer-2-failures-grid.png') });
  await gridOff(pg);
  await pg.setViewport({ width: 420, height: 420, deviceScaleFactor: 2 });
  await sleep(150);
  console.log('2 failures:', await pg.$$eval('.prob .chip', els => els.map(e => e.textContent).join(' | ')));

  // 3. resume after a restart: a paused job with a partial file
  await pg.evaluate(async () => { await fetch('/api/clear', { method: 'POST' }); });
  const big = path.join(t, 'big.bin'); fs.writeFileSync(big, crypto.randomBytes(200 * 1024 * 1024));
  const dest3 = path.join(t, 'dest3');
  await pg.evaluate(async (p) => { await fetch('/api/add', { method: 'POST', body: JSON.stringify({ paths: [p] }) }); }, big);
  await pg.evaluate(async (d) => { await fetch('/api/dest', { method: 'POST', body: JSON.stringify({ dest: d }) }); }, dest3);
  await pg.evaluate(async () => { await fetch('/api/start', { method: 'POST' }); });
  await sleep(300);
  await pg.evaluate(async () => { await fetch('/api/pause', { method: 'POST' }); });
  await sleep(600);
  await pg.screenshot({ path: path.join(OUT, 'transfer-3-resume.png') });
  console.log('3 resume:', await pg.$eval('#pct', e => e.textContent), await pg.$eval('#bPrimary', e => e.textContent));

  // 4. settings
  await pg.setViewport({ width: 420, height: 620, deviceScaleFactor: 2 });
  await pg.click('#bSettings');
  await sleep(300);
  await pg.screenshot({ path: path.join(OUT, 'transfer-4-settings.png') });
  await pg.click('#bSetClose');
  await pg.setViewport({ width: 420, height: 420, deviceScaleFactor: 2 });

  // 5. english
  await pg.click('#bLang');
  await sleep(300);
  await pg.screenshot({ path: path.join(OUT, 'transfer-5-en.png') });
  await pg.click('#bSettings'); await sleep(250);
  await pg.screenshot({ path: path.join(OUT, 'transfer-7-settings-en.png') });
  await pg.click('#bSetClose'); await sleep(150);
  console.log('5 en ok');

  // 6. mini
  const mp = await b.newPage();
  await mp.setViewport({ width: 340, height: 96, deviceScaleFactor: 2 });
  await mp.evaluateOnNewDocument(() => { localStorage.trLang = 'ar'; });
  await mp.goto(url + '#mini', { waitUntil: 'domcontentloaded' });
  await sleep(500);
  await mp.screenshot({ path: path.join(OUT, 'transfer-6-mini.png') });
  await gridOn(mp); await sleep(120);
  await mp.screenshot({ path: path.join(OUT, 'transfer-6-mini-grid.png') });
  await gridOff(mp);
  console.log('6 mini ok');

  await b.close(); srv.close(); process.exit(0);
})().catch(e => { console.error(e); process.exit(1); });
