// The takeover logic, tested here against fakes. The keyboard hook itself can
// only be proved on Windows; this covers every decision and every fallback.
'use strict';
const assert = require('assert');
const P = require('../src/pastepolicy');
const { createPasteHook, MAX_CONSECUTIVE } = require('../src/pastehook');

const okFolder = '/tmp';
const fsFake = { statSync: p => { if (p === okFolder) return { isDirectory: () => true }; throw new Error('ENOENT'); } };
const base = { enabled: true, processName: 'explorer.exe', elevated: false, windowClass: 'CabinetWClass', focusClass: 'DirectUIHWND', hasFiles: true, folder: okFolder };

// policy
assert.deepStrictEqual(P.shouldTakeOver(base, fsFake), { takeover: true, reason: 'ok' });
for (const [patch, reason] of [
  [{ enabled: false }, 'off'],
  [{ processName: 'chrome.exe' }, 'not-explorer'],
  [{ elevated: true }, 'elevated'],
  [{ windowClass: 'Progman' }, 'not-folder-window'],
  [{ focusClass: 'Edit' }, 'focus-in-edit'],
  [{ focusClass: 'RichEdit20W' }, 'focus-in-edit'],
  [{ hasFiles: false }, 'no-files'],
  [{ folder: '' }, 'no-folder-path'],
  [{ folder: 'relative\\dir' }, 'no-folder-path'],
  [{ folder: '/tmp/nope' }, 'no-folder-path'],
]) assert.deepStrictEqual(P.shouldTakeOver(Object.assign({}, base, patch), fsFake), { takeover: false, reason }, reason);
assert.strictEqual(P.shouldTakeOver(Object.assign({}, base, { processName: 'EXPLORER.EXE' }), fsFake).takeover, true, 'process name is case insensitive');
console.log('policy ok');

function rig(over) {
  over = over || {};
  const calls = { install: 0, uninstall: 0, ack: [], reinject: [], enabled: [], engine: [], settings: [], notices: [] };
  const nat = {
    install: () => { calls.install++; },
    uninstall: () => { calls.uninstall++; },
    setEnabled: v => calls.enabled.push(v),
    ack: id => calls.ack.push(id),
    reinject: id => calls.reinject.push(id)
  };
  const engine = over.engine || { addSources: async (f, d) => { calls.engine.push({ files: f, dest: d }); }, start: async () => { calls.engine.push({ start: true }); } };
  const store = Object.assign({ pasteHook: true }, over.settings || {});
  const hook = createPasteHook({
    log: { info() {}, warn() {}, error() {} },
    loadNative: () => { if (over.noNative) throw new Error('no build'); return nat; },
    engine,
    fs: fsFake,
    settings: () => store,
    setSetting: p => { calls.settings.push(p); Object.assign(store, p); },
    notify: (k, r) => calls.notices.push({ k, r })
  });
  return { hook, calls, store };
}

(async () => {
  // 1. a good paste runs the engine and acknowledges
  {
    const { hook, calls } = rig();
    assert.deepStrictEqual(hook.start(), { ok: true });
    assert.strictEqual(calls.install, 1);
    await hook.onTakeover({ ackId: 7, files: ['/tmp/a.txt'], folder: okFolder, processName: 'explorer.exe', windowClass: 'CabinetWClass', focusClass: 'DirectUIWin7', elevated: false });
    assert.deepStrictEqual(calls.engine[0], { files: ['/tmp/a.txt'], dest: okFolder });
    assert.deepStrictEqual(calls.engine[1], { start: true });
    assert.deepStrictEqual(calls.ack, [7]);
    assert.deepStrictEqual(calls.reinject, []);
    assert.strictEqual(hook.status().installed, true);
    console.log('takeover ok');
  }
  // 2. the engine throws: the key is handed back to Explorer
  {
    const { hook, calls } = rig({ engine: { addSources: async () => { throw new Error('disk gone'); }, start: async () => {} } });
    hook.start();
    await hook.onTakeover({ ackId: 9, files: ['/tmp/a.txt'], folder: okFolder, processName: 'explorer.exe', windowClass: 'CabinetWClass', focusClass: 'X', elevated: false });
    assert.deepStrictEqual(calls.reinject, [9]);
    assert.strictEqual(hook.status().consecutive, 1);
    console.log('engine failure reinjects');
  }
  // 3. a decision failure (virtual folder) never runs the engine
  {
    const { hook, calls } = rig();
    hook.start();
    await hook.onTakeover({ ackId: 3, files: ['/tmp/a.txt'], folder: '/tmp/nope', processName: 'explorer.exe', windowClass: 'CabinetWClass', focusClass: 'X', elevated: false });
    assert.deepStrictEqual(calls.engine, []);
    assert.deepStrictEqual(calls.reinject, [3]);
    console.log('no path reinjects');
  }
  // 4. three failures in a row disable the hook, turn the setting off, and say so once
  {
    const { hook, calls, store } = rig({ engine: { addSources: async () => { throw new Error('x'); }, start: async () => {} } });
    hook.start();
    for (let i = 0; i < MAX_CONSECUTIVE; i++) {
      await hook.onTakeover({ ackId: 10 + i, files: ['/tmp/a.txt'], folder: okFolder, processName: 'explorer.exe', windowClass: 'CabinetWClass', focusClass: 'X', elevated: false });
    }
    assert.strictEqual(calls.uninstall, 1, 'hook uninstalled');
    assert.strictEqual(store.pasteHook, false, 'setting turned off');
    assert.strictEqual(calls.notices.length, 1, 'told once');
    assert.strictEqual(hook.status().installed, false);
    console.log('dead man switch ok');
  }
  // 5. a success in between resets the count
  {
    let n = 0;
    const engine = { addSources: async () => { n++; if (n === 1) throw new Error('once'); }, start: async () => {} };
    const { hook, calls } = rig({ engine });
    hook.start();
    await hook.onTakeover({ ackId: 1, files: ['/tmp/a.txt'], folder: okFolder, processName: 'explorer.exe', windowClass: 'CabinetWClass', focusClass: 'X', elevated: false });
    await hook.onTakeover({ ackId: 2, files: ['/tmp/a.txt'], folder: okFolder, processName: 'explorer.exe', windowClass: 'CabinetWClass', focusClass: 'X', elevated: false });
    assert.strictEqual(hook.status().consecutive, 0);
    assert.strictEqual(calls.uninstall, 0);
    console.log('reset ok');
  }
  // 6. setting off: the hook is never installed
  {
    const { hook, calls } = rig({ settings: { pasteHook: false } });
    assert.deepStrictEqual(hook.start(), { ok: false, reason: 'off' });
    assert.strictEqual(calls.install, 0);
    console.log('off ok');
  }
  // 7. no native build: honest failure, app keeps Explorer's paste
  {
    const { hook, calls } = rig({ noNative: true });
    assert.deepStrictEqual(hook.start(), { ok: false, reason: 'unavailable' });
    assert.strictEqual(calls.install, 0);
    console.log('missing build ok');
  }
  // 8. switching the toggle passes through to the helper
  {
    const { hook, calls } = rig();
    hook.start();
    hook.setEnabled(false);
    hook.setEnabled(true);
    assert.deepStrictEqual(calls.enabled, [true, false, true]);
    console.log('toggle ok');
  }
  console.log('pastehook ok');
})().catch(e => { console.error(e); process.exit(1); });
