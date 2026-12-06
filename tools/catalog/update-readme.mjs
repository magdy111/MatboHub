#!/usr/bin/env node
// Keeps README.md in step with the release being published.
//
// Run by every release workflow, in the same step and the same commit as catalog.json.
// It replaces only the version text for the app being released. It fails when it cannot
// find what it should replace, so a release can never leave an old version in the README.
//
// Usage:
//   node tools/catalog/update-readme.mjs --app teleport --version 1.0.3 [--readme README.md]
//   node tools/catalog/update-readme.mjs --check [--catalog catalog.json] [--readme README.md]
//
// --check compares every app's release link in the README with catalog.json and fails on
// any difference (the frozen id "appshub" is skipped, it has no README entry).

import fs from 'node:fs';

const arg = n => { const i = process.argv.indexOf('--' + n); return i < 0 ? null : process.argv[i + 1]; };
const readmePath = arg('readme') || 'README.md';
const fail = m => { console.error('README update failed: ' + m); process.exit(1); };
const esc = s => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
const VER = '[0-9][0-9A-Za-z.+-]*';
const linkRe = id => new RegExp('(releases/tag/' + esc(id) + '-v)' + VER, 'g');

let text = fs.readFileSync(readmePath, 'utf8');

if (process.argv.includes('--check')) {
  const cat = JSON.parse(fs.readFileSync(arg('catalog') || 'catalog.json', 'utf8').replace(/^\uFEFF/, ''));
  let bad = 0;
  for (const a of cat.apps) {
    if (a.id === 'appshub') continue;
    const found = [...text.matchAll(linkRe(a.id))];
    const want = a.tag;
    const urls = [...text.matchAll(new RegExp('releases/tag/(' + esc(a.id) + '-v' + VER + ')', 'g'))].map(m => m[1]);
    if (!urls.length) { console.error(`${a.id}: no release link in README`); bad++; continue; }
    for (const u of urls) if (u !== want) { console.error(`${a.id}: README has ${u}, catalog has ${want}`); bad++; }
    if (a.id === 'matbo-hub') {
      const v = a.version;
      for (const [label, re] of hubPatterns()) {
        const ms = [...text.matchAll(re.re)];
        if (!ms.length) { console.error(`${label}: not found`); bad++; }
        for (const m of ms) if (m[1] !== v) { console.error(`${label}: README has ${m[1]}, catalog has ${v}`); bad++; }
      }
    }
  }
  if (bad) fail(`${bad} mismatch(es) between README and catalog`);
  console.log('README matches catalog.json');
  process.exit(0);
}

function hubPatterns() {
  return [
    ['installer file name', { re: new RegExp('MatboHub-Setup-(' + VER + ')\\.exe', 'g'), mk: v => 'MatboHub-Setup-' + v + '.exe' }],
    ['English release page text', { re: new RegExp('\\[(' + VER + ') release page\\]', 'g'), mk: v => '[' + v + ' release page]' }],
    ['Arabic release page text', { re: new RegExp('صفحة الإصدار (' + VER + ')\\]', 'g'), mk: v => 'صفحة الإصدار ' + v + ']' }],
  ].map(([label, o]) => ({ 0: label, 1: o, label, re: o.re, mk: o.mk, [Symbol.iterator]: function* () { yield label; yield o; } }));
}

const app = arg('app'), version = arg('version');
if (!app || !version) fail('--app and --version are required');
const before = text;

// The release link: one per place the README mentions this app.
const links = [...text.matchAll(linkRe(app))];
if (links.length < 2) fail(`found ${links.length} release link(s) for ${app}, expected at least 2 (table and details)`);
text = text.replace(linkRe(app), '$1' + version);

if (app === 'matbo-hub') {
  for (const p of hubPatterns()) {
    const n = [...text.matchAll(p.re)].length;
    if (!n) fail(`${p.label} not found in ${readmePath}`);
    text = text.replace(p.re, (m, v) => m.replace(v, version));
  }
}

if (text === before) console.log(`README already shows ${app} ${version}; no change`);
else { fs.writeFileSync(readmePath, text, 'utf8'); console.log(`README now shows ${app} ${version}`); }
