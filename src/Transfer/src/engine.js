'use strict';
// The queue. One job at a time, many files, a few at once.
// Resumes from the last byte of every file, verifies each file with SHA-256,
// and never writes anything to a source file: sources are opened read-only.
const fs = require('fs'), fsp = fs.promises, path = require('path'), crypto = require('crypto'), os = require('os');
const { pipeline } = require('stream/promises'), { Transform } = require('stream');
const C = require('./classify');

const CHUNK = 1 << 20;
const PREALLOC_MIN = 4 * 1024 * 1024, PREALLOC_MAX = 64 * 1024 * 1024;
const PIPE_MIN = 4 * 1024 * 1024;
const SAVE_MS = 1000, LIST_MAX = 500;
const SPEED_MS = 2000;
// The window draws speed against progress, so the engine keeps a bounded history of
// (bytes done, bytes per second). 388 points is one per pixel column of the graph at the
// card's real width; when the buffer fills, every second point is kept and the sampling
// interval doubles, so a two-hour job costs exactly what a two-minute one costs: two
// typed arrays of 388 numbers, 6.2 KB.
const SERIES_MAX = 388, SERIES_MS = 250;
const PART = '.part';

const uid = () => crypto.randomBytes(6).toString('hex');
const nowIso = () => new Date().toISOString();

class Transfer {
  // The per-file problem text follows the language the window is showing, not a fixed one.
  lang() { try { return this.log && this.log.settings && this.log.settings().lang === 'en' ? 'en' : 'ar'; } catch { return 'ar'; } }
  constructor(o = {}) {
    this.dataDir = o.dataDir || path.join(os.tmpdir(), 'transfer');
    this.log = o.log || { info() {}, warn() {}, error() {} };
    this.emit = o.emit || (() => {});
    this.parallel = Math.max(1, Math.min(4, o.parallel || 2));
    this.verify = o.verify !== false;
    this.stateFile = path.join(this.dataDir, 'state.json');
    this.state = { job: null };
    this.workers = 0;
    this.stopped = false;
    this.finished = false;
    this.samples = [];
    this.lastSave = 0;
    this.lastEmit = 0;
    this.lastState = '';
    this.seriesP = new Float64Array(SERIES_MAX);
    this.seriesV = new Float64Array(SERIES_MAX);
    this.seriesN = 0;
    this.seriesMs = SERIES_MS;
    this.seriesAt = 0;
    this.seriesSent = 0;
    this.seriesReset = true;
    this.load();
  }

  // ---------- persistence ----------
  load() {
    let s = null;
    try { s = JSON.parse(fs.readFileSync(this.stateFile, 'utf8')); } catch { s = null; }
    this.state = s && s.job ? s : { job: null };
    const j = this.state.job;
    if (!j) return;
    j.parts = Array.isArray(j.parts) ? j.parts : [];
    j.problems = Array.isArray(j.problems) ? j.problems : [];
    for (const p of j.problems) if (!Array.isArray(p.files)) p.files = p.fileId ? [p.fileId] : [];
    // A job that was running when the app closed, or when the power went, comes back paused.
    if (j.state === 'running') j.state = 'paused';
    for (const f of j.files) {
      if (f.state === 'copying' || f.state === 'verifying') f.state = 'pending';
      if (f.state === 'done' || f.state === 'skipped') continue;
    }
    this.log.info(`state loaded: ${j.files.length} files, state ${j.state}`);
  }
  save(force) {
    const t = Date.now();
    if (!force && t - this.lastSave < SAVE_MS) return;
    this.lastSave = t;
    try {
      fs.mkdirSync(this.dataDir, { recursive: true });
      const tmp = this.stateFile + '.tmp';
      fs.writeFileSync(tmp, JSON.stringify(this.state));
      fs.renameSync(tmp, this.stateFile);
    } catch (e) { this.log.warn('state not saved: ' + e.message); }
  }

  // ---------- job setup ----------
  static async expand(p) {
    const out = [];
    const st = await fsp.lstat(p);
    if (st.isDirectory()) {
      const base = path.basename(p);
      async function walk(dir, rel) {
        let d;
        try { d = await fsp.opendir(dir); } catch { return; }
        for await (const e of d) {
          if (e.isSymbolicLink()) continue;
          const full = path.join(dir, e.name), r = rel ? path.join(rel, e.name) : e.name;
          if (e.isDirectory()) await walk(full, r);
          else if (e.isFile()) { try { const s = await fsp.stat(full); out.push({ src: full, rel: path.join(base, r), size: s.size }); } catch {} }
        }
      }
      await walk(p, '');
    } else if (st.isFile()) {
      out.push({ src: p, rel: path.basename(p), size: st.size });
    }
    return out;
  }

