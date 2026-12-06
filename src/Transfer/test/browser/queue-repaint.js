// Transfer window: a state tick must not rebuild the queue, and must draw the same thing the
// old renderer drew. Runs itself twice: once against the working tree, once against HEAD.
const __path = require('path'), __fs = require('fs'), __os = require('os');
const __root = process.env.TR_ROOT || __path.join(__dirname, '..', '..');
const __name = __path.basename(__filename);
const __pup = (() => { for (const p of ['puppeteer-core', process.env.PUPPETEER_PATH].filter(Boolean)) { try { return require(p); } catch (e) {} } return null; })();
if (!__pup) { console.log('SKIP  ' + __name + ': puppeteer-core is not installed'); process.exit(0); }
const __chrome = process.env.CHROME_PATH || ['/usr/bin/google-chrome', '/usr/bin/chromium', '/usr/bin/chromium-browser'].find(p => __fs.existsSync(p));
if (!__chrome) { console.log('SKIP  ' + __name + ': no chrome binary (set CHROME_PATH)'); process.exit(0); }

const fs = require('fs'), path = require('path'), os = require('os');
const { execFileSync } = require('child_process');

const NAMES = [
  'Orchestral Essentials 2 2.0.0 Setup PC.exe',
  'Orchestral Essentials 2 Installer Mac.pkg',
  'Orchestral Essentials 2 Library Part 1.pkg',
  'Orchestral Essentials 2 Library Part 2.pkg',
  'Orchestral Essentials 2 Library Part 3.pkg',
  'Orchestral Essentials 2 Library Part 4.pkg',
  'Orchestral Essentials 2 Library Part 5.pkg',

  'Orchestral Essentials 2 Library Part 6.pkg',
  'Orchestral Essentials 2 Library Part 7.pkg'
];
const snap = (pctv, eta, done, total) => ({
  job: { id: 'j1', dest: 'D:\\Orchestral Essentials 2', state: 'running', files: total, waitingForDrive: false },
  counts: { copied: done, total },
  speed: 85 * 1024 * 1024, eta, doneBytes: pctv * 10, totalBytes: 1000,
  active: [{ name: NAMES[4], rel: NAMES[4] }],
  problems: [],
  list: NAMES.slice(0, total > 9 ? 9 : total).map((n, i) => ({ name: n, rel: n, size: 4.6e9, done: i < done ? 4.6e9 : 0, state: i < done ? 'done' : 'pending' })),
  listTotal: total
});

async function child(root) {
  const puppeteer = __pup;
  const t = fs.mkdtempSync(path.join(os.tmpdir(), 'trq-'));
  process.env.TR_DATA = path.join(t, 'data');
  process.env.TR_ENDPOINT = 'https://127.0.0.1:1/';
  const { start } = require(root + '/src/server');
  const { srv, port } = await start({ pick: async () => null });
  const b = await puppeteer.launch({ executablePath: __chrome, args: ['--no-sandbox'] });
  const pg = await b.newPage();
  await pg.setViewport({ width: 420, height: 420, deviceScaleFactor: 2 });
  await pg.evaluateOnNewDocument(() => localStorage.setItem('trLang', 'ar'));
  await pg.goto('http://127.0.0.1:' + port + '/', { waitUntil: 'domcontentloaded' });
  await pg.evaluate(() => document.fonts.ready);
  await new Promise(r => setTimeout(r, 200));

  const res = await pg.evaluate(async s => {
    const clone = o => JSON.parse(JSON.stringify(o));
    const raf = () => new Promise(r => requestAnimationFrame(() => setTimeout(r, 0)));
    const count = async (steps) => {
      let nodes = 0, chars = 0, attrs = 0;
      const mo = new MutationObserver(ms => ms.forEach(m => {
        if (m.type === 'childList') nodes += m.addedNodes.length + m.removedNodes.length;
        else if (m.type === 'characterData') chars++;
        else attrs++;
      }));
      mo.observe(document.body, { childList: true, subtree: true, characterData: true, attributes: true });
      for (const st of steps) { S.snap = clone(st); render(); await raf(); }
      mo.disconnect();
      return { nodes, chars, attrs };
    };
    const texts = () => ({
      pct: document.getElementById('pct').textContent,
      jname: document.getElementById('jname').textContent,
      cnt: document.getElementById('cnt').textContent,
      eta: document.getElementById('eta').textContent,
      bar: document.getElementById('bar').style.width,
      primary: document.getElementById('bPrimary').textContent,
      exp: document.getElementById('expLabel').textContent,
      rows: [...document.querySelectorAll('#files > div')].map(d => d.textContent)
    });
    S.expanded = true;
    S.snap = clone(s.base); render(); await raf();
    const base = texts();

    const idle = await count([s.base, s.base, s.base, s.base]);
    const pctOnly = await count([s.pct]);
    const pctAfter = texts();
    const grown = await count([s.done]);
    const grownTexts = texts();
    const more = await count([s.more]);
    const moreTexts = texts();
    const shrunk = await count([s.shrunk]);
    const shrunkTexts = texts();
    const zero = await count([s.zero]);
    const zeroTexts = texts();
    return { base, idle, pctOnly, pctAfter, grown, grownTexts, more, moreTexts, shrunk, shrunkTexts, zero, zeroTexts };
  }, {
    base: snap(30, 61, 2, 9),
    pct: snap(31, 61, 2, 9),
    done: snap(31, 61, 3, 9),
    more: snap(31, 61, 3, 40),
    shrunk: snap(31, 61, 1, 3),
    zero: snap(31, 0, 1, 3)
  });

  await pg.close(); await b.close(); srv.close();
  return res;
}

