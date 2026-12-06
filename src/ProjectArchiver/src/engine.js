'use strict';
const fs = require('fs'), fsp = fs.promises, path = require('path'), zlib = require('zlib'), crypto = require('crypto');
const yazl = require('yazl'), yauzl = require('yauzl');
const { detect, ADAPTERS, versionOf, drpVersion } = require('./formats');

const FORMAT = 2;
const winPath = p => /^[A-Za-z]:[\\/]|^\\\\/.test(p);
const baseName = p => winPath(p) || p.includes('\\') ? p.split(/[\\/]/).pop() : path.basename(p);

const T = (tr, o) => { if (tr) Object.assign(tr, o); };
async function loadProject(file, tr) {
  T(tr, { stage: 'read' });
  const bytes = await fsp.readFile(file);
  T(tr, { stage: 'detect' });
  const kind = detect(bytes, path.basename(file));
  if (!kind) throw Object.assign(new Error('UNKNOWN_FORMAT'), { code: 'UNKNOWN_FORMAT' });
  T(tr, { kind, app: ADAPTERS[kind].label, version: kind === 'drp' ? await drpVersion(bytes) : versionOf(kind, bytes) });
  return { bytes, kind, ad: ADAPTERS[kind] };
}

async function scan(projectFile, opts = {}) {
  const { bytes, kind, ad } = await loadProject(projectFile, opts.trace);
  T(opts.trace, { stage: 'parse' });
  const f = await ad.scan(bytes);
  T(opts.trace, { stage: 'check-media' });
  const exists = opts.exists || (async p => { try { const s = await fsp.stat(p); return s.isFile() ? s.size : false; } catch { return false; } });
  const files = []; let total = 0, missing = 0;
  for (const p of f.used) {
    const sz = await exists(p);
    if (sz === false) { missing++; files.push({ path: p, name: baseName(p), size: 0, missing: true }); }
    else { total += sz; files.push({ path: p, name: baseName(p), size: sz, missing: false }); }
  }
  T(opts.trace, { stage: 'scanned', counts: { used: f.used.length, missing, notUsed: f.totalIsUsed ? 0 : Math.max(0, f.total - f.used.length), unsupported: f.unsupported.length, unreadable: f.unreadable || 0, bytes: total } });
  return { project: projectFile, kind, app: ad.label, relink: f.relink, groups: f.groups, used: f.used.length,
    notUsed: f.totalIsUsed ? 0 : Math.max(0, f.total - f.used.length), notUsedKnown: !f.totalIsUsed,
    unsupported: f.unsupported, unreadable: f.unreadable || 0, missing, bytes: total, files,
    estimateSeconds: Math.round(total / (opts.mbps || 300) / 1e6) };
}

function hashFile(file) {
  return new Promise((res, rej) => { const h = crypto.createHash('sha256'); fs.createReadStream(file).on('data', d => h.update(d)).on('end', () => res(h.digest('hex'))).on('error', rej); });
}
async function freeBytes(dir) { try { const s = await fsp.statfs(dir); return s.bavail * s.bsize; } catch { return Infinity; } }

