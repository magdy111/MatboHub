// Three Arabic font options on the same frozen screen state, so only the type differs.
const puppeteer = require('puppeteer-core'), fs = require('fs'), path = require('path'), os = require('os'), crypto = require('crypto');
const { start } = require('../src/server');
const sleep = ms => new Promise(r => setTimeout(r, ms));
const OUT = process.env.SHOTS_OUT || '/downloads/app/shots';

(async () => {
  fs.mkdirSync(OUT, { recursive: true });
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trfont-'));
  process.env.TR_DATA = path.join(t, 'data');
  process.env.TR_ENDPOINT = 'https://127.0.0.1:1/';
  const src = path.join(t, 'مشروع الكتيب');
  fs.mkdirSync(path.join(src, 'صور'), { recursive: true });
  for (const n of ['غلاف.pdf', 'نص.psd', 'صور/01.jpg', 'صور/02.jpg', 'ملاحظات.txt']) fs.writeFileSync(path.join(src, n), crypto.randomBytes(2 * 1024 * 1024));
  for (let i = 0; i < 26; i++) fs.writeFileSync(path.join(src, 'shot' + i + '.mp4'), crypto.randomBytes(30 * 1024 * 1024));
  const dest = path.join(t, 'dest'); fs.mkdirSync(dest, { recursive: true });

  const started = await start({ pick: async () => null });
  const { srv, port } = started;
  const b = await puppeteer.launch({ executablePath: '/usr/bin/google-chrome', args: ['--no-sandbox', '--font-render-hinting=none'], defaultViewport: { width: 420, height: 380, deviceScaleFactor: 2 } });
  const url = 'http://127.0.0.1:' + port + '/';

  // one run, paused at a fixed point: every panel then reads the same snapshot
  const ctl = await b.newPage();
  await ctl.goto(url, { waitUntil: 'domcontentloaded' });
  await ctl.evaluate(async p => { await fetch('/api/add', { method: 'POST', body: JSON.stringify({ paths: [p] }) }); }, src);
  await ctl.evaluate(async d => { await fetch('/api/dest', { method: 'POST', body: JSON.stringify({ dest: d }) }); }, dest);
  await ctl.evaluate(async () => { await fetch('/api/start', { method: 'POST' }); });
  await ctl.waitForFunction(() => parseInt(document.getElementById('pct').textContent) >= 20, { timeout: 30000 });
  // capture one real running snapshot and replay it to every panel, so the only
  // difference between the three images is the font
  const snapStr = JSON.stringify(started.engine.snapshot());
  await ctl.evaluate(async () => { await fetch('/api/pause', { method: 'POST' }); });
  await sleep(300);
  const frozen = await ctl.evaluate(() => ({
    pct: document.getElementById('pct').textContent,
    name: document.getElementById('jname').textContent,
    meta: document.querySelector('.meta').textContent.replace(/\s+/g, ' ').trim(),
    footer: document.querySelector('.expander').textContent.replace(/\s+/g, ' ').trim()
  }));
  await ctl.close();
  console.log('frozen:', JSON.stringify(frozen));

  const shots = [];
  for (const [key, label] of [['system', 'الخط الحالي'], ['plex', 'IBM Plex Sans Arabic'], ['cairo', 'Cairo']]) {
    const pg = await b.newPage();
    await pg.evaluateOnNewDocument(str => {
      const FIXED = str;
      window.EventSource = function () {
        const self = this;
        this.onmessage = null;
        setTimeout(() => { if (self.onmessage) self.onmessage({ data: FIXED }); }, 30);
        this.close = function () {};
      };
    }, snapStr);
    await pg.goto(url + '?font=' + key, { waitUntil: 'domcontentloaded' });
    await pg.evaluate(() => document.fonts.ready);
    await pg.waitForFunction(t => {
      const p = document.getElementById('pct');
      return p && p.textContent === t && document.querySelector('.expander');
    }, { timeout: 15000 }, frozen.pct);
    await pg.evaluate(() => document.fonts.ready);
    await sleep(250);
    const got = await pg.evaluate(() => ({
      pct: document.getElementById('pct').textContent,
      name: document.getElementById('jname').textContent,
      meta: document.querySelector('.meta').textContent.replace(/\s+/g, ' ').trim(),
      footer: document.querySelector('.expander').textContent.replace(/\s+/g, ' ').trim()
    }));
    const same = JSON.stringify(got) === JSON.stringify(frozen);
    console.log(key, same ? 'identical' : 'DIFFERS ' + JSON.stringify(got));
    const f = path.join(OUT, 'font-' + key + '.png');
    await pg.screenshot({ path: f });
    shots.push({ f, label });
    await pg.close();
  }
  const rows = shots.map(s => `<div class="c"><div class="l">${s.label}</div><img src="file://${s.f}"></div>`).join('');
  const html = `<html><body style="margin:0;background:#161616;font-family:system-ui,sans-serif">
  <div style="display:flex;gap:18px;padding:18px">${rows}</div>
  <style>.c{display:flex;flex-direction:column;gap:8px}.l{color:#e8e6e3;font-size:15px;text-align:center}img{width:420px;border:1px solid #333;border-radius:8px;display:block}</style>
  </body></html>`;
  const sheet = path.join(t, 'sheet.html');
  fs.writeFileSync(sheet, html);
  const pg = await b.newPage();
  await pg.setViewport({ width: 3 * 420 + 2 * 18 + 36, height: 470, deviceScaleFactor: 2 });
  await pg.goto('file://' + sheet, { waitUntil: 'load' });
  await sleep(300);
  await pg.screenshot({ path: path.join(OUT, 'font-compare.png') });
  console.log('font-compare.png written');
  await b.close(); srv.close(); process.exit(0);
})().catch(e => { console.error(e); process.exit(1); });