  async addSources(paths, dest) {
    const files = [];
    for (const p of paths) {
      for (const f of await Transfer.expand(p)) files.push({ id: uid(), src: f.src, rel: f.rel, size: f.size, done: 0, state: 'pending', tries: 0, cause: null });
    }
    if (!files.length) return null;
    // A job that is still alive takes the new files. Replacing it here would stop the
    // files that are already moving, so adding is an append for as long as it runs.
    const cur = this.state.job;
    if (cur && (cur.state === 'running' || cur.state === 'paused' || cur.state === 'waiting')) {
      Transfer.merge(cur, files);
      if (dest && !cur.dest) { cur.dest = dest; if (cur.state === 'needs-dest') cur.state = 'ready'; }
      else if (dest && cur.dest && path.resolve(dest) !== path.resolve(cur.dest)) this.log.warn("add: kept the running job's destination");
      this.finished = false;
      this.save(true);
      this.log.info(`files added to the running job: ${files.length}, now ${cur.files.length}`);
      this.push(true);
      if (cur.state === 'running') this.pump();
      return cur.id;
    }
    const job = { id: uid(), createdAt: nowIso(), dest: dest || '', state: dest ? 'ready' : 'needs-dest', files: [], problems: [], parts: [], startedAt: null, finishedAt: null };
    Transfer.merge(job, files);
    this.state = { job };
    this.resetSeries();
    this.finished = false;
    this.save(true);
    this.log.info(`job created: ${job.files.length} files`);
    this.push();
    return job.id;
  }

  // Files join the job, and every relative name inside it stays unique, including the
  // names of files that are already queued.
  static merge(job, files) {
    job.parts = Array.isArray(job.parts) ? job.parts : [];
    job.problems = Array.isArray(job.problems) ? job.problems : [];
    const seen = new Map();
    for (const f of job.files) { const k = f.rel.toLowerCase(); seen.set(k, (seen.get(k) || 0) + 1); }
    for (const f of files) {
      const k = f.rel.toLowerCase();
      if (seen.has(k)) { const n = seen.get(k) + 1; f.rel = Transfer.bothName(f.rel, n); seen.set(k, n); }
      else seen.set(k, 1);
      job.files.push(f);
    }
  }

  // What is too long is the whole path, not the file name on its own: a long folder chain
  // fails just as hard as a long name. Trim whole words at a time, folders included, keeping
  // the extension and every folder level. Two names that differ only at the end must not land
  // on one name: `taken` holds what the destination already has, and a collision gets a
  // numeric suffix so the two files stay two files.
  static shortenRel(rel, budget, taken) {
    const sep = rel.includes('\\') ? '\\' : '/';
    const parts = rel.split(/[\\/]/);
    const last = parts.pop();
    const ext = path.extname(last);
    const pieces = parts.concat([path.basename(last, ext)]);
    const words = pieces.map(p => (p.match(/[^\-_. ]+[\-_. ]*|[^\-_. ]+/g) || [p]).slice());
    const build = n => pieces.map((p, i) => (i === pieces.length - 1 ? p + (n ? '-' + n : '') + ext : p)).join(sep);
    const fits = n => build(n).length <= budget;
    while (!fits(0)) {
      let idx = -1, best = -1;
      for (let i = 0; i < pieces.length; i++) {
        if (words[i].length <= 1) continue;
        if (pieces[i].length > best) { best = pieces[i].length; idx = i; }
      }
      if (idx >= 0) { words[idx].pop(); pieces[idx] = words[idx].join('').replace(/[\-_. ]+$/, ''); continue; }
      let k = -1, longest = 1;
      for (let i = 0; i < pieces.length; i++) if (pieces[i].length > longest) { longest = pieces[i].length; k = i; }
      if (k < 0) break;
      pieces[k] = pieces[k].slice(0, -1);
    }
    let n = 0;
    if (taken) {
      const has = s => taken.has(String(s).toLowerCase());
      while (has(build(n))) {
        n++;
        while (!fits(n)) {
          let k = -1, longest = 1;
          for (let i = 0; i < pieces.length; i++) if (pieces[i].length > longest) { longest = pieces[i].length; k = i; }
          if (k < 0) break;
          pieces[k] = pieces[k].slice(0, -1);
        }
      }
    }
    return build(n);
  }

  static bothName(rel, n) {
    const d = path.dirname(rel), e = path.extname(rel), b = path.basename(rel, e);
    return path.join(d, `${b} (${n})${e}`);
  }

  setDest(dest) {
    const j = this.state.job;
    if (!j) return;
    j.dest = dest;
    if (j.state === 'needs-dest') j.state = 'ready';
    this.save(true); this.push();
  }

  // ---------- running ----------
  async start() {
    const j = this.state.job;
    if (!j || !j.dest) return false;
    if (j.state === 'running') return true;
    j.state = 'running';
    if (!j.startedAt) j.startedAt = nowIso();
    if (typeof j.destExisted !== 'boolean') { try { j.destExisted = (await fsp.stat(j.dest)).isDirectory(); } catch { j.destExisted = false; } }
    this.adaptParallel(j);
    this.stopped = false;
    this.finished = false;
    this.log.info('job started');
    this.save(true); this.push();
    this.pump();
    return true;
  }

