// Every StaticResource key the app's XAML asks for must be defined somewhere in that XAML.
// A key that does not exist throws while the page is being constructed, so the page never
// opens: that is a crash, not a cosmetic miss, and a compiler does not see it.
// Run: node tests/hub-xaml-resources/run.js
const fs = require('fs'), path = require('path');

const ROOT = path.join(__dirname, '..', '..', 'src', 'MatboHub.Windows');

// WinUI's own theme resources. They are not in this repository and they exist at runtime.
const BUILT_IN = new Set([
  'DefaultButtonStyle', 'BodyStrongTextBlockStyle', 'CaptionTextBlockStyle', 'BodyTextBlockStyle',
  'SubtitleTextBlockStyle', 'TitleTextBlockStyle', 'BaseTextBlockStyle', 'AccentButtonStyle',
  'TextControlThemeMinHeight', 'ControlContentThemeFontSize'
]);

function xamlFiles(dir, out = []) {
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) { if (entry.name !== 'obj' && entry.name !== 'bin') xamlFiles(full, out); }
    else if (entry.name.endsWith('.xaml')) out.push(full);
  }
  return out;
}

const files = xamlFiles(ROOT);
const used = new Map();
const defined = new Set();

for (const file of files) {
  const text = fs.readFileSync(file, 'utf8');
  for (const m of text.matchAll(/\{StaticResource\s+([A-Za-z0-9_]+)\s*\}/g)) {
    if (!used.has(m[1])) used.set(m[1], path.relative(ROOT, file));
  }
  for (const m of text.matchAll(/x:Key="([A-Za-z0-9_]+)"/g)) defined.add(m[1]);
}

const missing = [...used.keys()].filter(k => !defined.has(k) && !BUILT_IN.has(k)).sort();

if (missing.length === 0) {
  console.log(`ok    ${files.length} XAML files, ${used.size} resource keys used, every one defined`);
  process.exit(0);
}

for (const key of missing) console.log(`FAIL  ${key} is used in ${used.get(key)} and defined nowhere`);
console.log(`${missing.length} undefined resource key(s): a page that asks for one throws when it is constructed`);
process.exit(1);
