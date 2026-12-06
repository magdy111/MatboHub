'use strict';
const http = require('http'), fs = require('fs'), path = require('path'), crypto = require('crypto');
const { Transfer } = require('./engine'), Log = require('./applog'), C = require('./classify');

function start(opts = {}) {
  Log.init(opts.version || require('../package.json').version);
  Log.info('app started');
  // A report that was queued while the machine was offline has waited long enough.
  Log.flush();
  const pick = opts.pick || (async () => null);
  const settings = Log.settings();
  const engine = new Transfer({
    dataDir: Log.dataDir(), log: Log, parallel: settings.parallel, verify: settings.verify,
    emit: snap => clients.forEach(c => c.write('data: ' + JSON.stringify(snap) + '\n\n'))
  });
  const clients = new Set();
  // The page is the only thing allowed to drive the app. The token is made fresh on every
  // launch and handed to the page when it is served, so a page in a browser on this machine
  // cannot call the API behind his back.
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
  const send = (res, code, o) => { res.writeHead(code, { 'content-type': 'application/json; charset=utf-8' }); res.end(JSON.stringify(o)); };
  const body = req => new Promise(r => { let b = ''; req.on('data', d => b += d); req.on('end', () => { try { r(b ? JSON.parse(b) : {}); } catch { r({}); } }); });

  const srv = http.createServer(async (req, res) => {
    try {
      const u = req.url.split('?')[0];
      if (!allowedHost(req.headers.host)) return send(res, 403, { error: 'host' });
      if (!allowedOrigin(req.headers.origin)) return send(res, 403, { error: 'origin' });
      if ((u === '/events' || u.startsWith('/api/')) && !tokenOk(req)) return send(res, 403, { error: 'token' });
      if (u === '/') {
        const html = fs.readFileSync(path.join(__dirname, '..', 'ui', 'index.html'), 'utf8')
          .replace('</head>', '<script>window.__APP_TOKEN=' + JSON.stringify(token) + ';</script></head>');
        res.writeHead(200, { 'content-type': 'text/html; charset=utf-8' });
        return res.end(html);
      }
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
      if (u === '/api/dest') { const b = await body(req); engine.setDest(b.dest); return send(res, 200, engine.snapshot()); }
      if (u === '/api/start') { await engine.start(); return send(res, 200, engine.snapshot()); }
      if (u === '/api/pause') { engine.pause(); return send(res, 200, engine.snapshot()); }
      if (u === '/api/resume') { engine.resume(); return send(res, 200, engine.snapshot()); }
      if (u === '/api/cancel') { await engine.cancel(); return send(res, 200, engine.snapshot()); }
      if (u === '/api/clear') { const ok = await engine.clear(); return send(res, 200, { ok, snapshot: engine.snapshot() }); }
      if (u === '/api/retry') { engine.retryFailed(); return send(res, 200, engine.snapshot()); }
      if (u === '/api/approve') { const b = await body(req); await engine.approve(b.id, b.action); return send(res, 200, engine.snapshot()); }
      if (u === '/api/settings') {
        const b = await body(req);
        const s = b.set ? Log.setSettings(b.set) : Log.settings();
        engine.parallel = s.parallel; engine.verify = s.verify;
        if (b.set && 'pasteHook' in b.set && opts.pasteHook) opts.pasteHook.setEnabled(!!b.set.pasteHook);
        if (b.set && 'lang' in b.set && opts.onSettings) { try { opts.onSettings(); } catch {} }
        const hookState = opts.pasteHook ? opts.pasteHook.status() : { installed: false };
        const pasteState = !s.pasteHook ? 'off' : (hookState.installed ? 'on' : 'unavailable');
        return send(res, 200, Object.assign(s, { pasteState, logFile: path.join(Log.dataDir(), 'logs', 'transfer.log'), dataDir: Log.dataDir() }));
      }
      if (u === '/api/reveal') { const b = await body(req); if (opts.reveal) opts.reveal(b.path); return send(res, 200, { ok: true }); }
      if (u === '/api/menu') { const b = await body(req); const r = opts.menu ? await opts.menu(!!b.on) : { ok: false }; return send(res, 200, r); }
      res.writeHead(404); res.end();
    } catch (e) {
      Log.error('request failed: ' + (e && e.message));
      send(res, 500, { error: Log.clean(e && e.message) });
    }
  });
  return new Promise(r => srv.listen(opts.port || 0, '127.0.0.1', () => { boundPort = srv.address().port; r({ srv, port: boundPort, engine, token }); }));
}
module.exports = { start };
if (require.main === module) start({ port: +process.env.PORT || 4778 }).then(s => console.log('http://127.0.0.1:' + s.port));