  // Same physical place on both ends means one queue is enough; two volumes can take more.
  // Best effort: the device id on POSIX, the drive letter on Windows, and the user's own
  // number whenever the two ends cannot be told apart.
  deviceKey(p) {
    try {
      if (process.platform === 'win32') return 'vol:' + path.parse(path.resolve(p)).root.toUpperCase();
      const st = fs.statSync(p);
      return 'dev:' + st.dev;
    } catch { return null; }
  }
  adaptParallel(j) {
    const base = this.baseParallel || this.parallel;
    this.baseParallel = base;
    const destKey = this.deviceKey(j.dest);
    const srcKey = j.files.length ? this.deviceKey(j.files[0].src) : null;
    let n = base;
    if (destKey && srcKey) n = (destKey === srcKey) ? Math.min(base, 2) : Math.min(4, base + 1);
    this.parallelNote = destKey && srcKey ? (destKey === srcKey ? 'same-device' : 'different-device') : 'unknown';
    this.parallel = n;
    this.log.info(`parallel set to ${n} (${this.parallelNote})`);
  }

  pause() {
    const j = this.state.job;
    if (!j || (j.state !== 'running' && !j.waitingForDrive)) return;
    j.waitingForDrive = false;
    this.stopped = true;
    j.state = 'paused';
    this.save(true);
    this.log.info('job paused');
    this.push();
  }

  resume() {
    const j = this.state.job;
    if (!j) return;
    if (j.state === 'paused' || j.state === 'waiting') { this.stopped = false; this.finished = false; j.state = 'running'; this.save(true); this.push(); this.pump(); }
  }

  async cancel() {
    const j = this.state.job;
    if (!j) return;
    this.stopped = true;
    j.state = 'cancelled';
    j.finishedAt = nowIso();
    this.save(true); this.push();
    // Let the workers stop, then take back the half-copied files. A cancelled job is
    // never resumed, so a .part left behind is only junk in his folder.
    await this.waitIdle(5000);
    await this.cleanupParts(j);
    this.save(true); this.push(true);
  }

  async clear() {
    const j = this.state.job;
    // A worker that is still alive - a copy in flight, or a job waiting for the drive -
    // would go on writing into a job that is no longer there, and its part file would be
    // left behind with nothing tracking it. Refuse until the workers are idle.
    if (this.workers > 0) return false;
    if (j && j.state === 'running') return false;
    if (j) await this.cleanupParts(j);
    this.state = { job: null };
    this.resetSeries();
    this.save(true); this.push();
    return true;
  }

  waitIdle(ms) {
    return new Promise(res => {
      const t0 = Date.now();
      const tick = () => { if (this.workers === 0 || Date.now() - t0 >= ms) return res(); setTimeout(tick, 50); };
      tick();
    });
  }

  // Only the .part files this job was writing; a real destination file is never touched.
  async cleanupParts(j) {
    const parts = Array.isArray(j.parts) ? j.parts.slice() : [];
    j.parts = [];
    for (const p of parts) {
      try { await fsp.unlink(p); this.log.info('removed a half-copied file'); }
      catch (e) { if (e.code !== 'ENOENT') this.log.warn('half-copied file not removed: ' + e.code); }
    }
  }

  next() {
    const j = this.state.job;
    return j.files.find(f => f.state === 'pending');
  }

  pump() {
    const j = this.state.job;
    if (!j || j.state !== 'running' || this.stopped) return;
    while (this.workers < this.parallel) {
      const f = this.next();
      if (!f) break;
      this.workers++;
      this.runFile(f).catch(e => this.log.error('worker: ' + (e && e.message))).finally(() => {
        this.workers--;
        this.afterWork();
        if (this.state.job && this.state.job.state === 'running') this.pump();
      });
    }
    this.afterWork();
  }

  // The job is over: close the curve at the last byte, with the last speed it actually had.
  // Without this the curve stops wherever the last sample happened to catch it, short of the
  // end, and the gap reads as missing data rather than as a finished job.
  finishSeries(j) {
    if (!this.seriesN) return;
    const total = j.files.reduce((a, f) => a + f.size, 0);
    let v = 0;
    for (let i = this.seriesN - 1; i >= 0; i--) if (this.seriesV[i] > 0) { v = this.seriesV[i]; break; }
    const keep = this.speed;
    this.speed = v;
    this.seriesAt = 0;
    this.recordSample(total, Date.now());
    this.speed = keep;
  }

  afterWork() {
    const j = this.state.job;
    if (!j) return;
    const busy = j.files.some(f => f.state === 'pending' || f.state === 'copying' || f.state === 'verifying');
    const blocked = j.files.filter(f => f.state === 'blocked');
    const failed = j.files.filter(f => f.state === 'failed');
    if (!busy && this.workers === 0) {
      if (blocked.length) { if (j.state !== 'waiting') { j.state = 'waiting'; this.save(true); } }
      else if (j.state === 'running') {
        j.state = 'done';
        j.finishedAt = nowIso();
        this.finishSeries(j);
        this.log.info(`job finished: ${j.files.filter(f => f.state === 'done').length} done, ${failed.length} failed, ${j.files.filter(f => f.state === 'skipped').length} skipped`);
        this.save(true);
        this.reportJob();
      }
    }
    this.push();
  }

