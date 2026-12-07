'use strict';
// A right-click entry for files, folders and drives. Per user (HKCU), no admin,
// no injection, no hooking, no watching: Windows simply starts this app with the
// selected paths and the app starts the job. Removing it deletes exactly the keys
// it created and nothing else.
const { execFile } = require('child_process');
const path = require('path');

const VERB = 'TeleportWithApp';
// The verb the app registered under its old name. Removing it is part of unregistering,
// because a right-click entry nobody removes is a menu item that opens nothing.
const LEGACY_VERB = 'TransferWithApp';
const ROOTS = ['*', 'Directory', 'Drive'];
const run = (args) => new Promise(res => execFile('reg.exe', args, { windowsHide: true }, (e, so, se) => res({ ok: !e, out: so, err: se })));

function exePath() {
  // In a packaged build this is Teleport.exe; in dev it is electron.exe with the app path.
  return process.execPath;
}

async function register(appName) {
  if (process.platform !== 'win32') return { ok: false, why: 'windows-only' };
  const exe = exePath();

  // The entry from the app's old name is taken away first, so the menu never carries two
  // entries for one program. A key that is not there is not an error.
  for (const root of ROOTS) await run(['delete', `HKCU\\Software\\Classes\\${root}\\shell\\${LEGACY_VERB}`, '/f']);

  const results = [];
  for (const root of ROOTS) {
    const base = `HKCU\\Software\\Classes\\${root}\\shell\\${VERB}`;
    results.push(await run(['add', base, '/ve', '/d', appName, '/f']));
    results.push(await run(['add', base, '/v', 'Icon', '/d', exe, '/f']));
    results.push(await run(['add', base, '/v', 'MultiSelectModel', '/d', 'Player', '/f']));
    // %1 quoted so a path with spaces survives; Windows appends every selected path for Player.
    results.push(await run(['add', `${base}\\command`, '/ve', '/d', `"${exe}" "%1"`, '/f']));
  }
  return { ok: results.every(r => r.ok), why: results.filter(r => !r.ok).map(r => (r.err || '').trim()).join(' | ') };
}

async function unregister() {
  if (process.platform !== 'win32') return { ok: false, why: 'windows-only' };
  const results = [];
  for (const root of ROOTS) results.push(await run(['delete', `HKCU\\Software\\Classes\\${root}\\shell\\${VERB}`, '/f']));

  // And the old name's entry, if this machine still has one.
  for (const root of ROOTS) await run(['delete', `HKCU\\Software\\Classes\\${root}\\shell\\${LEGACY_VERB}`, '/f']);

  return { ok: results.every(r => r.ok) };
}

async function isRegistered() {
  if (process.platform !== 'win32') return false;
  const r = await run(['query', `HKCU\\Software\\Classes\\*\\shell\\${VERB}`]);
  return r.ok;
}

module.exports = { register, unregister, isRegistered, VERB };
