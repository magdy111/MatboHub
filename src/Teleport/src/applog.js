'use strict';
// Own log, own reports. It reads nothing about any other program: no process list,
// no hooks, no watching. The only file it reads is this app's own log.
const fs = require('fs'), path = require('path'), os = require('os'), https = require('https');
const ENDPOINT = process.env.TR_ENDPOINT || 'https://appshub-logs.magdy-matbouly.workers.dev';
const KEY = '3c78af211d33a70c879309d379ab8fbc2dfed1e4'; // the same public filter key the Hub sends; the server's own caps are the protection
const APP = 'transfer';
const MAX_LOG = 1024 * 1024, MAX_FAIL_DAY = 3, MAX_OK_DAY = 3, MAX_DISTINCT = 40, MAX_PENDING = 3;
const dataDir = () => process.env.TR_DATA || path.join(process.env.LOCALAPPDATA || process.env.APPDATA || path.join(os.homedir(), '.local', 'share'), 'Teleport');
const f = n => path.join(dataDir(), n);

// The one folder the apps in the family write their logs to: Documents/Instinct Logs, so the
// button in the Hub can put every app's log in one file there. If it cannot be written to - a
// locked profile, a redirected Documents folder - the app's own folder is used instead, so a
// log is never lost to a permission problem.
let logFolder = null;
function logDir() {
  if (logFolder) return logFolder;
  const home = process.env.USERPROFILE || os.homedir();
  const tries = [
    process.env.TR_LOG_DIR,
    path.join(home, 'Documents', 'Instinct Logs'),
    path.join(process.env.OneDrive || path.join(home, 'OneDrive'), 'Documents', 'Instinct Logs')
  ].filter(Boolean);
  for (const dir of tries) {
    try { fs.mkdirSync(dir, { recursive: true }); fs.accessSync(dir, fs.constants.W_OK); return (logFolder = dir); } catch {}
  }
  return (logFolder = path.join(dataDir(), 'logs'));
}
const logFile = () => path.join(logDir(), 'transfer.log');
const rd = (file, d) => { try { return JSON.parse(fs.readFileSync(file, 'utf8')); } catch { return d; } };
const wr = (file, o) => { try { fs.mkdirSync(dataDir(), { recursive: true }); fs.writeFileSync(file, JSON.stringify(o, null, 1)); } catch {} };
let version = '0';
function init(v) { version = v; }
function settings() { return Object.assign({ autoReport: true, parallel: 2, verify: true, contextMenu: false, pasteHook: true }, rd(f('settings.json'), {})); }
function setSettings(p) { const s = Object.assign(settings(), p); wr(f('settings.json'), s); return s; }

