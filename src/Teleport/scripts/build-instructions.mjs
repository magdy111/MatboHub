#!/usr/bin/env node
// Turns release-notes/transfer-<version>-instructions.md into the plain-text file that
// ships inside the package next to Teleport.exe, so the instructions are readable in
// Notepad on Windows with nothing else installed. One source, two files.
//
// Usage: node scripts/build-instructions.mjs [--version 1.0.0] [--out path/HOW-TO-AR-EN.txt]

import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const appRoot = path.resolve(here, '..');

function arg(name, def = null) {
  const i = process.argv.indexOf('--' + name);
  return i > 0 && process.argv[i + 1] ? process.argv[i + 1] : def;
}

const pkg = JSON.parse(fs.readFileSync(path.join(appRoot, 'package.json'), 'utf8'));
const version = arg('version', pkg.version);
const notesDir = path.join(appRoot, 'release-notes');

let mdPath = path.join(notesDir, `transfer-${version}-instructions.md`);
if (!fs.existsSync(mdPath)) {
  // The instructions describe the app, not one build, so one living document is the normal
  // case; a file named for this version wins when someone writes one for a release.
  const plain = path.join(notesDir, 'transfer-instructions.md');
  if (fs.existsSync(plain)) {
    mdPath = plain;
  } else {
    const any = fs.readdirSync(notesDir).filter(f => /^transfer-.*instructions\.md$/.test(f));
    if (any.length !== 1) {
      console.error(`no instructions file for ${version} in release-notes (found ${any.length})`);
      process.exit(1);
    }
    mdPath = path.join(notesDir, any[0]);
    console.log(`warn: no instructions file named for ${version}; using ${any[0]}`);
  }
}

const raw = fs.readFileSync(mdPath, 'utf8');

// Markdown to plain text for Notepad: drop the syntax, keep the words and the line breaks.
function plain(md) {
  const out = [];
  const lines = md.replace(/\r\n/g, '\n').split('\n');
  for (let i = 0; i < lines.length; i++) {
    let line = lines[i];
    if (/^<!--.*-->$/.test(line.trim())) continue;               // html comments
    const h = /^(#{1,3})\s+(.*)$/.exec(line);
    if (h) {
      const text = h[2].replace(/[*`]/g, '').trim();
      out.push('');
      out.push(text);
      out.push((h[1].length === 1 ? '=' : '-').repeat(Math.min(text.length, 60)));
      continue;
    }
    if (/^---+$/.test(line.trim())) { out.push(''); out.push('-'.repeat(60)); continue; }
    line = line.replace(/\*\*(.+?)\*\*/g, '$1').replace(/`([^`]+)`/g, '$1');
    line = line.replace(/\[(.+?)\]\((.+?)\)/g, '$1 ($2)');
    out.push(line);
  }
  return out.join('\n').replace(/\n{3,}/g, '\n\n').trim();
}

const text = plain(raw);

// The document must carry both languages, or the package ships instructions half the
// readers cannot use.
const hasArabic = /[\u0600-\u06FF]/.test(text);
const hasEnglish = /How to use|First run/i.test(text);
if (!hasArabic || !hasEnglish) {
  console.error(`the instructions are missing a language (Arabic: ${hasArabic}, English: ${hasEnglish})`);
  process.exit(1);
}
if (text.length < 4000) {
  console.error(`the instructions came out at ${text.length} characters, which is too short to be the whole document`);
  process.exit(1);
}

const outPath = arg('out', path.join(appRoot, 'dist', 'Teleport-win32-x64', 'HOW-TO-AR-EN.txt'));
fs.mkdirSync(path.dirname(outPath), { recursive: true });
// A BOM, so Windows Notepad opens the Arabic in the right encoding, and CRLF for Notepad.
fs.writeFileSync(outPath, '\uFEFF' + text.replace(/\n/g, '\r\n') + '\r\n', 'utf8');
console.log(`${path.basename(mdPath)} -> ${outPath} (${fs.statSync(outPath).size} bytes, both languages present)`);
