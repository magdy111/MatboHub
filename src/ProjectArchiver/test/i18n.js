// Every word the page can show must exist in both languages, and every element that asks
// for a word must find one. A half-translated release is the failure this guards against:
// the app is shipped in Arabic and English, and nothing is allowed to fall back to a key.
const fs = require('fs'), path = require('path');
const html = fs.readFileSync(path.join(__dirname, '..', 'ui', 'index.html'), 'utf8');

// Read the one object literal the page uses for its words, quotes and braces included.
function grabObject(src, start) {
  let depth = 0, quote = null, escape = false;
  for (let i = start; i < src.length; i++) {
    const c = src[i];
    if (quote) {
      if (escape) { escape = false; continue; }
      if (c === '\\') { escape = true; continue; }
      if (c === quote) quote = null;
      continue;
    }
    if (c === "'" || c === '"' || c === '`') { quote = c; continue; }
    if (c === '{') depth++;
    else if (c === '}') { depth--; if (depth === 0) return src.slice(start, i + 1); }
  }
  return null;
}

const at = html.indexOf('const T=');
if (at < 0) { console.log('I18N FAIL no T object in ui/index.html'); process.exit(1); }
const brace = html.indexOf('{', at);
const literal = grabObject(html, brace);
if (!literal) { console.log('I18N FAIL the T object is not closed'); process.exit(1); }
let T;
try { T = new Function('return (' + literal + ');')(); }
catch (e) { console.log('I18N FAIL the T object does not parse: ' + e.message); process.exit(1); }

const bad = [];
const ar = Object.keys(T.ar || {}), en = Object.keys(T.en || {});
if (!ar.length || !en.length) bad.push('one language is missing entirely');
for (const k of ar) if (!(k in T.en)) bad.push('no English for ' + k);
for (const k of en) if (!(k in T.ar)) bad.push('no Arabic for ' + k);
for (const [lang, table] of [['ar', T.ar || {}], ['en', T.en || {}]]) {
  for (const [k, v] of Object.entries(table)) {
    if (typeof v !== 'string' || !v.trim()) bad.push(lang + ' is empty: ' + k);
  }
}
// The same placeholders on both sides: a missing {app} shows the sentence, not the program.
const holes = s => new Set((String(s).match(/\{(\w+)\}/g) || []).map(x => x.slice(1, -1)));
for (const k of ar) {
  if (!(k in T.en)) continue;
  const a = holes(T.ar[k]), e = holes(T.en[k]);
  for (const h of a) if (!e.has(h)) bad.push('English ' + k + ' is missing {' + h + '}');
  for (const h of e) if (!a.has(h)) bad.push('Arabic ' + k + ' is missing {' + h + '}');
}
// Every element that asks for a word, and every word the page uses, exists.
const used = [...html.matchAll(/data-k="([A-Za-z0-9_]+)"/g)].map(m => m[1]);
for (const k of new Set(used)) if (!(k in T.ar) || !(k in T.en)) bad.push('the page asks for a word that does not exist: ' + k);
const looked = [...html.matchAll(/T\[L\]\.([A-Za-z0-9_]+)/g)].map(m => m[1]);
for (const k of new Set(looked)) if (!(k in T.ar) || !(k in T.en)) bad.push('the page reads a word that does not exist: ' + k);
for (const k of new Set([...html.matchAll(/T\[L\]\['([A-Za-z0-9_]+)'\]/g)].map(m => m[1]))) if (!(k in T.ar) || !(k in T.en)) bad.push('the page reads a word that does not exist: ' + k);

if (bad.length) { console.log('I18N FAIL ' + bad.join('; ')); process.exit(1); }
console.log('I18N PASS (' + ar.length + ' words in both languages, ' + new Set(used).size + ' asked for by the page)');