  counts() {
    const j = this.state.job; if (!j) return {};
    const c = { total: j.files.length, copied: 0, verified: 0, failed: 0, skipped: 0, blocked: 0, bytes: 0, resumed: 0, causes: {} };
    for (const f of j.files) {
      c.bytes += f.size;
      if (f.state === 'done') { c.copied++; if (f.hash) c.verified++; }
      if (f.state === 'failed') { c.failed++; c.causes[f.cause || 'unknown'] = (c.causes[f.cause || 'unknown'] || 0) + 1; }
      if (f.state === 'skipped') c.skipped++;
      if (f.state === 'blocked') { c.blocked++; c.causes[f.cause || 'unknown'] = (c.causes[f.cause || 'unknown'] || 0) + 1; }
      if (f.resumedFrom) c.resumed++;
    }
    c.avgFile = j.files.length ? Math.round(c.bytes / j.files.length) : 0;
    c.parallel = this.parallel; c.verify = this.verify ? 'on' : 'off';
    return c;
  }

  reportJob() {
    const j = this.state.job; if (!j) return;
    const c = this.counts();
    const ctx = { op: 'copy', stage: 'finished', counts: c };
    if (c.failed || c.blocked) this.log.report(ctx, Object.assign(new Error(`${c.failed} failed, ${c.blocked} blocked`), { code: 'JOB_PARTIAL', cause: Object.keys(c.causes)[0] || 'unknown' }));
    else this.log.report(ctx);
  }

  // ---------- one file ----------
  async runFile(f) {
    const j = this.state.job;
    if (j.state !== 'running' || this.stopped) { f.state = 'pending'; return; }
    f.state = 'copying'; f.cause = null; f.error = null;
    this.push();
    const destPath = path.join(j.dest, f.rel);
    try {
      const dir = path.dirname(destPath);
      this.dirs = this.dirs || new Set();
      try { if (!this.dirs.has(dir)) { await fsp.mkdir(dir, { recursive: true }); this.dirs.add(dir); } }
      catch (me) { if (['ENOENT', 'ENOTCONN', 'ENODEV', 'EACCES', 'EPERM'].includes(me.code)) me.cause = 'drive-offline'; throw me; }
      // The name is checked before anything is copied. A file that is already there is a
      // question for him, and copying the whole file to a .part first only to ask it after
      // is time he does not get back.
      let target = destPath;
      if (await exists(target)) {
        const p = this.problem(f, 'conflict', 'keep-both');
        f.state = 'blocked';
        this.save(); this.push();
        return;
      }
      const part = destPath + PART;
      j.parts = Array.isArray(j.parts) ? j.parts : [];
      if (!j.parts.includes(part)) j.parts.push(part);
      let have = 0;
      try { const st = await fsp.stat(part); have = st.size; } catch {}
      // A preallocated file has its full length before the data is written, so its size
      // says nothing about how far the copy got. Those start again from zero.
      if (f.prealloc && have > 0) { await fsp.unlink(part).catch(() => {}); have = 0; f.prealloc = false; }
      if (have > f.size) { await fsp.unlink(part).catch(() => {}); have = 0; }
      if (have > 0) { f.resumedFrom = have; this.log.info(`resuming a file from byte ${have}`); }
      f.done = have;
      let srcHash = null;
      // A part that is already the file's full length was not finished by this job: either it
      // is a preallocated file with nothing written into it, or the flag that says so was lost
      // when the app died before its next save. Its length proves nothing, so it is read
      // against the source before it is allowed to take the real name.
      if (have === f.size && f.size > 0) {
        const a0 = await sha256File(f.src, () => this.stopped);
        const b0 = await sha256File(part, () => this.stopped);
        if (a0 === b0) srcHash = a0;
        else {
          await fsp.unlink(part).catch(() => {});
          have = 0; f.done = 0; f.resumedFrom = 0;
          this.log.warn('a part file was the full length but not the file: copying it again');
        }
      }
      if (have < f.size) {
        // Preallocate the small files so the drive lays them out in one run.
        if (have === 0 && f.size >= PREALLOC_MIN && f.size <= PREALLOC_MAX) {
          try { const fh = await fsp.open(part, 'w'); await fh.truncate(f.size); await fh.close(); f.prealloc = true; }
          catch { f.prealloc = false; }
        }
        srcHash = f.size >= PIPE_MIN ? await this.copyRange(f, part, have) : await this.copySimple(f, part, have);
      }
      f.state = 'verifying';
      this.push();
      if (this.verify) {
        const b = await sha256File(part, () => this.stopped);
        const a = srcHash || await sha256File(f.src, () => this.stopped);
        if (a !== b) {
          await fsp.unlink(part).catch(() => {});
          j.parts = j.parts.filter(x => x !== part);
          f.done = 0;
          throw Object.assign(new Error('hash mismatch'), { cause: 'hash' });
        }
        f.hash = a;
      }
      await fsp.rename(part, target);
      j.parts = j.parts.filter(x => x !== part);
      f.state = 'done'; f.done = f.size; f.tries = 0;
      this.save(); this.push();
      this.log.info(`file copied${this.verify ? ' and verified' : ''}`);
    } catch (e) {
      if (e.code === 'PAUSED') { f.state = 'pending'; this.save(); return; }
      let cause = C.causeAt(e, j.dest);
      // A source drive that went away makes every file on it look "gone". That is one wait for
      // the drive, not a thousand files to retry and skip, and it must not hold the other files.
      if (cause === 'source-gone' && await this.sourceOffline(f)) { e.cause = 'source-offline'; cause = 'source-offline'; }
      const prop = C.proposal(e, this.lang());
      f.tries = (f.tries || 0) + 1;
      f.cause = cause;
      this.log.error(`file failed: ${C.summaryOf(e)} at try ${f.tries}`);
      if (prop.transient && f.tries <= (prop.retries || 0)) {
        f.state = 'pending';
        this.save(); this.push();
        await new Promise(r => setTimeout(r, Math.min(prop.waitMs || 5000, 20000)));
        return;
      }
      // A file that resumed from a half copy can fail its hash because the half copy was
      // never complete: a preallocated file has its full length before its data is
      // written, so a crash during that copy looks finished. Copy it again from zero once
      // instead of asking him about a file that was never damaged.
      if (cause === 'hash' && f.resumedFrom > 0 && !f.rehash) {
        f.rehash = true; f.done = 0; f.resumedFrom = 0; f.state = 'pending';
        this.log.info('a resumed file did not match, copying it again from the start');
        this.save(); this.push();
        return;
      }
      // One approved retry was the promise, and it did not work: skip the file instead of
      // opening the same card again.
      if (f.retryOnce === cause) {
        f.retryOnce = null;
        f.state = 'skipped'; f.done = 0;
        this.log.info('file skipped after its second failure');
        this.save(); this.push();
        return;
      }
      f.state = 'failed';
      this.problem(f, cause, prop.action);
      this.save(); this.push();
    }
  }

