#!/usr/bin/env node
// Checks one catalog entry before a release commits it.
//
// The Hub reads the icon and the screenshots straight out of catalog.json and loads them
// from the URLs written there, so a bare file name or a missing picture is a broken card
// in the Hub, not a cosmetic problem. This script fails the release instead.
//
// Usage:
//   node tools/catalog/check-entry.mjs --catalog catalog.json --id teleport --tag teleport-v1.0.2 [--assets names.txt]
//   node tools/catalog/check-entry.mjs --self-test
//
// --assets takes a file of release asset names, one per line, as produced by
//   gh release view <tag> --json assets --jq '.assets[].name'
// and makes sure every picture the catalog points at is actually attached to the release.

import fs from 'node:fs';
import path from 'node:path';

const USAGE = `usage:
  node tools/catalog/check-entry.mjs --catalog catalog.json --id <app id> --tag <release tag> [--assets <file>]
  node tools/catalog/check-entry.mjs --self-test`;

// A GitHub release download URL for a .png: https://github.com/<owner>/<repo>/releases/download/<tag>/<file>.png
const RELEASE_PNG = /^https:\/\/github\.com\/[^/\s]+\/[^/\s]+\/releases\/download\/[^/\s]+\/[^/\s]+\.png$/;

// A picture committed in the repo, served from raw.githubusercontent.com: .../<owner>/<repo>/main/<path>.png
const REPO_PNG = /^https:\/\/raw\.githubusercontent\.com\/[^/\s]+\/[^/\s]+\/main\/((?:assets\/)[^\s]+\.png)$/;
const isRepoPng = u => REPO_PNG.test(String(u || ''));
function repoFileMissing(u, root) {
  const m = REPO_PNG.exec(String(u || ''));
  return m ? !fs.existsSync(path.join(root, m[1])) : false;
}

function arg(name, def = null) {
  const i = process.argv.indexOf('--' + name);
  return i > 0 && process.argv[i + 1] ? process.argv[i + 1] : def;
}
const flag = name => process.argv.includes('--' + name);

function tagOfUrl(u) {
  const m = /\/releases\/download\/([^/]+)\//.exec(String(u || ''));
  return m ? m[1] : null;
}
function fileOfUrl(u) {
  const tail = String(u || '').split('/').pop();
  try { return decodeURIComponent(tail); } catch { return tail; }
}

