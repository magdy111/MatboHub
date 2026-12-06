// Video Assets shows every word in English and in Arabic (fusha). The English sentence is the
// key in Services/Loc.cs, so a string the code shows without a pair in that file is a word that
// would stay English while the app is in Arabic. This check fails on exactly that, and on a
// dialog that does not carry the reading direction.
const fs = require("fs");
const path = require("path");

const root = path.join(__dirname, "..", "..", "src", "VideoAssets");
const loc = fs.readFileSync(path.join(root, "Services", "Loc.cs"), "utf8");
const problems = [];

// The pairs: ("english", "arabic"),
const keys = new Set();
for (const m of loc.matchAll(/^\s*\(\s*"((?:[^"\\]|\\.)*)"\s*,\s*"/gm)) keys.add(m[1]);
if (keys.size < 40) problems.push(`Loc.cs: only ${keys.size} pairs were read, the file no longer looks like the table`);

const files = [];
(function walk(dir) {
  for (const name of fs.readdirSync(dir)) {
    const full = path.join(dir, name);
    if (fs.statSync(full).isDirectory()) walk(full);
    else if (name.endsWith(".cs") && name !== "Loc.cs") files.push(full);
  }
})(root);

// The string literals inside one call, skipping format strings such as "yyyy-MM-dd HH:mm".
function literalsInCall(text, open) {
  const out = [];
  let depth = 0;
  for (let i = open; i < text.length; i++) {
    const c = text[i];
    if (c === '"') {
      let j = i + 1, s = "";
      while (j < text.length && text[j] !== '"') {
        if (text[j] === "\\") { s += text[j] + text[j + 1]; j += 2; continue; }
        s += text[j++];
      }
      if (depth >= 1 && !/^[yMdHmsTtf:\-\/ .]+$/.test(s)) out.push(s);
      i = j;
      continue;
    }
    if (c === "(") depth++;
    else if (c === ")") { depth--; if (depth === 0) break; }
  }
  return out;
}

// Everything between the braces of an object initializer, nested braces included.
function bodyOf(text, from) {
  const open = text.indexOf("{", from);
  if (open < 0) return "";
  let depth = 0;
  for (let i = open; i < text.length; i++) {
    if (text[i] === "{") depth++;
    else if (text[i] === "}") { depth--; if (depth === 0) return text.slice(open, i + 1); }
  }
  return text.slice(open);
}

for (const file of files) {
  const text = fs.readFileSync(file, "utf8");
  const rel = path.relative(root, file);

  for (const m of text.matchAll(/Loc\.(?:T|F)\(/g)) {
    for (const s of literalsInCall(text, m.index + m[0].length - 1)) {
      if (!/[A-Za-z]/.test(s)) continue;
      if (!keys.has(s)) problems.push(`${rel}: no Arabic pair for "${s.slice(0, 60)}"`);
    }
  }

  for (const m of text.matchAll(/new ContentDialog/g)) {
    if (!/FlowDirection = Loc\.Direction/.test(bodyOf(text, m.index + m[0].length))) {
      problems.push(`${rel}: a ContentDialog does not set its reading direction`);
    }
  }

  // A sentence the person reads is not typed straight into a page. The app's own name is not a sentence.
  for (const m of text.matchAll(/(?:Title|Subtitle|Text|Content)\s*=\s*"([^"]{6,})"/g)) {
    if (/^Video Assets\b/.test(m[1])) continue;
    if (/^[A-Z][a-z]+ [A-Za-z]/.test(m[1])) problems.push(`${rel}: an English sentence is set without Loc: "${m[1].slice(0, 50)}"`);
  }
}

if (!/FlowDirection\.RightToLeft/.test(loc)) problems.push("Loc.cs: the Arabic reading direction is missing");
if (!/IsArabic \? FlowDirection\.RightToLeft/.test(loc)) problems.push("Loc.cs: the direction does not follow the language");

// The static text in the XAML is switched by matching what is written there, so a sentence in a
// page has to be a key too. The app's own name is the one thing that stays as it is.
const xaml = [];
(function walkXaml(dir) {
  for (const name of fs.readdirSync(dir)) {
    const full = path.join(dir, name);
    if (fs.statSync(full).isDirectory()) walkXaml(full);
    else if (name.endsWith(".xaml")) xaml.push(full);
  }
})(root);
for (const file of xaml) {
  const text = fs.readFileSync(file, "utf8");
  const rel = path.relative(root, file);
  for (const m of text.matchAll(/(?:Text|Content|PlaceholderText|Header)="([^"]*)"/g)) {
    const value = m[1].trim();
    if (!value || value.startsWith("{") || !/[A-Za-z]/.test(value)) continue;
    if (value === "Video Assets") continue;
    if (!keys.has(value)) problems.push(`${rel}: the page shows "${value.slice(0, 60)}" with no Arabic pair`);
  }
}

if (problems.length) { console.error("FAIL\n  " + problems.join("\n  ")); process.exit(1); }
console.log(`ok: ${keys.size} pairs, every shown word has its Arabic`);
