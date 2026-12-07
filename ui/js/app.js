import { invoke, on, platform, windowActions } from './bridge.js';
import { rows, settings as readSettings, transfers } from './data.js';
import * as i18n from './i18n.js';
import { paintTransfer } from './components/card.js';

import * as home from './pages/home.js';
import * as apps from './pages/apps.js';
import * as detail from './pages/detail.js';
import * as themes from './pages/themes.js';
import * as simple from './pages/simple.js';

const rail = [
  { id: 'home', key: 'rail.home' },
  { id: 'apps', key: 'rail.apps' },
  { id: 'updates', key: 'rail.updates' },
  { id: 'themes', key: 'rail.themes' },
  { id: 'whatsnew', key: 'rail.whatsnew' },
  { id: 'settings', key: 'rail.settings' }
];

const state = { route: 'home', app: null, settings: { theme: 'dark', lang: 'en', animation: true }, rows: [] };

const view = document.getElementById('view');

function railItem(item) {
  const current = state.route === item.id ? ' aria-current="page"' : '';
  return `<button class="rail-item" data-route="${item.id}"${current}>${i18n.t(item.key, item.id)}</button>`;
}

function paintRail() {
  document.getElementById('rail').innerHTML = rail.slice(0, 4).map(railItem).join('');
  document.getElementById('rail-foot').innerHTML = rail.slice(4).map(railItem).join('');
}

function paint() {
  document.documentElement.dataset.theme = state.settings.theme;
  document.documentElement.lang = state.settings.lang;
  document.documentElement.classList.toggle('platform-mac', platform === 'mac');

  const row = state.app ? state.rows.find(r => r.id === state.app) : null;

  if (state.route === 'home') view.innerHTML = home.render(state.rows);
  else if (state.route === 'apps') view.innerHTML = apps.render(state.rows);
  else if (state.route === 'detail' && row) view.innerHTML = detail.render(row);
  else if (state.route === 'themes') view.innerHTML = themes.render(state.settings);
  else if (state.route === 'updates') view.innerHTML = simple.updates(state.rows);
  else if (state.route === 'whatsnew') view.innerHTML = simple.whatsnew(state.rows);
  else if (state.route === 'settings') view.innerHTML = simple.settings(state.settings);
  else view.innerHTML = home.render(state.rows);

  paintRail();
}

/* One place decides how a page changes: the browser morphs the two states, so a
   card that becomes a page is one continuous move instead of a cut. */
async function go(route, appId = null) {
  const next = () => {
    state.route = route;
    state.app = appId;
    history.replaceState(null, '', appId ? `#${route}/${appId}` : `#${route}`);
    paint();
  };

  if (document.startViewTransition && state.settings.animation !== false) {
    await document.startViewTransition(next).finished.catch(() => {});
  } else {
    next();
  }

  view.scrollTop = 0;
}

async function save(patch) {
  state.settings = { ...state.settings, ...patch };
  try { await invoke('settings:set', patch); } catch { /* no shell */ }
  paint();
}

document.addEventListener('click', (event) => {
  const target = event.target.closest('[data-route],[data-app],[data-open],[data-back],[data-install],[data-theme-choice],[data-accent],[data-lang],[data-action]');
  if (!target) return;

  if (target.dataset.route) return void go(target.dataset.route);
  if (target.dataset.app) return void go('detail', target.dataset.app);
  if (target.dataset.open) { event.stopPropagation(); return void go('detail', target.dataset.open); }
  if (target.dataset.install) { event.stopPropagation(); return void invoke('app:install', { id: target.dataset.install }).catch(() => {}); }
  if (target.dataset.back !== undefined) return void go('apps');
  if (target.dataset.themeChoice) return void save({ theme: target.dataset.themeChoice });
  if (target.dataset.accent) return void save({ accent: target.dataset.accent });
  if (target.dataset.lang) return void save({ lang: target.dataset.lang });
  if (target.dataset.action) {
    const action = windowActions[target.dataset.action];
    if (action) action();
  }
});

document.getElementById('search').addEventListener('input', (event) => {
  const needle = event.target.value.trim().toLowerCase();
  document.querySelectorAll('[data-app]').forEach(el => {
    el.style.display = !needle || el.dataset.app.includes(needle) ? '' : 'none';
  });
});

on('transfer:progress', (transfer) => paintTransfer(transfer.id, transfer));

(async function boot() {
  state.settings = await readSettings();
  await i18n.load(state.settings.lang);
  state.rows = await rows();

  // The shell sets the two things that are allowed to differ: the root class and the
  // title bar inset. Everything else in this UI is the same on both platforms.
  try {
    const metrics = await invoke('shell:metrics');
    document.documentElement.style.setProperty('--titlebar-inset', `${metrics.titlebarInset ?? 0}px`);
  } catch { /* no shell */ }

  // The shell can open a page directly, and a reload keeps the page he was on.
  const [route, appId] = location.hash.replace(/^#/, '').split('/');
  if (route && rail.some(item => item.id === route)) {
    state.route = route;
    state.app = appId || null;
  }

  paint();

  const running = await transfers();
  for (const transfer of running) paintTransfer(transfer.id, transfer);
})();