  // Small files: one open, one write, one sync. The stream pipeline below costs more in
  // object churn than it saves at this size, and there is only one chunk to move anyway.
  async copySimple(f, part, from) {
    const hash = crypto.createHash('sha256');
    const fh = await fsp.open(part, from > 0 ? 'r+' : 'w');
    let pos = from;
    try {
      const rs = fs.createReadStream(f.src, { start: from, highWaterMark: CHUNK });
      for await (const chunk of rs) {
        if (this.stopped) { rs.destroy(); throw Object.assign(new Error('paused'), { code: 'PAUSED' }); }
        hash.update(chunk);
        await fh.write(chunk, 0, chunk.length, pos);
        pos += chunk.length;
        f.done = pos;
        this.progress(f);
      }
      await fh.sync();
    } finally { await fh.close(); }
    return from === 0 ? hash.digest('hex') : null;
  }

  // One read pass, one write pass, overlapped: the read stream keeps filling while the
  // write stream drains, and the source hash is taken from the same bytes on the way through.
  async copyRange(f, part, from) {
    const hash = crypto.createHash('sha256');
    let pos = from;
    const rs = fs.createReadStream(f.src, { start: from, highWaterMark: CHUNK });
    const ws = fs.createWriteStream(part, from > 0 ? { flags: 'r+', start: from } : { flags: 'w' });
    const tap = new Transform({
      transform: (chunk, enc, cb) => {
        if (this.stopped) return cb(Object.assign(new Error('paused'), { code: 'PAUSED' }));
        hash.update(chunk);
        pos += chunk.length;
        f.done = pos;
        this.progress(f);
        cb(null, chunk);
      }
    });
    try { await pipeline(rs, tap, ws); }
    catch (e) { if (this.stopped) throw Object.assign(new Error('paused'), { code: 'PAUSED' }); throw e; }
    // Only a copy that started at zero has hashed the whole file.
    return from === 0 ? hash.digest('hex') : null;
  }

  // One card per cause, not per file: a drive that goes away blocks hundreds of files
  // at once, and a thousand identical cards is not a failure list. A conflict keeps its
  // own card per name only because every name is a different question; the actions are
  // the same, so the card still carries every file it covers.
  problem(f, cause, action) {
    const j = this.state.job;
    j.problems = Array.isArray(j.problems) ? j.problems : [];
    let p = j.problems.find(x => !x.closed && x.cause === cause);
    if (!p) {
      p = { id: uid(), fileId: f.id, cause, action, createdAt: nowIso(), tries: f.tries || 0, closed: false, files: [] };
      j.problems.push(p);
    }
    if (!Array.isArray(p.files)) p.files = p.fileId ? [p.fileId] : [];
    if (!p.files.includes(f.id)) p.files.push(f.id);
    if (!p.fileId) p.fileId = f.id;
    p.count = p.files.length;
    f.state = 'blocked';
    this.log.warn(`problem: ${cause} (${p.count})`);
    return p;
  }

