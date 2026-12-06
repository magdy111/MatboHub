// Bidi isolation in the Transfer window: every path, name and number that is drawn inside an
// Arabic sentence must be wrapped in an isolate (FSI U+2068 ... PDI U+2069), or the bidi
// algorithm reorders it - a path splits at its slashes, a number jumps across the line.
// Runs the page's own inline script against a small fake DOM, so this is the real render
// code, not a copy of it.
// Run: node /downloads/tests/bidi-transfer.js   (TR_UI to point at another copy)
'use strict';
const fs = require('fs'), path = require('path'), vm = require('vm');

const UI = process.env.TR_UI || require('path').join(__dirname, '..', 'ui', 'index.html');
const FSI = '\u2068', PDI = '\u2069';
const out = [];
const ok = (n, c, extra = '') => out.push(`${c ? 'PASS' : 'FAIL'}  ${n}${extra ? '  [' + extra + ']' : ''}`);

function fakeEl(id) {
  const el = {
    id, textContent: '', innerHTML: '', value: '', checked: false, className: '', title: '',
    dataset: {}, style: {}, children: [], onclick: null, oninput: null, onchange: null,
    classList: { add() {}, remove() {}, toggle() {}, contains() { return false; } },
    appendChild(c) { this.children.push(c); return c; },
    remove() {}, _kids: new Map(),
    querySelector(sel) { if (!this._kids.has(sel)) this._kids.set(sel, fakeEl(id + ' ' + sel)); return this._kids.get(sel); },
    querySelectorAll() { return []; }, addEventListener() {}, focus() {}, setAttribute() {}
  };
  return el;
}

function load(lang) {
  const html = fs.readFileSync(UI, 'utf8');
  const scripts = [...html.matchAll(/<script(?![^>]*\bsrc=)[^>]*>([\s\S]*?)<\/script>/g)].map(m => m[1]);
  if (!scripts.length) throw new Error('no inline script in ' + UI);
  const tail = ';globalThis.__t = { render, iso: (typeof iso === "function" ? iso : (x => String(x))), get S() { return S; }, setL(v) { L = v; } };';
  const code = scripts.join('\n;\n') + tail;

  const els = new Map();
  const document = {
    documentElement: { dir: '', lang: '' }, title: '', body: { classList: { add() {}, remove() {}, toggle() {} } },
    getElementById(id) { if (!els.has(id)) els.set(id, fakeEl(id)); return els.get(id); },
    querySelector() { return null; }, querySelectorAll() { return []; },
    createElement() { return fakeEl('new'); }, addEventListener() {}
  };
  const ctx = {
    document, console,
    localStorage: { trLang: lang },
    location: { hash: '' },
    fetch: async () => ({ json: async () => ({}) }),
    Intl, String, Number, Math, JSON, Date, Object, Array, RegExp, Promise, parseInt, parseFloat,
    window: { __APP_TOKEN: '', tr: { win: { minimize() {}, close() {}, mini() {}, expand() {} }, pathOf: () => '' } },
    setTimeout, clearTimeout, setInterval, clearInterval,
    EventSource: class { constructor() { this.onmessage = null; } close() {} addEventListener() {} },
    URLSearchParams, encodeURIComponent, decodeURIComponent, Map, Set, Error, TypeError
  };
  ctx.window.document = document;
  ctx.globalThis = ctx;
  vm.createContext(ctx);
  vm.runInContext(code, ctx);
  return ctx;
}

function snapshot() {
  return {
    job: { id: 'j1', state: 'running', dest: 'D:\\مشروع الكتيب\\نسخة نهائية', totalBytes: 2000, doneBytes: 500 },
    counts: { copied: 1234, total: 20000 },
    active: [{ name: 'مقدمة-الحلقة-الأولى-بنسختها-النهائية.mp4' }],
    speed: 12 * 1024 * 1024, eta: 3725,
    problems: [{
      id: 'p1', count: 3, file: 'D:\\مشروع الكتيب\\صور\\غلاف-الكتيب-النهائي.psd',
      label: 'الاسم أطول من المسموح', what: 'سأقصّر أسماء الملفات والمجلدات حتى يصير المسار كله في حدود المسموح وأكمل.',
      approve: 'موافق، قصّر الاسم', action: 'shorten', cause: 'name-length'
    }],
    list: [{ name: 'غلاف.pdf', size: 1024, state: 'done' }, { name: 'نص.psd', size: 2048, state: 'pending' }],
    listTotal: 20000,
    settings: { parallel: 3, logFile: 'C:\\Users\\magdy\\AppData\\Roaming\\Transfer\\logs\\transfer.log' }
  };
}

