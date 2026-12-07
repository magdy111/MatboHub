// A screen reader says a button's name. Windows only reads that name from a button's content when
// the content is text, so a button drawn as an icon over a label, or an icon alone, is announced
// as nothing at all. This check fails on a button that has no name it can be given: not in XAML,
// not from a label inside it, and not set from code.
const fs = require("fs");
const path = require("path");

const root = path.join(__dirname, "..", "..", "src", "MatboHub.Windows");
const loc = fs.readFileSync(path.join(root, "Services", "Localization.cs"), "utf8");
const problems = [];

if (!/ApplyNode\(root\);\s*\n\s*NameButtons\(root\);/.test(loc)) problems.push("Localization.cs: Apply never names the buttons");
if (!/AutomationProperties\.SetName/.test(loc)) problems.push("Localization.cs: nothing sets an automation name");
if (!/ConditionalWeakTable/.test(loc)) problems.push("Localization.cs: a name set in XAML would be overwritten");
if (!/AutomationProperties\.GetName/.test(loc)) problems.push("Localization.cs: an existing name is not respected");

// Names set from code: AutomationProperties.SetName(SomeButton, ...)
const code = [];
const sources = [];
(function walk(dir) {
  for (const name of fs.readdirSync(dir)) {
    const full = path.join(dir, name);
    if (fs.statSync(full).isDirectory()) walk(full);
    else if (name.endsWith(".cs")) { const text = fs.readFileSync(full, "utf8"); code.push(text); sources.push([path.relative(root, full), text]); }
  }
})(root);
const namedInCode = new Set();
for (const text of code) for (const m of text.matchAll(/AutomationProperties\.SetName\(\s*([A-Za-z_][A-Za-z0-9_]*)/g)) namedInCode.add(m[1]);

const xaml = [];
(function walkXaml(dir) {
  for (const name of fs.readdirSync(dir)) {
    const full = path.join(dir, name);
    if (fs.statSync(full).isDirectory()) walkXaml(full);
    else if (name.endsWith(".xaml")) xaml.push(full);
  }
})(root);

let panelButtons = 0;
for (const file of xaml) {
  const text = fs.readFileSync(file, "utf8");
  const rel = path.relative(root, file);

  for (const m of text.matchAll(/<Button\b([^>]*)>([\s\S]*?)<\/Button>/g)) {
    const attrs = m[1];
    const inner = m[2];
    if (!inner.trim()) continue;
    if (/Content=/.test(attrs) && !/x:Bind/.test(attrs)) continue;

    panelButtons++;
    const name = (attrs.match(/x:Name="([^"]*)"/) || [])[1] || "";
    const explicit = /AutomationProperties\.Name="[^"]+"/.test(attrs);
    const label = /Tag="loc:[^"]+"/.test(inner);
    const hasText = /<TextBlock\b[^>]*Text="[^"]+"/.test(inner);

    if (explicit || label || namedInCode.has(name)) continue;
    if (!hasText) { problems.push(`${rel}: ${name || "a button"} is an icon with no name at all`); continue; }
    problems.push(`${rel}: ${name || "a button"} has a label but no name the screen reader can say`);
  }
}

if (panelButtons < 5) problems.push(`only ${panelButtons} drawn buttons were found; the XAML no longer looks like the shell`);

// The two whose visible word is not their purpose are named from code, and both keys exist.
for (const key of ["lang.name", "detail.back.name"]) {
  const at = loc.indexOf('["' + key + '"] = (');
  if (at < 0) { problems.push(`Localization.cs: no pair for ${key}`); continue; }
  const line = loc.slice(at, loc.indexOf("\n", at));
  if (!/"[^"]+"\s*,\s*"/.test(line)) problems.push(`Localization.cs: ${key} has no English and Arabic pair`);
}

const shell = fs.readFileSync(path.join(root, "MainWindow.xaml.cs"), "utf8");
if (!/SetName\(LangButton/.test(shell)) problems.push("MainWindow: the language switch has no name");
if (!/SetName\(SearchBox/.test(shell)) problems.push("MainWindow: the search box has no name");
const detail = fs.readFileSync(path.join(root, "Pages", "AppDetailPage.xaml.cs"), "utf8");
if (!/SetName\(BackButton/.test(detail)) problems.push("AppDetailPage: the back arrow has no name");

// The buttons a page draws in code. The pass above runs when a page loads, so a row, a tile or
// an arrow that a page builds afterwards has no name at all unless the code that builds it
// gives it one - and a button whose content is a glyph is the one Windows cannot name by itself.
let builtIcons = 0;
for (const [rel, text] of sources) {
  for (const m of text.matchAll(/new (?:Button|ToggleButton)\s*\{/g)) {
    const open = text.indexOf("{", m.index);
    let depth = 0, close = open;
    for (let i = open; i < text.length; i++) {
      if (text[i] === "{") depth++;
      else if (text[i] === "}") { depth--; if (depth === 0) { close = i; break; } }
    }
    const block = text.slice(m.index, close + 1);
    if (!/FontIcon/.test(block)) continue;
    builtIcons++;
    const after = text.slice(close, close + 900);
    const named = /AutomationProperties\.SetName/.test(block) || /AutomationProperties\.SetName\(\s*[A-Za-z_]/.test(after);
    const tipped = /SetToolTip/.test(block) || /SetToolTip\(/.test(after);
    if (!named && !tipped) {
      const line = text.slice(0, m.index).split("\n").length;
      problems.push(`${rel}:${line}: a button drawn in code is a glyph with no name and no tooltip`);
    }
  }
}
if (builtIcons < 3) problems.push(`only ${builtIcons} glyph buttons built in code were found; the scan no longer looks at the pages`);

if (problems.length) { console.error("FAIL\n  " + problems.join("\n  ")); process.exit(1); }
console.log(`ok: ${panelButtons} drawn buttons and ${builtIcons} glyph buttons built in code, each one named for the screen reader`);