async function archive(projectFile, outZip, opts = {}) {
  const progress = opts.progress || (() => {});
  // 0 stores the media as it is; 6 and 9 deflate it. The project file itself is always stored.
  const level = Number.isFinite(opts.level) ? Math.max(0, Math.min(9, Math.trunc(opts.level))) : 0;
  const tr = opts.trace; const sc = await scan(projectFile, { trace: tr });
  T(tr, { stage: 'space-check', op: 'archive' });
  const free = await freeBytes(path.dirname(path.resolve(outZip)));
  if (free < sc.bytes + 1e6) throw Object.assign(new Error('NO_SPACE'), { code: 'NO_SPACE', need: sc.bytes + 1e6, free });
  T(tr, { stage: 'copy', rewrite: 'untouched (stored byte for byte)', compress: level === 0 ? 'media stored, level 0' : 'media deflated, level ' + level, verify: opts.verify === false ? 'off' : 'pending' });
  const orig = await fsp.readFile(projectFile);
  // A run that was killed - not failed, killed - left its .part file next to the archive and
  // nothing ever looked at it again. This app is one instance and one archive at a time, so any
  // .part in the output folder belongs to a run that is gone; take those back before writing.
  await sweepParts(path.dirname(path.resolve(outZip)));
  const tmp = outZip + '.part', zip = new yazl.ZipFile(), out = fs.createWriteStream(tmp);
  const done = new Promise((res, rej) => { out.on('close', res); out.on('error', rej); zip.outputStream.on('error', rej); zip.on('error', rej); });
  done.catch(() => {});   // a failed output stream must surface as an error of this run, not crash the process
  zip.outputStream.pipe(out);
  let finished = false;
  try {
    const projName = path.basename(projectFile);
    const manifest = { format: FORMAT, kind: sc.kind, app: sc.app, relink: sc.relink, project: projName, created: new Date().toISOString(), compression: level, media: [], missing: [], notFollowed: sc.unsupported.map(u => u.path) };
    const ok = sc.files.filter(f => !f.missing);
    for (const f of sc.files.filter(f => f.missing)) manifest.missing.push(f.path);
    let n = 0, bytes = 0;
    for (const f of ok) {
      n++;
      const entry = 'media/' + String(n).padStart(4, '0') + '/' + f.name;
      if (out.destroyed) break;
      const sha = await hashFile(f.path);
      manifest.media.push({ original: f.path, entry, size: f.size, sha256: sha });
      zip.addFile(f.path, entry, { compressionLevel: level, forceZip64Format: f.size > 0xf0000000 });
      bytes += f.size;
      progress({ phase: 'archive', index: n, total: ok.length, name: f.name, bytes, totalBytes: sc.bytes });
    }
    T(tr, { stage: 'store-project', counts: Object.assign({}, tr && tr.counts, { copied: ok.length }) });
    manifest.projectSha256 = crypto.createHash('sha256').update(orig).digest('hex');
    zip.addBuffer(orig, 'project/' + projName, { compressionLevel: 0 });   // the original file, always byte for byte
    zip.addBuffer(Buffer.from(JSON.stringify(manifest, null, 1)), 'manifest.json');
    zip.addBuffer(Buffer.from(reportText(manifest)), 'report.txt');
    zip.end(); await done; await fsp.rename(tmp, outZip); finished = true;
    T(tr, { stage: 'verify' }); const verified = opts.verify === false ? null : await verify(outZip, progress);
    T(tr, { stage: 'done', verify: verified ? (verified.ok ? 'clean' : 'FAILED ' + verified.bad.length) : 'off' });
    return { zip: outZip, level, kind: sc.kind, app: sc.app, files: ok.length, missing: manifest.missing, notFollowed: manifest.notFollowed, bytes: (await fsp.stat(outZip)).size, verified };
  } finally {
    if (!finished) {
      // A run that failed must not leave a part file the size of the archive in his folder.
      try { out.destroy(); } catch (e) { /* the stream is already gone */ }
      await fsp.unlink(tmp).catch(() => {});
    }
  }
}
function reportText(m) {
  return `App: ${m.app}\nProject: ${m.project}\nFiles: ${m.media.length}\nMissing: ${m.missing.length}\n` + m.missing.map(p => '  ' + p).join('\n') +
    `\nNot followed: ${m.notFollowed.length}\n` + m.notFollowed.map(p => '  ' + p).join('\n') + '\n';
}
function openZip(file) { return new Promise((res, rej) => yauzl.open(file, { lazyEntries: true, autoClose: false }, (e, z) => e ? rej(e) : res(z))); }
function entries(z) { return new Promise((res, rej) => { const l = []; z.on('entry', e => { l.push(e); z.readEntry(); }); z.on('end', () => res(l)); z.on('error', rej); z.readEntry(); }); }
const streamOf = (z, e) => new Promise((res, rej) => z.openReadStream(e, (er, s) => er ? rej(er) : res(s)));
async function readEntry(z, e) { const s = await streamOf(z, e), c = []; for await (const d of s) c.push(d); return Buffer.concat(c); }
async function readManifest(zipFile) {
  const z = await openZip(zipFile); const es = await entries(z);
  const m = es.find(e => e.fileName === 'manifest.json');
  if (!m) { z.close(); throw Object.assign(new Error('NOT_AN_ARCHIVE'), { code: 'NOT_AN_ARCHIVE' }); }
  return { z, es, man: JSON.parse((await readEntry(z, m)).toString()) };
}
async function verify(zipFile, progress = () => {}) {
  const { z, es, man } = await readManifest(zipFile);
  const bad = []; let i = 0;
  for (const m of man.media) {
    const e = es.find(x => x.fileName === m.entry); i++;
    if (!e) { bad.push(m.entry); continue; }
    const h = crypto.createHash('sha256'); for await (const d of await streamOf(z, e)) h.update(d);
    if (h.digest('hex') !== m.sha256) bad.push(m.entry);
    progress({ phase: 'verify', index: i, total: man.media.length, name: m.entry });
  }
  const pe = es.find(x => x.fileName === 'project/' + man.project);
  if (pe && crypto.createHash('sha256').update(await readEntry(z, pe)).digest('hex') !== man.projectSha256) bad.push('project');
  z.close();
  return { ok: bad.length === 0, bad, checked: man.media.length };
}