// Anything that looks like a path is cut down to its extension; the user's folder and machine name never leave.
function clean(s) {
  s = String(s == null ? '' : s);
  const ext = p => { const m = /(\.[A-Za-z0-9]{1,6})(?:\.part)?$/.exec(p.trim()); return m ? m[1] : ''; };
  s = s.replace(/(['"])((?:[A-Za-z]:[\\/]|\/|\\\\)[^'"\n]*)\1/g, (m, q, p) => q + '<path' + ext(p) + '>' + q);
  s = s.replace(/[A-Za-z]:[\\/][^\n]*/g, m => '<path' + ext(m) + '>');
  s = s.replace(/\\\\[^\s"'<>|\n]+[^\n]*/g, '<unc>');
  s = s.replace(/(^|[\s=(])\/(?:Users|home|Volumes|tmp|var|mnt|media|root)\/[^\n]*/g, (m, pre) => pre + '<path>');
  try { const u = os.userInfo().username, h = os.hostname();
    if (u && u.length > 2) s = s.split(u).join('<user>');
    if (h && h.length > 2) s = s.split(h).join('<host>'); } catch {}
  return s;
}
// Every point of the app's work is written down, with nothing to switch off: a log that was
// turned off is a log that is missing exactly when it is wanted.
function write(level, msg) {
  try {
    fs.mkdirSync(logDir(), { recursive: true });
    const file = logFile();
    try { if (fs.statSync(file).size > MAX_LOG) fs.renameSync(file, file + '.1'); } catch {}
    fs.appendFileSync(file, `${new Date().toISOString()} [${level}] ${clean(msg)}\n`);
  } catch {}
}
const info = m => write('INFO', m), warn = m => write('WARN', m), error = m => write('ERROR', m);
function tail(n = 80) { try { return fs.readFileSync(logFile(), 'utf8').trimEnd().split('\n').slice(-n).join('\n'); } catch { return ''; } }

const bucket = b => b < 1e8 ? '<100MB' : b < 1e9 ? '100MB-1GB' : b < 1e10 ? '1-10GB' : b < 1e11 ? '10-100GB' : '>100GB';
function summary(ctx, err) {
  const c = ctx.counts || {}, ok = !err;
  const L = [
    `kind: ${ok ? 'success' : 'failure'}`, `operation: ${ctx.op}`, `app version: ${version}`,
    `os: ${os.platform()} ${os.release()} ${os.arch()}`, `runtime: node ${process.versions.node}${process.versions.electron ? ' electron ' + process.versions.electron : ''}`,
    `stage reached: ${ctx.stage}`,
    `files: total ${c.total ?? '-'}, copied ${c.copied ?? '-'}, verified ${c.verified ?? '-'}, failed ${c.failed ?? '-'}, skipped ${c.skipped ?? '-'}, blocked ${c.blocked ?? '-'}`,
    `size: ${c.bytes != null ? bucket(c.bytes) : '-'}`,
    `average file: ${c.avgFile != null ? bucket(c.avgFile) : '-'}`,
    `resumed from partial: ${c.resumed ?? '-'}`, `parallel: ${c.parallel ?? '-'}`, `verify: ${c.verify ?? '-'}`
  ];
  if (ctx.causes && Object.keys(ctx.causes).length) L.push('causes: ' + Object.entries(ctx.causes).map(([k, v]) => k + '=' + v).join(', '));
  if (err) { L.push(`error code: ${err.code || 'none'}`, `cause: ${ctx.cause || 'unknown'}`, `error: ${clean(err.message)}`, `at: ${clean((err.stack || '').split('\n')[1] || '').trim()}`); }
  return L.join('\n');
}

// Rules are local, so a broken release cannot turn into a flood: one report per distinct case,
// three failures and three successes a day, forty distinct cases for the life of the machine,
// a short queue for when the machine is offline, and quiet when the server says slow down.
const stateFile = () => f('autoreport.json');
const load = () => Object.assign({ sent: [], pending: [], quietUntil: '' }, rd(stateFile(), {}));
const day = () => new Date().toISOString().slice(0, 10);
function report(ctx, err) {
  try {
    const s = settings();
    if (!s.autoReport) { info('auto report: off in settings, nothing sent'); return; }
    const ok = !err;
    const sig = ok ? `ok:${ctx.op}:${version}` : `fail:${ctx.op}:${ctx.stage}:${ctx.cause || (err && err.code) || clean(err && err.message).slice(0, 60)}:${version}`;
    const st = load();
    if (st.sent.some(e => e.sig === sig) || st.pending.some(e => e.sig === sig)) { info('auto report: already reported, not sending again'); return; }
    if (st.sent.length >= MAX_DISTINCT) { warn('auto report: distinct limit reached'); return; }
    const today = st.sent.filter(e => e.day === day() && e.ok === ok).length;
    if (today >= (ok ? MAX_OK_DAY : MAX_FAIL_DAY)) { warn('auto report: daily limit reached'); return; }
    st.pending.push({ sig, ok, kind: ok ? 'success' : 'failure', summary: summary(ctx, err), log: tail(ok ? 20 : 80), at: new Date().toISOString() });
    while (st.pending.length > MAX_PENDING) st.pending.shift();
    wr(stateFile(), st); info(`auto report: ${ok ? 'success' : 'failure'} queued`);
    flush();
  } catch (e) { warn('auto report: ' + e.message); }
}
let sending = false;
async function flush() {
  if (sending) return; sending = true;
  try {
    const st = load();
    if (st.quietUntil && Date.now() < Date.parse(st.quietUntil)) return;
    for (const e of [...st.pending]) {
      const r = await post({ app: APP, appVersion: version, hubVersion: '', os: `${os.platform()} ${os.release()} ${os.arch()}`, kind: e.kind, summary: e.summary, log: e.log });
      const now = load();
      if (r.ok) { now.pending = now.pending.filter(x => x.sig !== e.sig); now.sent.push({ sig: e.sig, ok: e.ok, day: day(), number: r.number }); wr(stateFile(), now); info('auto report sent, issue ' + r.number); continue; }
      if (r.status === 429) { now.quietUntil = new Date(Date.now() + Math.min(86400, Math.max(3600, r.retry || 3600)) * 1000).toISOString(); wr(stateFile(), now); warn('auto report: server asked to slow down'); return; }
      warn('auto report: not sent (' + (r.status || r.error) + '), stays queued'); return;
    }
  } finally { sending = false; }
}
function post(payload) {
  return new Promise(res => {
    try {
      const body = JSON.stringify(payload), u = new URL(ENDPOINT);
      const req = https.request({ hostname: u.hostname, port: u.port || 443, path: u.pathname, method: 'POST', timeout: 12000,
        headers: { 'content-type': 'application/json', 'content-length': Buffer.byteLength(body), 'x-report-key': KEY, 'user-agent': 'Transfer-Windows' } }, r => {
        let d = ''; r.on('data', c => d += c); r.on('end', () => { let j = {}; try { j = JSON.parse(d); } catch {} res({ ok: r.statusCode < 300 && j.ok === true, status: r.statusCode, number: j.number || 0, retry: +r.headers['retry-after'] || 0 }); });
      });
      req.on('error', e => res({ ok: false, error: e.code || e.message })); req.on('timeout', () => { req.destroy(); res({ ok: false, error: 'timeout' }); });
      req.end(body);
    } catch (e) { res({ ok: false, error: e.message }); }
  });
}
module.exports = { APP, init, settings, setSettings, info, warn, error, clean, summary, report, flush, dataDir, logDir, logFile, tail };
