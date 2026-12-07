'use strict';
const http = require('http'), fs = require('fs'), path = require('path');
const { Transfer } = require('./engine'), Log = require('./applog'), C = require('./classify');

function start(opts = {}) {
  Log.init(opts.version || require('../package.json').version);
  Log.info('app started');
  const pick = opts.pick || (async () => null);
  const settings = Log.settings();
  const engine = new Transfer({
    dataDir: Log.dataDir(), log: Log, parallel: settings.parallel, verify: settings.verify,
    emit: snap => clients.forEach(c => c.write('data: ' + JSON.stringify(snap) + '\n\n'))
  });
  const clients = new Set();
  const send = (res, code, o) => { res.writeHead(code, { 'content-type': 'application/json; charset=utf-8' }); res.end(JSON.stringify(o)); };
  const body = req => new Promise(r => { let b = ''; req.on('data', d => b += d); req.on('end', () => { try { r(b ? JSON.parse(b) : {}); } catch { r({}); } }); });

  const srv = http.createServer(async (req, res) => {
    try {
      const u = req.url.split('?')[0];
      if (u === '/') { res.writeHead(200, { 'content-type': 'text/html; charset=utf-8' }); return res.end(fs.readFileSync(path.join(__dirname, '..', 'ui', 'index.html'))); }
      if (u.startsWith('/assets/')) {
        const rel = u.slice('/assets/'.length).replace(/\.\./g, '');
        const file = path.join(__dirname, '..', 'assets', rel);
        const ext = path.extname(file).toLowerCase();
        const types = { '.woff2': 'font/woff2', '.css': 'text/css; charset=utf-8', '.png': 'image/png', '.ico': 'image/x-icon', '.svg': 'image/svg+xml' };
        try {
          const buf = fs.readFileSync(file);
          res.writeHead(200, { 'content-type': types[ext] || 'application/octet-stream', 'cache-control': 'max-age=86400' });
          return res.end(buf);
        } catch { res.writeHead(404); return res.end(); }
      }
      if (u === '/events') {
        res.writeHead(200, { 'content-type': 'text/event-stream', 'cache-control': 'no-cache', connection: 'keep-alive' });
        clients.add(res); res.write('data: ' + JSON.stringify(engine.snapshot()) + '\n\n');
        req.on('close', () => clients.delete(res)); return;
      }
      if (u === '/api/pick') { const b = await body(req); return send(res, 200, { path: await pick(b.kind) }); }
      if (u === '/api/add') {
        const b = await body(req);
        const s = Log.settings();
        engine.parallel = s.parallel; engine.verify = s.verify;
        const id = await engine.addSources(b.paths || [], b.dest || '');
        Log.info(`add: ${(b.paths || []).length} source(s)`);
        return send(res, 200, { id, snapshot: engine.snapshot() });
      }
      // Every press is written down as it arrives, before the work it asks for starts: a log
      // that only has the engine's side cannot say what the person asked for.
      if (u === '/api/dest') { const b = await body(req); Log.info('destination chosen'); engine.setDest(b.dest); return send(res, 200, engine.snapshot()); }
      if (u === '/api/start') { Log.info('start pressed'); await engine.start(); return send(res, 200, engine.snapshot()); }
      if (u === '/api/pause') { Log.info('pause pressed'); engine.pause(); return send(res, 200, engine.snapshot()); }
      if (u === '/api/resume') { Log.info('resume pressed'); engine.resume(); return send(res, 200, engine.snapshot()); }
      if (u === '/api/cancel') { Log.info('cancel pressed'); await engine.cancel(); return send(res, 200, engine.snapshot()); }
      if (u === '/api/clear') { Log.info('new job pressed'); const ok = await engine.clear(); return send(res, 200, { ok, snapshot: engine.snapshot() }); }
      if (u === '/api/retry') { Log.info('retry failed pressed'); engine.retryFailed(); return send(res, 200, engine.snapshot()); }
      if (u === '/api/approve') { const b = await body(req); Log.info('decision: ' + String(b.action || 'none')); await engine.approve(b.id, b.action); return send(res, 200, engine.snapshot()); }
      if (u === '/api/settings') {
        const b = await body(req);
        const s = b.set ? Log.setSettings(b.set) : Log.settings();
        engine.parallel = s.parallel; engine.verify = s.verify;
        if (b.set && 'pasteHook' in b.set && opts.pasteHook) opts.pasteHook.setEnabled(!!b.set.pasteHook);
        if (b.set) Log.info('settings changed: ' + Object.keys(b.set).join(', '));
        if (b.set && 'lang' in b.set && opts.onSettings) { try { opts.onSettings(); } catch {} }
        const hookState = opts.pasteHook ? opts.pasteHook.status() : { installed: false };
        const pasteState = !s.pasteHook ? 'off' : (hookState.installed ? 'on' : 'unavailable');
        return send(res, 200, Object.assign(s, { pasteState, logFile: Log.logFile(), dataDir: Log.dataDir() }));
      }
      if (u === '/api/reveal') { const b = await body(req); if (opts.reveal) opts.reveal(b.path); return send(res, 200, { ok: true }); }
      if (u === '/api/menu') { const b = await body(req); const r = opts.menu ? await opts.menu(!!b.on) : { ok: false }; return send(res, 200, r); }
      res.writeHead(404); res.end();
    } catch (e) {
      Log.error('request failed: ' + (e && e.message));
      send(res, 500, { error: Log.clean(e && e.message) });
    }
  });
  return new Promise(r => srv.listen(opts.port || 0, '127.0.0.1', () => r({ srv, port: srv.address().port, engine })));
}
module.exports = { start };
if (require.main === module) start({ port: +process.env.PORT || 4778 }).then(s => console.log('http://127.0.0.1:' + s.port));