// Restore. Never overwrites silently. onConflict: 'ask' (write nothing, report), 'replace', 'keep-both'.
// The original project file is always written untouched; a relinked copy is written next to it when the format allows.
async function restore(zipFile, destDir, opts = {}) {
  const progress = opts.progress || (() => {});
  const policy = opts.onConflict || 'ask';
  const tr = opts.trace; T(tr, { stage: 'read-archive', op: 'restore', policy });
  const { z, es, man } = await readManifest(zipFile);
  T(tr, { kind: man.kind, app: man.app, stage: 'plan' });
  // The project file is the one thing that cannot be rebuilt from the media, so it is
  // checked against the manifest before a single byte is written.
  const projectEntry = es.find(x => x.fileName === 'project/' + man.project);
  let projectBytes = null;
  if (projectEntry) {
    projectBytes = await readEntry(z, projectEntry);
    if (crypto.createHash('sha256').update(projectBytes).digest('hex') !== man.projectSha256) {
      z.close();
      throw Object.assign(new Error('CORRUPT'), { code: 'CORRUPT', entry: 'project/' + man.project });
    }
  }
  const mediaDir = path.join(destDir, 'Media'), plan = [], conflicts = [];
  for (const m of man.media) {
    const target = path.join(mediaDir, m.entry.split('/')[1], baseName(m.original));
    let state = 'new';
    try { const st = await fsp.stat(target); state = (st.size === m.size && await hashFile(target) === m.sha256) ? 'same' : 'conflict'; } catch {}
    // A restore that was killed left its own part file beside the target: it is this app's
    // file, named after his media, and nothing else would ever remove it.
    try { await fs.promises.unlink(target + '.part'); } catch {}
    plan.push({ m, target, state }); if (state === 'conflict') conflicts.push(target);
  }
  const ad = ADAPTERS[man.kind];
  const canRelink = !!(ad && ad.rewrite);
  const origTarget = path.join(destDir, 'Original', man.project), relTarget = path.join(destDir, man.project);
  const outs = canRelink ? [origTarget, relTarget] : [relTarget];  // media-only: the untouched project sits at the top level
  const projConflicts = [];
  for (const o of outs) { try { await fsp.stat(o); projConflicts.push(o); } catch {} }
  conflicts.push(...projConflicts);
  T(tr, { stage: 'space-check', mode: ADAPTERS[man.kind] && ADAPTERS[man.kind].rewrite ? man.relink : 'manual', counts: { used: man.media.length, missing: man.missing.length, unsupported: (man.notFollowed || []).length } });
  const need = plan.filter(p => p.state !== 'same').reduce((a, p) => a + p.m.size, 0);
  await fsp.mkdir(destDir, { recursive: true });
  if (await freeBytes(destDir) < need + 1e6) { z.close(); throw Object.assign(new Error('NO_SPACE'), { code: 'NO_SPACE', need }); }
  if (conflicts.length && policy === 'ask') { z.close(); return { status: 'conflicts', conflicts, written: 0 }; }
  const suffix = t => { const p = path.parse(t); let k = 1, c; do { c = path.join(p.dir, `${p.name} (${k++})${p.ext}`); } while (fs.existsSync(c)); return c; };
  T(tr, { stage: 'restore-media' });
  let written = 0, skipped = 0, i = 0; const finalPaths = new Map(), parts = [];
  try {
    for (const p of plan) {
      i++; let t = p.target;
      if (p.state === 'same') { skipped++; finalPaths.set(p.m.original, t); progress({ phase: 'restore', index: i, total: plan.length, name: p.m.entry, skipped: true }); continue; }
      if (p.state === 'conflict' && policy === 'keep-both') t = suffix(t);
      await fsp.mkdir(path.dirname(t), { recursive: true });
      const e = es.find(x => x.fileName === p.m.entry), h = crypto.createHash('sha256');
      const s = await streamOf(z, e), part = t + '.part', w = fs.createWriteStream(part);
      parts.push(part);
      await new Promise((res, rej) => { s.on('data', d => h.update(d)); s.pipe(w); w.on('finish', res); w.on('error', rej); s.on('error', rej); });
      if (h.digest('hex') !== p.m.sha256) { await fsp.rm(part, { force: true }); z.close(); throw Object.assign(new Error('CORRUPT'), { code: 'CORRUPT', entry: p.m.entry }); }
      await fsp.rename(part, t); written++; finalPaths.set(p.m.original, t);
      parts.pop();
      progress({ phase: 'restore', index: i, total: plan.length, name: p.m.entry });
    }
  } catch (e) {
    // A restore that stopped half way must not leave part files in his folder: whatever it
    // had started writing is taken back before the error goes up.
    for (const part of parts) { try { await fsp.unlink(part); } catch { /* never created, or already gone */ } }
    try { z.close(); } catch { /* the archive is already closed */ }
    throw e;
  }
  T(tr, { stage: canRelink ? 'relink' : 'write-project' });
  const pe = projectEntry;
  const origBytes = projectBytes || await readEntry(z, pe);
  const put = async (target, bytes) => { let t = target; if (projConflicts.includes(target) && policy === 'keep-both') t = suffix(target); await fsp.mkdir(path.dirname(t), { recursive: true }); await fsp.writeFile(t, bytes); return t; };
  let relinked = null, original;
  if (canRelink) { original = await put(origTarget, origBytes); relinked = await put(relTarget, ad.rewrite(origBytes, finalPaths)); }
  else original = await put(relTarget, origBytes);
  const lines = man.media.map(m => `${m.original}\n  -> ${finalPaths.get(m.original)}`).join('\n');
  await fsp.writeFile(path.join(destDir, 'Media-map.txt'), lines + '\n');
  z.close();
  T(tr, { stage: 'done', rewrite: canRelink ? 'relinked copy written, original kept untouched' : 'untouched', counts: Object.assign({}, tr && tr.counts, { copied: written }) });
  return { status: 'done', kind: man.kind, app: man.app, relink: canRelink ? man.relink : 'manual', project: relinked || original, original, mediaFolder: mediaDir, written, skipped, missing: man.missing, notFollowed: man.notFollowed || [] };
}
async function sweepParts(dir) {
  let names = [];
  try { names = await fsp.readdir(dir); } catch { return []; }
  const gone = [];
  for (const n of names) {
    if (!/\.(pa\.)?zip\.part$/.test(n)) continue;
    try { await fsp.unlink(path.join(dir, n)); gone.push(n); } catch { /* already gone or not ours */ }
  }
  return gone;
}

module.exports = { sweepParts, scan, archive, verify, restore, __readManifest: readManifest };
