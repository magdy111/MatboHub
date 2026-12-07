'use strict';
const http = require('http'), fs = require('fs'), path = require('path'), crypto = require('crypto');
const E = require('./engine'), Log = require('./applog');
function start(opts = {}) {
  Log.init(opts.version || require('../package.json').version); Log.info('app started'); Log.flush();
  const pick = opts.pick || (async () => null);
  let events = [], clients = new Set(), job = null, jobOp = '';
  const emit = ev => { events.push(ev); if (events.length > 200) events.shift(); for (const c of clients) c.write('data: ' + JSON.stringify(ev) + '\n\n'); };
  const body = req => new Promise(r => { let b = ''; req.on('data', d => b += d); req.on('end', () => r(b ? JSON.parse(b) : {})); });
  const send = (res, code, o) => { res.writeHead(code, { 'content-type': 'application/json; charset=utf-8' }); res.end(JSON.stringify(o)); };
  const run = (op, fn) => { if (job) { Log.warn(`${op} refused: ${jobOp} is already running`); return false; } jobOp = op; const ctx = { op, stage: 'start' }; Log.info(`${op} started`);
    job = fn(ctx).then(r => { const conflict = r && r.status === 'conflicts'; Log.info(`${op} finished${conflict ? ' (waiting for conflict answer)' : ''}, stage ${ctx.stage}`); if (!conflict) Log.report(ctx); emit({ phase: 'done', result: r }); },
      e => { Log.error(`${op} failed at ${ctx.stage}: ${e.code || ''} ${e.message}`); if (!['NO_SPACE'].includes(e.code)) Log.report(ctx, e); emit({ phase: 'error', code: e.code || 'ERR', message: Log.clean(e.message), need: e.need, entry: e.entry }); }).finally(() => { job = null; jobOp = ''; }); return true; };
  const remember = (zip, dir) => { try { const s = Log.settings(); const rec = [zip, ...(s.recentArchives || []).filter(x => x !== zip)].slice(0, 20); Log.setSettings({ recentArchives: rec, lastArchiveDir: dir || path.dirname(zip) }); } catch (e) { Log.warn('could not save archive list: ' + e.message); } };
  const REASONS = new Set(['restore press: no archive chosen', 'restore press: no destination chosen', 'restore press: neither archive nor destination chosen', 'restore press: refused, another operation is running', 'restore press: refused by the app']);
  const listArchives = async () => { const s = Log.settings(); const files = new Set((s.recentArchives || []).filter(x => typeof x === 'string')); const dirs = new Set([s.lastArchiveDir, ...[...files].map(x => path.dirname(x))].filter(Boolean)); for (const d of dirs) { try { for (const n of fs.readdirSync(d)) if (/\.pa\.zip$/i.test(n)) files.add(path.join(d, n)); } catch {} } const out = []; for (const p of files) { let st; try { st = fs.statSync(p); } catch { continue; } if (!st.isFile()) continue; const row = { path: p, name: path.basename(p), size: st.size, mtime: st.mtimeMs }; try { const { z, man } = await E.__readManifest(p); z.close(); row.project = man.project; row.files = man.media.length; row.bytes = man.media.reduce((a, m) => a + m.size, 0); } catch (e) { row.unreadable = true; } out.push(row); } out.sort((a, b) => b.mtime - a.mtime); return out.slice(0, 30); };
  // The page is the only thing allowed to drive the app: a token made fresh on every launch,
  // handed to the page when it is served, and a refusal for any request from another origin.
  const token = crypto.randomBytes(24).toString('hex');
  let boundPort = 0;
  const allowedOrigin = o => !o || o === 'http://127.0.0.1:' + boundPort || o === 'http://localhost:' + boundPort;
  // The app's own page is on this exact address. A page on any other name (one an attacker points at
  // this machine) is refused outright, so it cannot even read the token out of the page.
  const allowedHost = h => h === '127.0.0.1:' + boundPort || h === 'localhost:' + boundPort;
  const tokenOk = req => {
    if (req.headers['x-app-token'] === token) return true;
    try { return new URL(req.url, 'http://127.0.0.1').searchParams.get('t') === token; } catch { return false; }
  };
  const srv = http.createServer(async (req, res) => {
    try {
      const u = req.url.split('?')[0];
      if (!allowedHost(req.headers.host)) return send(res, 403, { error: 'host' });
      if (!allowedOrigin(req.headers.origin)) return send(res, 403, { error: 'origin' });
      if ((u === '/events' || u.startsWith('/api/')) && !tokenOk(req)) return send(res, 403, { error: 'token' });
      if (u === '/' ) {
        const html = fs.readFileSync(path.join(__dirname, '..', 'ui', 'index.html'), 'utf8')
          .replace('</head>', '<script>window.__APP_TOKEN=' + JSON.stringify(token) + ';</script></head>');
        res.writeHead(200, { 'content-type': 'text/html; charset=utf-8' });
        return res.end(html);
      }
      if (/^\/[A-Za-z0-9_.-]+\.(css|js|png|svg)$/.test(u)) {
        const f = path.join(__dirname, '..', 'ui', u.slice(1));
        if (fs.existsSync(f)) {
          const type = { '.css': 'text/css; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.png': 'image/png', '.svg': 'image/svg+xml' }[path.extname(f)];
          res.writeHead(200, { 'content-type': type });
          return res.end(fs.readFileSync(f));
        }
      }
      if (u === '/events') { res.writeHead(200, { 'content-type': 'text/event-stream', 'cache-control': 'no-cache' }); clients.add(res); req.on('close', () => clients.delete(res)); return; }
      if (u === '/api/pick') { const b = await body(req); return send(res, 200, { path: await pick(b.kind) }); }
      if (u === '/api/scan') { const b = await body(req); Log.info('scan started'); const ctx = { op: 'scan', stage: 'start' }; try { return send(res, 200, await E.scan(b.project, { trace: ctx })); } catch (e) { Log.error(`scan failed at ${ctx.stage}: ${e.code || ''} ${e.message}`); if (e.code !== 'ENOENT') Log.report(ctx, e); return send(res, 400, { error: e.code || Log.clean(e.message) }); } }
      if (u === '/api/archive') { const b = await body(req); Log.info('archive started: verify ' + (b.verify !== false ? 'on' : 'off') + ', level ' + (b.level || 'store')); events = []; const busy = jobOp; const started = run('archive', ctx => E.archive(b.project, b.out, { verify: b.verify !== false, level: b.level, progress: emit, trace: ctx })); if (started && b.out) remember(b.out); return send(res, 200, { started, busy: started ? '' : busy }); }
      if (u === '/api/restore') { const b = await body(req); Log.info('restore started: conflict ' + (b.onConflict || 'ask')); events = []; const busy = jobOp; const started = run('restore', ctx => E.restore(b.zip, b.dest, { onConflict: b.onConflict || 'ask', progress: emit, trace: ctx })); if (started && b.zip) remember(b.zip, path.dirname(b.zip)); return send(res, 200, { started, busy: started ? '' : busy }); }
      if (u === '/api/archives') return send(res, 200, { archives: await listArchives(), busy: jobOp });
      if (u === '/api/log') { const b = await body(req); if (REASONS.has(b.msg)) Log.warn(b.msg); return send(res, 200, { ok: true }); }
      if (u === '/api/settings') { const b = await body(req); if (b.set) Log.info('settings changed: ' + Object.keys(b.set).join(', ')); return send(res, 200, Object.assign(b.set ? Log.setSettings(b.set) : Log.settings(), { logFile: Log.logFile() })); }
      if (u === '/api/inspect') { const b = await body(req); try { const { z, man } = await (async () => { const m = await require('./engine').__readManifest(b.zip); return m; })(); z.close(); return send(res, 200, { project: man.project, files: man.media.length, missing: man.missing.length, created: man.created, bytes: man.media.reduce((a, m) => a + m.size, 0) }); } catch (e) { return send(res, 400, { error: e.code || e.message }); } }
      res.writeHead(404); res.end();
    } catch (e) { send(res, 500, { error: e.message }); }
  });
  return new Promise(r => srv.listen(opts.port || 0, '127.0.0.1', () => { boundPort = srv.address().port; r({ srv, port: boundPort, token }); }));
}
module.exports = { start };
if (require.main === module) start({ port: +process.env.PORT || 4777 }).then(s => console.log('http://127.0.0.1:' + s.port));
