// JS side of the Ctrl+V takeover. The native helper decides and swallows; this
// side runs the transfer and acknowledges, and it is the only side that can
// disable the hook. Every failure path re-injects a real paste.
'use strict';

const P = require('./pastepolicy');
const MAX_CONSECUTIVE = 3;

function createPasteHook(o) {
  const log = o.log || { info() {}, warn() {}, error() {} };
  const loadNative = o.loadNative || (() => require('../native/winpaste'));
  const setSetting = o.setSetting || (() => {});
  const notify = o.notify || (() => {});
  const settings = o.settings || (() => ({}));
  const fsLike = o.fs || undefined;
  let nat = null, installed = false, consecutive = 0, total = 0, lastReason = '';

  function fail(reason, ackId) {
    consecutive++; total++; lastReason = reason;
    log.warn('paste hook: ' + reason);
    try { if (nat && ackId) nat.reinject(ackId); } catch (e) { log.warn('paste hook: reinject failed: ' + (e && e.message)); }
    if (consecutive >= MAX_CONSECUTIVE) disable(reason);
  }

  function disable(reason) {
    try { if (nat) nat.uninstall(); } catch {}
    installed = false;
    setSetting({ pasteHook: false });
    log.warn('paste hook off after ' + consecutive + ' failures in a row: ' + reason);
    notify('pasteHookOff', reason);
  }

  async function onTakeover(ev) {
    // Without an id there is nothing to acknowledge, so the native side's watchdog pastes
    // with Windows 1.5 seconds later and the same files are copied twice. Leave that
    // takeover to Windows instead of starting a second copy.
    if (!ev || !ev.ackId) { log.warn('paste hook: a takeover arrived with no id; leaving the paste to Windows'); return; }
    const i = {
      enabled: true, processName: ev.processName, elevated: !!ev.elevated,
      windowClass: ev.windowClass, focusClass: ev.focusClass,
      hasFiles: (ev.files || []).length > 0, folder: ev.folder
    };
    const d = P.shouldTakeOver(i, fsLike);
    if (!d.takeover) return fail(d.reason, ev.ackId);
    try {
      await o.engine.addSources(ev.files, ev.folder);
      await o.engine.start();
      if (nat && ev.ackId) nat.ack(ev.ackId);
      consecutive = 0; total++;
      log.info('paste hook: ' + ev.files.length + ' item(s) into ' + ev.folder);
    } catch (e) {
      log.warn('paste hook: engine failed: ' + (e && e.message));
      fail('engine-failed', ev.ackId);
    }
  }

  function start() {
    if (!settings().pasteHook) return { ok: false, reason: 'off' };
    if (installed) return { ok: true };
    try { nat = loadNative(); } catch (e) { log.warn('paste hook unavailable: ' + (e && e.message)); return { ok: false, reason: 'unavailable' }; }
    try { nat.install(onTakeover); nat.setEnabled(true); installed = true; log.info('paste hook on'); return { ok: true }; }
    catch (e) { installed = false; log.warn('paste hook install failed: ' + (e && e.message)); return { ok: false, reason: 'install-failed' }; }
  }

  function setEnabled(on) {
    if (!on) { try { if (nat) nat.setEnabled(false); } catch {} return; }
    if (!installed) { start(); return; }
    try { nat.setEnabled(true); } catch {}
  }

  return { start, setEnabled, onTakeover, disable, status: () => ({ installed, consecutive, total, lastReason }) };
}

module.exports = { createPasteHook, MAX_CONSECUTIVE };
