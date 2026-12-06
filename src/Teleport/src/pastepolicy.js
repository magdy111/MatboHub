// The takeover policy, in one place and pure, so it can be tested without Windows.
// The native helper mirrors these checks; this copy is the contract.
'use strict';

const path = require('path'), fs = require('fs');

// Explorer's own top level window classes. Anything else is not a folder window.
const WINDOW_CLASSES = new Set(['CabinetWClass', 'ExploreWClass']);
// Focus classes that mean the caret is in a text field: address bar, search box,
// rename box. Taking over there would be wrong, so Explorer keeps those pastes.
const EDIT_CLASSES = new Set(['Edit', 'RichEdit', 'RichEdit20W', 'RichEdit50W', 'EditBox', 'SearchEditBox']);

function isEditFocus(cls) { return !!cls && EDIT_CLASSES.has(cls); }

function folderOk(p, fsLike) {
  fsLike = fsLike || fs;
  if (!p || typeof p !== 'string') return false;
  if (!path.isAbsolute(p)) return false;
  try { return fsLike.statSync(p).isDirectory(); } catch { return false; }
}

// i: {enabled, processName, elevated, windowClass, focusClass, hasFiles, folder}
function shouldTakeOver(i, fsLike) {
  if (!i || i.enabled !== true) return { takeover: false, reason: 'off' };
  if (String(i.processName || '').toLowerCase() !== 'explorer.exe') return { takeover: false, reason: 'not-explorer' };
  if (i.elevated) return { takeover: false, reason: 'elevated' };
  if (!WINDOW_CLASSES.has(i.windowClass || '')) return { takeover: false, reason: 'not-folder-window' };
  if (isEditFocus(i.focusClass)) return { takeover: false, reason: 'focus-in-edit' };
  if (!i.hasFiles) return { takeover: false, reason: 'no-files' };
  if (!folderOk(i.folder, fsLike)) return { takeover: false, reason: 'no-folder-path' };
  return { takeover: true, reason: 'ok' };
}

module.exports = { shouldTakeOver, folderOk, isEditFocus, WINDOW_CLASSES, EDIT_CLASSES };
