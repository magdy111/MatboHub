/*
  The only file that knows which platform it is running on.

  Contract: hub.bridge.v1 (declared in manifest.json). A shell that does not carry
  this version refuses to load the UI, so a half-working pair never runs.

  Everything above this file talks to `hub` and nothing else: pages ask for data,
  subscribe to events and call window actions, and none of them ever asks whether
  it is on the Mac or on Windows.
*/

export const BRIDGE = 'hub.bridge.v1';

const isMac = document.documentElement.classList.contains('platform-mac');
const native = isMac ? window.webkit?.messageHandlers?.hub : window.chrome?.webview;

const pending = new Map();
const listeners = new Map();
let nextId = 1;

function send(message) {
  if (isMac) native?.postMessage(message);
  else native?.postMessage(message);
}

if (native) {
  const receive = (raw) => {
    const message = typeof raw === 'string' ? JSON.parse(raw) : raw?.data ?? raw;
    if (!message) return;

    if (message.id && pending.has(message.id)) {
      const { resolve, reject } = pending.get(message.id);
      pending.delete(message.id);
      if (message.error) reject(new Error(message.error));
      else resolve(message.result);
      return;
    }

    if (message.event) {
      for (const handler of listeners.get(message.event) ?? []) handler(message.data);
    }
  };

  if (isMac) window.hubReceive = receive;
  else window.chrome.webview.addEventListener('message', receive);
}

/** Calls the engine. Resolves with the shell's answer, or rejects with its error. */
export function invoke(method, args = {}) {
  if (!native) return Promise.reject(new Error('no shell'));
  const id = nextId++;
  return new Promise((resolve, reject) => {
    pending.set(id, { resolve, reject });
    send({ id, method, args });
  });
}

/** Says something to the shell without asking for an answer: no id, no reply. */
export function notify(event, data = {}) {
  if (!native) return;
  send({ event, data });
}

/** Subscribes to something the engine reports: transfer progress, update state, settings. */
export function on(event, handler) {
  const set = listeners.get(event) ?? new Set();
  set.add(handler);
  listeners.set(event, set);
  return () => set.delete(handler);
}

/** The window actions the frame offers. The Mac's traffic lights call the same three. */
export const windowActions = {
  minimise: () => invoke('window:minimise'),
  toggleMaximise: () => invoke('window:maximise'),
  close: () => invoke('window:close')
};

/** Which platform this is, for the one root class the shell also sets. */
export const platform = isMac ? 'mac' : 'windows';
