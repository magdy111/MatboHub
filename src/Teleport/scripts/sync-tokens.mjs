#!/usr/bin/env node
// Takes the shared design tokens from the Hub repo as the one source and
// regenerates this app's stylesheet from them.
//
//   node scripts/sync-tokens.mjs                       # from the Hub on main
//   node scripts/sync-tokens.mjs --from ../Matbo-Hub   # from a local checkout
//   node scripts/sync-tokens.mjs --check               # fail if the app is stale
//
// The app keeps no private token values: assets/design/tokens.css is generated
// from the Hub's assets/design/tokens.json by the Hub's tools/tokens/generate.mjs.
import { readFileSync, writeFileSync, mkdirSync, existsSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const app = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const args = process.argv.slice(2);
const fromArg = args.indexOf('--from');
const check = args.includes('--check');
const RAW = 'https://raw.githubusercontent.com/magdy111/MatboHub/main';
const VENDOR = join(app, 'vendor', 'design-tokens');
const OUT = join(app, 'assets', 'design');

// Variables and classes this app's stylesheet actually depends on. If the shared
// tokens ever drop or rename one, this fails here instead of in the UI.
const NEEDED = [
  '--fs-display', '--lh-display', '--fw-display',
  '--fs-headline', '--fs-title', '--lh-title', '--fw-title',
  '--fs-body', '--lh-body', '--fw-body',
  '--fs-caption', '--lh-caption',
  '--gutter', '--space-s', '--space-m', '--space-l',
  '--radius-card', '--radius-button',
  '--height-control',
  '--color-bg', '--color-card', '--color-text', '--color-textMuted', '--color-accent'
];

async function grab(rel) {
  if (fromArg >= 0) {
    const p = join(resolve(args[fromArg + 1]), rel);
    if (!existsSync(p)) throw new Error('not found in local checkout: ' + p);
    return readFileSync(p, 'utf8');
  }
  const res = await fetch(RAW + '/' + rel);
  if (!res.ok) throw new Error('Hub repo has no ' + rel + ' yet (HTTP ' + res.status + ')');
  return res.text();
}

const tokens = await grab('assets/design/tokens.json');
const generator = await grab('tools/tokens/generate.mjs');

mkdirSync(VENDOR, { recursive: true });
mkdirSync(OUT, { recursive: true });
const tokensPath = join(VENDOR, 'tokens.json');
const genPath = join(VENDOR, 'generate.mjs');
writeFileSync(tokensPath, tokens);
writeFileSync(genPath, generator);

const before = existsSync(join(OUT, 'tokens.css')) ? readFileSync(join(OUT, 'tokens.css'), 'utf8') : '';
execFileSync(process.execPath, [genPath, '--out', OUT], { stdio: 'inherit' });
const after = readFileSync(join(OUT, 'tokens.css'), 'utf8');

const version = (JSON.parse(tokens).version) || 'unknown';
const missing = NEEDED.filter(v => !after.includes(v));
if (missing.length) {
  console.error('shared tokens are missing what this app uses: ' + missing.join(', '));
  process.exit(2);
}
if (check && before !== after) {
  console.error('assets/design/tokens.css is stale; run node scripts/sync-tokens.mjs');
  process.exit(3);
}
console.log('tokens v' + version + ' -> assets/design/tokens.css (' + after.length + ' bytes), every variable this app uses is present');