(async () => {
  const root = process.env.QUEUE_ROOT;
  if (root) {
    process.stdout.write(JSON.stringify(await child(root)));
    return;
  }
  // old renderer: the file as HEAD has it
  const old = '/tmp/tr-old';
  fs.rmSync(old, { recursive: true, force: true });
  fs.cpSync(__root + '', old, { recursive: true });
  // the window as it was before this change, so the test shows what it protects against
  const BASE = process.env.QUEUE_BASE || '0a52b52';
  const headUi = execFileSync('git', ['-C', __root + '/../..', 'show', BASE + ':src/Transfer/ui/index.html'], { maxBuffer: 1 << 26 }).toString();
  fs.writeFileSync(old + '/ui/index.html', headUi);

  const run = r => JSON.parse(execFileSync(process.execPath, [__filename], { env: { ...process.env, QUEUE_ROOT: r }, maxBuffer: 1 << 26 }).toString());
  const now = run(__root + '');
  const then = run(old);

  const out = [];
  const ok = (n, c, extra = '') => out.push(`${c ? 'PASS' : 'FAIL'}  ${n}${extra ? '  [' + extra + ']' : ''}`);

  ok('old renderer rebuilt the queue on every tick (the test bites)', then.idle.nodes > 0, `${then.idle.nodes} nodes in 4 identical ticks`);
  ok('new renderer leaves the queue alone when nothing changed', now.idle.nodes === 0 && now.idle.chars === 0 && now.idle.attrs === 0,
    `${now.idle.nodes} nodes, ${now.idle.chars} text, ${now.idle.attrs} attributes in 4 identical ticks`);
  ok('old renderer rewrote the card for one changed percentage', then.pctOnly.nodes > 0, `${then.pctOnly.nodes} nodes`);
  ok('new renderer touches only the number that changed', now.pctOnly.nodes === 0 && now.pctOnly.chars <= 1 && now.pctOnly.attrs <= 1,
    `${now.pctOnly.nodes} nodes, ${now.pctOnly.chars} text, ${now.pctOnly.attrs} attributes`);
  for (const [name, a, b] of [
    ['first frame', then.base, now.base],
    ['percentage change', then.pctAfter, now.pctAfter],
    ['a file finishing', then.grownTexts, now.grownTexts],
    ['a job longer than the list', then.moreTexts, now.moreTexts],
    ['the list getting shorter', then.shrunkTexts, now.shrunkTexts],
    ['the countdown reaching zero', then.zeroTexts, now.zeroTexts]
  ]) ok(`same screen as before: ${name}`, JSON.stringify(a) === JSON.stringify(b), JSON.stringify(a) === JSON.stringify(b) ? '' : `was ${JSON.stringify(a)} now ${JSON.stringify(b)}`);
  out.push(`INFO  rows on screen: ${now.grownTexts.rows.length}, "more" row present: ${now.moreTexts.rows.length === 10}`);

  console.log(out.join('\n'));
  const bad = out.filter(l => l.startsWith('FAIL')).length;
  console.log(bad ? `\n${bad} FAILED` : '\nall passed');
  process.exit(bad ? 1 : 0);
})().catch(e => { console.error('ERR', e.stack); process.exit(1); });
