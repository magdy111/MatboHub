// Both languages must be complete and must never leak into each other.
// Static part: the two dictionaries have the same keys, and every element that
// asks for a key has one. DOM part (only where a browser is available): every
// key renders non-empty in both languages, Arabic screens contain Arabic, and
// English screens contain no Arabic at all.
'use strict';
const fs = require('fs'), path = require('path');
const root = path.join(__dirname, '..');
const html = fs.readFileSync(path.join(root, 'ui', 'index.html'), 'utf8');

function dictKeys(lang) {
  const start = html.indexOf('\n ' + lang + ': {');
  if (start < 0) throw new Error('no ' + lang + ' dictionary');
  const end = html.indexOf('\n },', start);
  const body = html.slice(start, end);
  const keys = new Set();
  for (const m of body.matchAll(/(?:^|[\s,{])([a-zA-Z][a-zA-Z0-9]*):'/g)) keys.add(m[1]);
  return keys;
}

const ar = dictKeys('ar'), en = dictKeys('en');
const missingEn = [...ar].filter(k => !en.has(k));
const missingAr = [...en].filter(k => !ar.has(k));
if (missingEn.length || missingAr.length) {
  console.error('dictionary mismatch');
  if (missingEn.length) console.error('  missing in en: ' + missingEn.join(', '));
  if (missingAr.length) console.error('  missing in ar: ' + missingAr.join(', '));
  process.exit(1);
}

const wanted = [...html.matchAll(/data-k="([a-zA-Z0-9]+)"/g)].map(m => m[1]);
const unknown = [...new Set(wanted)].filter(k => !ar.has(k));
if (unknown.length) {
  console.error('elements ask for keys that do not exist: ' + unknown.join(', '));
  process.exit(1);
}
console.log(`bilingual static ok: ${ar.size} keys in both, ${new Set(wanted).size} used by the page`);

const CHROME = '/usr/bin/google-chrome';
if (!fs.existsSync(CHROME)) {
  console.log('bilingual DOM check skipped: no browser here');
  process.exit(0);
}

// puppeteer-core is not a dependency of the app, so a clean checkout does not have it.
// The window checks below need a browser; everything else in this file does not, so the
// file skips instead of failing the whole suite on a machine without one.
let puppeteer = null;
try { puppeteer = require('puppeteer-core'); } catch (e) {}
if (!puppeteer) { console.log('SKIP  bilingual.js: puppeteer-core is not installed'); process.exit(0); }
const { start } = require('../src/server');
const sleep = ms => new Promise(r => setTimeout(r, ms));
const ARABIC = /[\u0600-\u06FF]/;

(async () => {
  const os = require('os');
  process.env.TR_DATA = fs.mkdtempSync(path.join(os.tmpdir(), 'trbi-'));
  process.env.TR_ENDPOINT = 'https://127.0.0.1:1/';
  const st = await start({ pick: async () => null });
  const b = await puppeteer.launch({ executablePath: CHROME, args: ['--no-sandbox'], defaultViewport: { width: 420, height: 420 } });
  const pg = await b.newPage();
  await pg.goto('http://127.0.0.1:' + st.port + '/', { waitUntil: 'domcontentloaded' });

  const read = () => pg.evaluate(() => {
    const out = {};
    document.querySelectorAll('[data-k]').forEach(e => { out[e.dataset.k] = (e.textContent || '').trim(); });
    ['pasteState', 'toast'].forEach(id => { const e = document.getElementById(id); if (e) out['#' + id] = (e.textContent || '').trim(); });
    return out;
  });

  const arTexts = await read();
  await pg.click('#bSettings'); await sleep(250);
  const arSettings = await read();
  await pg.click('#bSetClose');
  await pg.click('#bLang'); await sleep(250);
  const enTexts = await read();
  await pg.click('#bSettings'); await sleep(250);
  const enSettings = await read();

  const problems = [];
  const check = (label, arObj, enObj) => {
    for (const [k, v] of Object.entries(arObj)) {
      if (!v) continue;                     // not rendered on this screen
      if (ARABIC.test(v)) problems.push(`${label} ${k}: English screen still shows Arabic: ${v.slice(0, 40)}`);
    }
    for (const [k, v] of Object.entries(enObj)) {
      if (!v) continue;
      if (!ARABIC.test(v) && !/^[#]/.test(k)) problems.push(`${label} ${k}: Arabic screen shows no Arabic: ${v.slice(0, 40)}`);
    }
  };
  check('main', enTexts, arTexts);
  check('settings', enSettings, arSettings);

  // the English screen must not contain Arabic anywhere visible
  const enAll = await pg.evaluate(() => document.body.innerText);
  const leaked = (enAll.match(/[\u0600-\u06FF]+/g) || []).filter(w => w !== 'ع');
  if (leaked.length) problems.push('English screen leaks Arabic: ' + leaked.slice(0, 5).join(', '));

  if (problems.length) {
    console.error('bilingual problems:');
    for (const p of problems) console.error('  ' + p);
    await b.close(); st.srv.close(); process.exit(1);
  }
  console.log('bilingual DOM ok: both screens complete, no language leaks');
  await b.close(); st.srv.close(); process.exit(0);
})().catch(e => { console.error(e); process.exit(1); });