  // The drive card says "I will wait for the drive, then carry on from where it stopped",
  // so this is that wait: the destination is tried every few seconds until it answers, and
  // then the files it was holding carry on from the bytes they already have.
  async waitForDrive(j, files) {
    if (this.driveWait) return;
    this.driveWait = true;
    j.waitingForDrive = true;
    let gaveUp = false;
    this.save(true); this.push(true);
    try {
      const every = this.driveWaitMs || 5000, tries = Math.ceil((this.driveWaitTotalMs || 3600000) / every); // an hour
      for (let i = 0; i < tries; i++) {
        await new Promise(r => setTimeout(r, every));
        if (this.state.job !== j || j.state === 'cancelled' || this.stopped) return;
        const where = await this.driveState(j);
        if (where === 'folder-gone') {
          for (const f of files) if (f.state === 'blocked' || f.state === 'pending') { f.state = 'blocked'; f.cause = 'dest-gone'; }
          this.problem(files[0], 'dest-gone', 'retry');
          j.state = 'waiting';
          this.save(true); this.push(true);
          this.log.warn('the destination folder is gone: stopping to ask');
          return;
        }
        if (where !== 'there') continue;
        for (const f of files) if (f.state === 'blocked' || f.state === 'pending') { f.state = 'pending'; f.tries = 0; }
        j.waitingForDrive = false;
        if (j.state === 'waiting') j.state = 'running';
        this.log.info('the drive is back, carrying on');
        this.save(true); this.push(true);
        this.pump();
        return;
      }
      this.log.warn('the drive did not come back within the hour');
      gaveUp = true;
    } finally {
      this.driveWait = false;
      j.waitingForDrive = false;
      // The card that started this wait was closed when he approved it. Without it the job
      // sits in "waiting" with nothing to answer and Resume does nothing, so it comes back.
      if (gaveUp) {
        const closed = (j.problems || []).find(p => p.closed && p.cause === 'drive-offline' &&
          (p.files || []).some(id => files.some(f => f.id === id)));
        if (closed) { closed.closed = false; this.log.info('the drive wait is over: the card is back'); }
        this.save(true); this.push(true);
      }
    }
  }

  // 'there' - the folder is usable; 'folder-gone' - the volume answers but the folder the copy
  // was going into is not on it; 'offline' - nothing answers at that path at all.
  async driveState(j) {
    const dest = j.dest;
    try { const st = await fsp.stat(dest); return st.isDirectory() ? 'there' : 'folder-gone'; }
    catch (e) { if (e.code !== 'ENOENT') return 'offline'; }
    // A folder that was never there is a new destination: it is made when the drive answers,
    // and whether it can be made is the test of whether the drive is really back.
    if (!j.destExisted) {
      try { await fsp.mkdir(dest, { recursive: true }); return 'there'; } catch { return 'offline'; }
    }
    // A folder that was there when the copy started and is not there now is not made again
    // behind his back: that is a folder he deleted, or another disk with the same letter.
    const root = path.parse(path.resolve(dest)).root;
    try { await fsp.access(root); return 'folder-gone'; } catch { return 'offline'; }
  }

  // The volume the source file lives on does not answer at all (as opposed to one file missing).
  async sourceOffline(f) {
    try {
      const root = path.parse(path.resolve(f.src)).root;
      await fsp.access(root);
      return false;
    } catch { return true; }
  }

  // "Wait for the source drive": the source volume is tried every few seconds, and when it answers
  // the files it held carry on from the bytes they already have. Everything else keeps copying.
  async waitForSource(j, files) {
    this.sourceWaits = this.sourceWaits || new Set();
    const key = files.map(f => f.id).join(',');
    if (this.sourceWaits.has(key)) return;
    this.sourceWaits.add(key);
    try {
      const every = this.driveWaitMs || 5000, tries = Math.ceil((this.driveWaitTotalMs || 3600000) / every);
      for (let i = 0; i < tries; i++) {
        await new Promise(r => setTimeout(r, every));
        if (this.state.job !== j || j.state === 'cancelled' || this.stopped) return;
        if (await this.sourceOffline(files[0])) continue;
        for (const f of files) if (f.state === 'blocked') { f.state = 'pending'; f.tries = 0; f.cause = null; }
        this.log.info('the source drive is back, carrying on');
        if (j.state === 'waiting') { j.state = 'running'; this.stopped = false; }
        this.save(true); this.push(true);
        this.pump();
        return;
      }
      this.log.warn('the source drive did not come back within the hour');
      const card = this.problem(files[0], 'source-offline', 'retry');
      for (const f of files) { f.state = 'blocked'; if (!card.files.includes(f.id)) card.files.push(f.id); }
      card.closed = false;
      this.save(true); this.push(true);
    } finally { this.sourceWaits.delete(key); }
  }

  async driveIsBack(j) { return (await this.driveState(j)) === 'there'; }

