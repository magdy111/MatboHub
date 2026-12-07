// Arabic in the UI is فصحى. This fails on Egyptian colloquial markers so the
// dialect cannot creep back into strings, buttons, hints, errors or the notes.
'use strict';
const fs = require('fs'), path = require('path');
const root = path.join(__dirname, '..');

const MARKERS = new Set([
  'مش', 'بتاع', 'بتاعة', 'بتاعت', 'اللي', 'كده', 'كدا', 'دلوقتي', 'عشان',
  'بقى', 'بقوا', 'حاجة', 'حاجات', 'خلي', 'مفيش', 'عايز', 'عايزة', 'لسه',
  'برضو', 'أوي', 'خلاص', 'يعني', 'دوس', 'فولدر', 'الكليبورد', 'هتلصق',
  'هتظهر', 'هيبقى', 'هيحصل', 'تاني', 'كمان', 'انت', 'انا', 'احنا', 'طب',
  'بيه', 'ياخد', 'تاخد', 'خلينا', 'بص', 'عليك', 'منه', 'ليه', 'فين'
]);
const PHRASES = ['قبل ما', 'زي ما', 'ما فيش', 'على شان'];

const FILES = [
  'ui/index.html',
  'main.js',
  'src/classify.js',
  'src/pastehook.js',
  'src/pastepolicy.js',
  'src/server.js',
  'release-notes/transfer-1.0.0.md'
];

const strip = s => s.replace(/[\u064B-\u0652\u0670]/g, '');  // harakat

let bad = [];
for (const rel of FILES) {
  const p = path.join(root, rel);
  if (!fs.existsSync(p)) continue;
  const lines = fs.readFileSync(p, 'utf8').split('\n');
  lines.forEach((line, i) => {
    if (!/[\u0600-\u06FF]/.test(line)) return;
    const clean = strip(line);
    for (const t of clean.split(/[^\u0621-\u064A]+/)) {
      if (t && MARKERS.has(t)) bad.push(`${rel}:${i + 1}  ${t}  ${line.trim().slice(0, 90)}`);
    }
    for (const ph of PHRASES) {
      if (clean.includes(ph)) bad.push(`${rel}:${i + 1}  ${ph}  ${line.trim().slice(0, 90)}`);
    }
  });
}

if (bad.length) {
  console.error('Egyptian colloquial in user-facing Arabic:');
  for (const b of bad) console.error('  ' + b);
  console.error('\nRewrite these in فصحى.');
  process.exit(1);
}
console.log('i18n ok: no colloquial markers in ' + FILES.length + ' files');
