// The local API must refuse anything that is not the app's own page.
// Run: node /downloads/tests/server-token.js
const path = require('path'), os = require('os'), fs = require('fs');
const ROOT = process.env.SRV_ROOT || require('path').join(__dirname, '..', '..');
const out = [];
const ok = (n, c, extra = '') => { const line = `${c ? 'PASS' : 'FAIL'}  ${n}${extra ? '  [' + extra + ']' : ''}`; out.push(line); console.log(line); };
const home = fs.mkdtempSync(path.join(os.tmpdir(), 'srv-home-'));
process.env.LOCALAPPDATA = home; process.env.HOME = home;

async function check(name, start, apiPath, body) {
  const s = await start({ pick: async () => null });
  const base = 'http://127.0.0.1:' + s.port;
  const page = await (await fetch(base + '/')).text();
  const m = page.match(/window\.__APP_TOKEN=("([0-9a-f]{32,})")/);
  ok(`${name}: the page is served with a token`, !!m, m ? 'yes' : 'no token in the page');
  const token = m ? JSON.parse(m[1]) : 'none';

  const noToken = await fetch(base + apiPath, { method: 'POST', body: JSON.stringify(body || {}) });
  ok(`${name}: an API call with no token is refused`, noToken.status === 403, String(noToken.status));

  const foreign = await fetch(base + apiPath, { method: 'POST', headers: { 'x-app-token': token, origin: 'http://evil.example' }, body: JSON.stringify(body || {}) });
  ok(`${name}: a call from a foreign origin is refused even with a token`, foreign.status === 403, String(foreign.status));

  const events = await fetch(base + '/events');
  ok(`${name}: the event stream needs the token`, events.status === 403, String(events.status));
  try { await events.body?.cancel(); } catch { /* nothing to cancel */ }

  const good = await fetch(base + apiPath, { method: 'POST', headers: { 'x-app-token': token }, body: JSON.stringify(body || {}) });
  ok(`${name}: the page's own call still works`, good.status === 200, String(good.status));

  const wrong = await fetch(base + apiPath, { method: 'POST', headers: { 'x-app-token': 'not-the-token' }, body: JSON.stringify(body || {}) });
  ok(`${name}: a wrong token is refused`, wrong.status === 403, String(wrong.status));

  s.srv.close();
}

(async () => {
  await check('transfer', require(ROOT + '/Transfer/src/server').start, '/api/pause', {});
  await check('archiver', require(ROOT + '/ProjectArchiver/src/server').start, '/api/settings', {});
  console.log(out.join('\n'));
  const bad = out.filter(l => l.startsWith('FAIL')).length;
  console.log(`\n${out.length - bad}/${out.length} passed`);
  process.exit(bad ? 1 : 0);
})().catch(e => { console.error('the test itself failed:', e); process.exit(2); });