  // The user's click. Every one of these says what it will do before it does it.
  async approve(problemId, action) {
    const j = this.state.job; if (!j) return;
    const p = j.problems.find(x => x.id === problemId); if (!p || p.closed) return;
    const ids = (Array.isArray(p.files) && p.files.length) ? p.files.slice() : (p.fileId ? [p.fileId] : []);
    const targets = ids.map(id => j.files.find(x => x.id === id)).filter(Boolean);
    if (!targets.length) return;
    p.closed = true;
    p.action = action || p.action;
    this.log.info(`problem approved: ${p.cause} -> ${p.action} (${targets.length} file(s))`);
    // Waiting for the drive is a wait, not another try straight away.
    if (p.cause === 'drive-offline' && p.action === 'retry') {
      this.save(true); this.push(true);
      this.waitForDrive(j, targets).catch(e => this.log.error('drive wait: ' + (e && e.message)));
      return;
    }
    if (p.cause === 'source-offline' && p.action === 'retry') {
      for (const f of targets) f.state = 'blocked';
      this.save(true); this.push(true);
      this.waitForSource(j, targets).catch(e => this.log.error('source wait: ' + (e && e.message)));
      return;
    }
    for (const f of targets) {
      const oldPart = path.join(j.dest, f.rel) + PART;
      if (p.action === 'skip') { f.state = 'skipped'; f.done = 0; await this.dropPart(j, oldPart); }
      else if (p.action === 'keep-both') {
        let n = 2; let rel = Transfer.bothName(f.rel, n);
        while (await exists(path.join(j.dest, rel))) rel = Transfer.bothName(f.rel, ++n);
        await this.movePart(j, oldPart, path.join(j.dest, rel) + PART);
        f.rel = rel; f.state = 'pending';
      } else if (p.action === 'replace') {
        await fsp.unlink(path.join(j.dest, f.rel)).catch(() => {});
        f.state = 'pending';
      } else if (p.action === 'shorten') {
        const taken = new Set(j.files.map(x => String(x.rel).toLowerCase()));
        taken.delete(String(f.rel).toLowerCase());
        let rel = Transfer.shortenRel(f.rel, 259 - path.resolve(j.dest).length, taken);
        for (let n = 1; await exists(path.join(j.dest, rel)); n++) {
          taken.add(rel.toLowerCase());
          rel = Transfer.shortenRel(f.rel, 259 - path.resolve(j.dest).length, taken);
          if (n > 500) break;
        }
        await this.movePart(j, oldPart, path.join(j.dest, rel) + PART);
        f.rel = rel; f.state = 'pending';
      } else { // retry
        f.state = 'pending'; f.tries = 0; f.resumedFrom = 0;
        // The card promised "once more, then skip", so the retry is remembered here.
        f.retryOnce = (C.CAUSES[p.cause] && C.CAUSES[p.cause].thenSkip) ? p.cause : null;
      }
    }
    this.save(true);
    if (j.state === 'waiting') { j.state = 'running'; this.stopped = false; }
    this.push(true);
    this.pump();
  }

  // The copy already made follows the file to its new name, so nothing is copied twice
  // and nothing is left behind under the old name.
  async movePart(j, from, to) {
    if (from === to) return;
    try { await fsp.rename(from, to); } catch { return; }
    if (Array.isArray(j.parts)) {
      j.parts = j.parts.filter(x => x !== from);
      if (!j.parts.includes(to)) j.parts.push(to);
    }
  }

  // A file the user skipped is not wanted at the destination, so its half-copied file goes.
  async dropPart(j, p) {
    try { await fsp.unlink(p); } catch (e) { if (e.code !== 'ENOENT') this.log.warn('half-copied file not removed: ' + e.code); }
    if (Array.isArray(j.parts)) j.parts = j.parts.filter(x => x !== p);
  }

  retryFailed() {
    const j = this.state.job; if (!j) return;
    // A skipped file is one the app gave up on, not one he decided against: trying it again
    // is the same click as trying a failed one.
    for (const f of j.files) if (f.state === 'failed' || f.state === 'skipped') { f.state = 'pending'; f.tries = 0; f.cause = null; f.retryOnce = null; }
    for (const p of j.problems) p.closed = true;
    if (j.state !== 'running') { j.state = 'running'; this.stopped = false; }
    this.save(true); this.push(); this.pump();
  }

  // ---------- progress ----------
  progress(f) {
    const t = Date.now();
    const j = this.state.job;
    const total = j ? j.files.reduce((a, x) => a + Math.min(x.done || 0, x.size), 0) : f.done;
    this.samples.push([t, total]);
    while (this.samples.length > 200) this.samples.shift();
    const cut = t - SPEED_MS;
    const recent = this.samples.filter(s => s[0] >= cut);
    if (recent.length > 1) {
      const dt = (recent[recent.length - 1][0] - recent[0][0]) / 1000;
      const db = recent[recent.length - 1][1] - recent[0][1];
      // A job six percent in has a speed. The first speed used to need a fifth of a second
      // of samples, so the card showed 0 KB/s next to a rising percentage until then. Any
      // movement over a short gap is a real speed; no movement over the whole window is a
      // stall and does read zero.
      if (db > 0 && dt > 0.02) this.speed = db / dt;
      else if (dt > 0.2 && db >= 0) this.speed = db / dt;
    }
    this.recordSample(total, t);
    if (t - this.lastEmit > 120) this.push(true);
  }