function run() {
  const ctx = load('ar');
  const t = ctx.__t;
  t.setL('ar');
  t.S.snap = snapshot();
  t.S.expanded = true;
  t.S.settings = snapshot().settings;
  t.render();

  const d = ctx.document;
  const text = id => (d.getElementById(id).textContent || '');
  const isolated = s => s.includes(FSI) && s.includes(PDI);

  ok('the window is right-to-left', d.documentElement.dir === 'rtl', d.documentElement.dir);
  ok('the destination path is isolated', isolated(text('destPath')) && text('destPath').includes('مشروع'), JSON.stringify(text('destPath').slice(0, 40)));
  ok('the running file name is isolated', isolated(text('jname')), JSON.stringify(text('jname').slice(0, 40)));
  ok('the percentage is isolated as one run', isolated(text('pct')), JSON.stringify(text('pct')));
  ok('the counts are isolated', (text('cnt').match(new RegExp(FSI, 'g')) || []).length === 2, JSON.stringify(text('cnt')));
  ok('the speed and the time left are isolated', isolated(text('speed')) && isolated(text('eta')), JSON.stringify(text('speed') + ' | ' + text('eta')));
  ok('the file count in the header is isolated', isolated(text('expLabel')), JSON.stringify(text('expLabel')));
  ok('the problem count is isolated', isolated(text('probCount')), JSON.stringify(text('probCount')));

  // the problem card, the expanded list and the settings sheet draw through innerHTML and
  // freshly made elements, so read the text they were given
  const prob = d.getElementById('probs');
  ok('a problem card is drawn', prob.children.length === 1, String(prob.children.length));
  if (prob.children.length === 1) {
    const card = prob.children[0];
    const pname = card.querySelector('.pname');
    ok('the path on a problem card is isolated', isolated(pname.textContent) && pname.textContent.includes('غلاف'), JSON.stringify(pname.textContent.slice(0, 44)));
  }
  const files = d.getElementById('files');
  ok('the file list is drawn', files.children.length >= 2, String(files.children.length));
  const first = files.children[0], second = files.children[1];
  ok('a name in the file list is isolated', isolated(first.querySelector('.fn').textContent), JSON.stringify(first.querySelector('.fn').textContent));
  ok('a size in the file list is isolated', isolated(second.querySelector('.fs').textContent), JSON.stringify(second.querySelector('.fs').textContent));
  ok('the "first N of M" line is isolated on both numbers',
    (files.children[files.children.length - 1].textContent.match(new RegExp(FSI, 'g')) || []).length === 2,
    JSON.stringify(files.children[files.children.length - 1].textContent));

  // the mini window is the same job in a smaller frame
  const mini = load('ar');
  mini.__t.setL('ar');
  mini.__t.S.snap = snapshot();
  vm.runInContext('renderMini(S.snap)', mini);
  const mname = mini.document.getElementById('mname').textContent;
  const mmeta = mini.document.getElementById('mmeta').textContent;
  ok('the mini window isolates the file name', isolated(mname), JSON.stringify(mname.slice(0, 40)));
  ok('the mini window isolates its numbers', isolated(mmeta), JSON.stringify(mmeta.slice(0, 50)));

  // The settings sheet fills from its own /api/settings response, which this harness does not
  // serve, so it is not covered here; the same helpers (iso, nf) are what it draws with.

  // English must not change shape: the isolates are invisible, and nothing else moves
  const en = load('en');
  en.__t.setL('en');
  en.__t.S.snap = snapshot();
  en.__t.render();
  const enDest = en.document.getElementById('destPath').textContent;
  ok('in English the path still reads the same', enDest.replace(new RegExp('[' + FSI + PDI + ']', 'g'), '') === 'D:\\مشروع الكتيب\\نسخة نهائية', JSON.stringify(enDest.slice(0, 44)));
  ok('in English the direction is left-to-right', en.document.documentElement.dir === 'ltr', en.document.documentElement.dir);

  // iso is idempotent: a value that is already isolated is not wrapped twice
  const i = load('en').__t.iso;
  ok('isolating twice does not double-wrap', i(i('x')) === i('x'), JSON.stringify(i(i('x'))));
}

try { run(); } catch (e) { out.push('FAIL  the test itself threw: ' + e.message); }
console.log(out.join('\n'));
const bad = out.filter(l => l.startsWith('FAIL')).length;
console.log(`\n${out.length - bad}/${out.length} passed`);
process.exit(bad ? 1 : 0);