// Returns { errors, warnings } for one entry. opts: { id, tag, assets }
export function checkEntry(entry, opts = {}) {
  const errors = [];
  const warnings = [];
  const id = opts.id || (entry && entry.id) || '?';
  if (!entry) {
    errors.push(`no catalog entry with id "${id}"`);
    return { errors, warnings };
  }
  const need = (ok, msg) => { if (!ok) errors.push(msg); };

  need(typeof entry.id === 'string' && entry.id.trim() !== '', 'id is empty');
  need(typeof entry.version === 'string' && /^\d+\.\d+\.\d+/.test(entry.version || ''),
    `version "${entry.version}" is not a version number`);
  need(typeof entry.tag === 'string' && entry.tag.trim() !== '', 'tag is empty');
  if (opts.tag) need(entry.tag === opts.tag, `tag "${entry.tag}" is not the release tag "${opts.tag}"`);
  need(typeof entry.asset === 'string' && /\.zip$/i.test(entry.asset || ''),
    `asset "${entry.asset}" is not a .zip name`);
  need(Number.isInteger(entry.size) && entry.size > 0,
    `size "${entry.size}" is not a positive whole number of bytes`);
  need(typeof entry.sha256 === 'string' && /^[0-9a-f]{64}$/.test(entry.sha256 || ''),
    'sha256 is not 64 lowercase hex characters');
  need(typeof entry.notes === 'string' && entry.notes.trim() !== '',
    'notes are empty, so the Hub card shows no changelog');
  need(typeof entry.published === 'string' && !Number.isNaN(Date.parse(entry.published || '')),
    `published "${entry.published}" is not a date`);

  // The app's own words. The Hub builds a row from the catalog alone for an app this build has
  // never heard of, and without a name that row is a blank line on the page.
  need(typeof entry.name === 'string' && entry.name.trim() !== '',
    'name is empty, so the Hub would list this app with no name');
  need(typeof entry.description === 'string' && entry.description.trim() !== '',
    'description is empty, so the Hub card would have nothing under the name');

  // Platform-aware downloads. Entries written before the platform split have none and must
  // keep passing: the app that is installed today reads the top-level fields and nothing else.
  if (entry.downloads !== undefined) {
    const d = entry.downloads;
    if (!d || typeof d !== 'object' || Array.isArray(d)) {
      errors.push('downloads is not an object keyed by platform');
    } else {
      const keys = Object.keys(d);
      if (keys.length === 0) errors.push('downloads is empty, so there is nothing to offer');
      if (!d['windows-x64']) errors.push('downloads has no "windows-x64" entry');
      for (const k of keys) {
        if (!/^(windows|macos)-(x64|arm64)$/.test(k)) {
          errors.push(`downloads key "${k}" is not a platform name like windows-x64 or macos-arm64`);
        }
        const p = d[k] || {};
        if (typeof p.asset !== 'string' || p.asset.trim() === '') errors.push(`downloads["${k}"].asset is empty`);
        if (!Number.isInteger(p.size) || p.size <= 0) errors.push(`downloads["${k}"].size "${p.size}" is not a positive whole number of bytes`);
        if (typeof p.sha256 !== 'string' || !/^[0-9a-f]{64}$/.test(p.sha256 || '')) errors.push(`downloads["${k}"].sha256 is not 64 lowercase hex characters`);
        // A delta names the version it starts from and the file it lives in; a delta without
        // either is worse than none, because the Hub would download something it cannot use.
        for (const p of Object.values(entry.downloads)) {
          if (!p || !p.delta) continue;
          if (!/^[0-9A-Za-z.\-]+$/.test(String(p.delta.from || ""))) errors.push(`${entry.id}: the delta does not say which version it starts from`);
          if (!/\.delta$/i.test(String(p.delta.asset || ""))) errors.push(`${entry.id}: the delta asset is not a .delta file`);
          if (!(p.delta.size > 0)) errors.push(`${entry.id}: the delta has no size`);
          if (!/^[0-9a-f]{64}$/.test(String(p.delta.sha256 || ""))) errors.push(`${entry.id}: the delta has no checksum`);
        }

        for (const f of ['setup', 'publicAsset', 'publicSetup']) {
          const v = p[f];
          if (v !== undefined && v !== '' && (typeof v !== 'string' || !/\.(exe|zip|dmg|pkg)$/i.test(v))) {
            errors.push(`downloads["${k}"].${f} "${v}" is not a file name`);
          }
        }
      }
      if (!Array.isArray(entry.platforms)) errors.push('platforms is missing');
      else {
        const missing = keys.filter(k => !entry.platforms.includes(k));
        if (missing.length) errors.push(`platforms does not list ${missing.join(', ')}`);
      }
      if (d['windows-x64'] && entry.asset && entry.asset !== d['windows-x64'].asset) {
        warnings.push(`top-level asset "${entry.asset}" is not downloads["windows-x64"].asset "${d['windows-x64'].asset}"`);
      }
    }
  }

  // The icon: the Hub draws the card from it before the app is installed.
  const icon = entry.icon;
  if (typeof icon !== 'string' || icon.trim() === '') {
    errors.push('icon is missing, so the Hub has nothing to load');
  } else if (!/^https?:\/\//i.test(icon)) {
    errors.push(`icon "${icon}" is a bare file name, not a full URL, so the Hub cannot load it`);
  } else if (isRepoPng(icon)) {
    if (repoFileMissing(icon, opts.repoRoot || '.')) errors.push(`icon "${icon}" is not a file in the repo`);
  } else if (!RELEASE_PNG.test(icon)) {
    errors.push(`icon "${icon}" is not a GitHub release download URL or a repo picture ending in .png`);
  } else {
    if (opts.tag && tagOfUrl(icon) !== opts.tag) {
      errors.push(`icon URL points at release "${tagOfUrl(icon)}", not "${opts.tag}"`);
    }
    // Compared with hyphens removed: the catalog id is matbo-hub while the files are
    // matbohub-*, and a warning that prints on every run stops being a warning.
    const stem = fileOfUrl(icon).replace(/-/g, '');
    if (id !== '?' && !stem.startsWith(id.replace(/-/g, ''))) {
      warnings.push(`icon file "${fileOfUrl(icon)}" does not start with "${id}"`);
    }
  }

  // The screenshots: the Hub shows an empty area when this is missing.
  const shots = entry.screenshots;
  if (!Array.isArray(shots) || shots.length === 0) {
    warnings.push('no screenshots yet, so the app page shows its "no screenshots yet" line');
  } else {
    shots.forEach((u, i) => {
      const n = i + 1;
      if (typeof u !== 'string' || !/^https?:\/\//i.test(u)) {
        errors.push(`screenshot ${n} "${u}" is a bare file name, not a full URL`);
        return;
      }
      if (isRepoPng(u)) {
        if (repoFileMissing(u, opts.repoRoot || '.')) errors.push(`screenshot ${n} "${u}" is not a file in the repo`);
        return;
      }
      if (!RELEASE_PNG.test(u)) {
        errors.push(`screenshot ${n} "${u}" is not a GitHub release download URL or a repo picture ending in .png`);
        return;
      }
      if (opts.tag && tagOfUrl(u) !== opts.tag) {
        errors.push(`screenshot ${n} points at release "${tagOfUrl(u)}", not "${opts.tag}"`);
      }
    });
    const seen = new Set();
    for (const u of shots) {
      if (seen.has(u)) warnings.push(`screenshot "${u}" is listed twice`);
      seen.add(u);
    }
  }

  // Every picture named in the catalog has to exist on the release, or the Hub shows a
  // broken image and nobody finds out until someone opens the app's page.
  if (opts.assets) {
    const have = new Set(opts.assets);
    const platFiles = entry.downloads && typeof entry.downloads === 'object'
      ? Object.values(entry.downloads).flatMap(p => ['asset', 'setup', 'publicAsset', 'publicSetup'].map(f => p && p[f]).filter(Boolean)
          .concat(p && p.delta && p.delta.asset ? [p.delta.asset] : []))
      : [];
    for (const f of platFiles) {
      if (!have.has(f)) errors.push(`"${f}" is named in the catalog's downloads but is not attached to the release`);
    }
    const refs = [icon, ...(Array.isArray(shots) ? shots : [])]
      .filter(u => typeof u === 'string' && /^https?:\/\//i.test(u) && !isRepoPng(u));
    for (const u of refs) {
      const f = fileOfUrl(u);
      if (!have.has(f)) errors.push(`"${f}" is named in the catalog but is not attached to the release`);
    }
  }

  return { errors, warnings };
}

function selfTest() {
  const base = {
    id: 'teleport',
    version: '1.0.2',
    tag: 'teleport-v1.0.2',
    asset: 'teleport-win-x64-1.0.2.zip',
    icon: 'https://github.com/magdy111/MatboHub/releases/download/teleport-v1.0.2/teleport-icon-256.png',
    screenshots: [
      'https://github.com/magdy111/MatboHub/releases/download/teleport-v1.0.2/teleport-1-main.png',
      'https://github.com/magdy111/MatboHub/releases/download/teleport-v1.0.2/teleport-2-failures.png'
    ],
    size: 120582200,
    sha256: 'a'.repeat(64),
    prerelease: false,
    published: '2026-12-05T07:40:16.0322526Z',
    notes: 'Teleport 1.0.2',
    name: 'Teleport',
    description: 'Copy files and folders with a queue that resumes and verifies every file.'
  };
  const allAssets = ['teleport-icon-256.png', 'teleport-1-main.png', 'teleport-2-failures.png', 'teleport-win-x64-1.0.2.zip'];
  const good = { tag: 'teleport-v1.0.2', id: 'teleport', assets: allAssets };
  const noShots = { ...base };
  delete noShots.screenshots;

  const cases = [
    ['a complete entry passes', base, good, true],
    ['a bare icon file name fails', { ...base, icon: 'teleport-icon-256.png' }, good, false],
    ['a missing icon fails', { ...base, icon: '' }, good, false],
    ['a missing screenshots field is allowed', noShots, good, true],
    ['an empty screenshots array is allowed', { ...base, screenshots: [] }, good, true],
    ['a repo picture icon and screenshots pass without being on the release',
      { ...base, icon: 'https://raw.githubusercontent.com/magdy111/MatboHub/main/assets/icons/teleport-256.png',
        screenshots: ['https://raw.githubusercontent.com/magdy111/MatboHub/main/assets/screenshots/teleport-1-main.png'] },
      { ...good, assets: ['teleport-win-x64-1.0.2.zip'] }, true],
    ['a repo picture that is not in the repo fails',
      { ...base, icon: 'https://raw.githubusercontent.com/magdy111/MatboHub/main/assets/icons/nothing-here.png' },
      { ...good, assets: ['teleport-win-x64-1.0.2.zip'] }, false],
    ['a screenshot pointing at another release fails',
      { ...base, screenshots: [base.screenshots[0].replace('teleport-v1.0.2', 'v0.1.26')] }, good, false],
    ['a bare screenshot file name fails', { ...base, screenshots: ['teleport-1-main.png'] }, good, false],
    ['a picture missing from the release fails',
      base, { ...good, assets: ['teleport-icon-256.png'] }, false],
    ['a short sha fails', { ...base, sha256: 'abc' }, good, false],
    ['empty notes fail', { ...base, notes: '   ' }, good, false],
    ['an entry with no name fails', { ...base, name: '  ' }, good, false],
    ['an entry with no description fails', { ...base, description: '' }, good, false],
    ['a tag that is not the release tag fails', { ...base, tag: 'teleport-v1.0.1' }, good, false],
    ['a missing entry fails', null, good, false],
    ['an entry with platform downloads passes',
      { ...base, platforms: ['windows-x64'], downloads: { 'windows-x64': { asset: 'teleport-win-x64-1.0.2.zip', size: 1, sha256: 'b'.repeat(64) } } }, good, true],
    ['downloads without windows-x64 fails',
      { ...base, platforms: ['macos-arm64'], downloads: { 'macos-arm64': { asset: 'teleport-mac-arm64-1.0.2.dmg', size: 1, sha256: 'b'.repeat(64) } } }, good, false],
    ['a downloads key that is not a platform fails',
      { ...base, platforms: ['win32', 'windows-x64'], downloads: { 'win32': { asset: 'a.zip', size: 1, sha256: 'b'.repeat(64) }, 'windows-x64': { asset: 'teleport-win-x64-1.0.2.zip', size: 1, sha256: 'b'.repeat(64) } } }, good, false],
    ['a platform asset missing from the release fails',
      { ...base, platforms: ['windows-x64'], downloads: { 'windows-x64': { asset: 'teleport-win-x64-9.9.9.zip', size: 1, sha256: 'b'.repeat(64) } } }, good, false],
    ['platforms not listing a download fails',
      { ...base, platforms: [], downloads: { 'windows-x64': { asset: 'teleport-win-x64-1.0.2.zip', size: 1, sha256: 'b'.repeat(64) } } }, good, false]
  ];

  let bad = 0;
  for (const [name, entry, opts, shouldPass] of cases) {
    const { errors } = checkEntry(entry, opts);
    const passed = errors.length === 0;
    if (passed !== shouldPass) {
      bad++;
      console.log(`SELFTEST FAIL: ${name} (expected ${shouldPass ? 'pass' : 'fail'}, got ${passed ? 'pass' : 'fail'})`);
      for (const e of errors) console.log('    ' + e);
    } else {
      console.log(`selftest ok: ${name}`);
    }
  }
  if (bad) {
    console.log(`\n${bad} of ${cases.length} checks behaved wrongly`);
    process.exit(1);
  }
  console.log(`\nall ${cases.length} checks behaved correctly`);
}

function main() {
  if (flag('self-test')) return selfTest();

  const catalogPath = arg('catalog');
  const id = arg('id');
  const tag = arg('tag');
  if (!catalogPath || !id) {
    console.error(USAGE);
    process.exit(2);
  }

  let assets = null;
  const assetsPath = arg('assets');
  if (assetsPath) {
    assets = fs.readFileSync(assetsPath, 'utf8').split(/\r?\n/).map(s => s.trim()).filter(Boolean);
  }

  const catalog = JSON.parse(fs.readFileSync(catalogPath, 'utf8'));
  const apps = Array.isArray(catalog.apps) ? catalog.apps : [];
  const entry = apps.find(a => a.id === id);
  const { errors, warnings } = checkEntry(entry, { id, tag, assets });

  // The other entries are only reported, never failed: one app's release must not be
  // blocked by an entry someone else has to patch.
  for (const a of apps) {
    if (a.id === id) continue;
    const r = checkEntry(a, { id: a.id, tag: a.tag });
    for (const e of r.errors) warnings.push(`entry "${a.id}": ${e}`);
  }

  console.log(`catalog ${catalogPath}`);
  if (entry) console.log(`entry ${entry.id} ${entry.version} (${entry.tag})`);
  if (assets) console.log(`${assets.length} asset(s) on the release`);
  for (const w of warnings) console.log(`warn: ${w}`);

  if (errors.length) {
    for (const e of errors) console.log(`FAIL: ${e}`);
    console.log(`\n${errors.length} problem(s) in the "${id}" catalog entry; the release must not commit this entry`);
    process.exit(1);
  }
  console.log(`\nok: the "${id}" entry is complete and every picture it names is on the release`);
}

main();