  // ---------- speed history ----------
  resetSeries() {
    this.seriesN = 0; this.seriesMs = SERIES_MS; this.seriesAt = 0;
    this.seriesSent = 0; this.seriesReset = true;
  }

  // One point every seriesMs, and never more than SERIES_MAX of them. When the buffer is
  // full the history keeps every second point and halves its resolution, so the shape of a
  // two-hour job survives at 388 points and nothing grows with the length of the job.
  recordSample(total, t = Date.now()) {
    if (this.seriesN && t - this.seriesAt < this.seriesMs) return;
    this.seriesAt = t;
    if (this.seriesN >= SERIES_MAX) {
      for (let i = 0, k = 0; i < SERIES_MAX; i += 2, k++) { this.seriesP[k] = this.seriesP[i]; this.seriesV[k] = this.seriesV[i]; }
      this.seriesN = SERIES_MAX >> 1;
      this.seriesMs *= 2;
      this.seriesReset = true;
    }
    this.seriesP[this.seriesN] = total;
    this.seriesV[this.seriesN] = this.speed || 0;
    this.seriesN++;
  }

  // Only what the window has not seen: the whole series on the first push, after a
  // decimation or a new job, otherwise the one or two points added since the last push.
  // Reading is pure; push() moves the marker, so an API reply that also carries a snapshot
  // cannot swallow points the window has not been sent yet.
  seriesSlice() {
    const from = this.seriesReset ? 0 : Math.min(this.seriesSent, this.seriesN);
    const p = [], v = [];
    for (let i = from; i < this.seriesN; i++) { p.push(Math.round(this.seriesP[i])); v.push(Math.round(this.seriesV[i])); }
    return { from, p, v };
  }

  snapshot() {
    const j = this.state.job;
    if (!j) return { job: null, counts: {}, speed: 0, eta: 0, doneBytes: 0, totalBytes: 0, problems: [], series: { from: 0, p: [], v: [] } };
    const totalBytes = j.files.reduce((a, f) => a + f.size, 0);
    const doneBytes = j.files.reduce((a, f) => a + Math.min(f.done || 0, f.size), 0);
    const speed = this.speed || 0;
    const eta = speed > 1024 ? Math.round((totalBytes - doneBytes) / speed) : 0;
    const active = j.files.filter(f => f.state === 'copying' || f.state === 'verifying').map(f => ({ id: f.id, name: path.basename(f.rel), size: f.size, done: f.done || 0, state: f.state }));
    return {
      job: { id: j.id, dest: j.dest, state: j.state, files: j.files.length, waitingForDrive: !!j.waitingForDrive },
      counts: this.counts(), speed, eta, doneBytes, totalBytes, active,
      series: this.seriesSlice(),
      problems: j.problems.filter(p => !p.closed).map(p => {
        const ids = (Array.isArray(p.files) && p.files.length) ? p.files : (p.fileId ? [p.fileId] : []);
        const group = ids.map(id => j.files.find(x => x.id === id)).filter(Boolean);
        const f = group[0] || {};
        const count = group.length || 1;
        const size = group.reduce((a, x) => a + (x.size || 0), 0);
        return Object.assign({ id: p.id, file: path.basename(f.rel || ''), size, count, tries: p.tries }, C.proposal({ cause: p.cause }, this.lang(), count), { cause: p.cause, action: p.action });
      }),
      // The window draws one row per file, so a job of tens of thousands of files would send
      // megabytes four times a second. The first LIST_MAX travel; the rest are counted.
      list: j.files.slice(0, LIST_MAX).map(f => ({ name: path.basename(f.rel), rel: f.rel, size: f.size, done: f.done || 0, state: f.state, cause: f.cause })),
      listTotal: j.files.length
    };
  }

  // Four updates a second is plenty for a copy in progress, but a state change is news: a job
  // small enough to finish inside that window would otherwise end without the window ever
  // hearing about it, and the window would sit on the state it last saw.
  push(force) {
    const t = Date.now();
    const state = this.state.job ? this.state.job.state : '';
    if (!force && state === this.lastState && t - this.lastEmit < 250) return;
    this.lastState = state;
    this.lastEmit = t;
    const snap = this.snapshot();
    this.emit(snap);
    this.seriesSent = this.seriesN;
    this.seriesReset = false;
  }
}

async function exists(p) { try { await fsp.access(p); return true; } catch { return false; } }
// Verifying a large file reads all of it again, so the pause has to reach inside this
// read too: a hash that only checks the flag at the end makes Pause look broken on a
// file that takes minutes to read.
function sha256File(p, isStopped) {
  return new Promise((res, rej) => {
    const h = crypto.createHash('sha256');
    const s = fs.createReadStream(p, { highWaterMark: CHUNK });
    s.on('data', c => {
      if (isStopped && isStopped()) { s.destroy(); rej(Object.assign(new Error('paused'), { code: 'PAUSED' })); return; }
      h.update(c);
    });
    s.on('error', rej);
    s.on('end', () => res(h.digest('hex')));
  });
}

module.exports = { Transfer, sha256File, exists };
