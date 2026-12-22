import { invoke, on, notify, platform } from './bridge.js';
import { rows, facts, settings as readSettings, transfers, lastCheck } from './data.js';
import * as i18n from './i18n.js';
import { icon } from './icons.js';
import { paintTransfer } from './components/card.js';

import * as home from './pages/home.js';
import * as apps from './pages/apps.js';
import * as updates from './pages/updates.js';
import * as themes from './pages/themes.js';
import * as detail from './pages/detail.js';
import * as settings from './pages/settings.js';
import * as builder from './pages/builder.js';

const NAV = [
  { id: 'home', key: 'nav_home', icon: 'home' },
  { id: 'apps', key: 'nav_apps', icon: 'grid' },
  { id: 'updates', key: 'nav_updates', icon: 'download' },
  { id: 'themes', key: 'nav_themes', icon: 'palette' }
];

const PAGES = { home, apps, updates, themes, detail, settings, builder };

const state = {
  route: 'home',
  builder: null,
  blive: {},
  toolInstall: null,
  app: null,
  query: '',
  rows: [],
  settings: { palette: 'matbo', lang: 'en', animation: true },
  facts: [],
  checkedAt: 0,
  version: ''
};

const page = document.getElementById('page');
let revealed = 0;

/* The Builder row exists only when the shell says the machine lock is open. A locked machine
   does not draw the door at all, and the route falls back to Apps if it is reached by hand. */
function navItems() {
  return state.builder?.unlocked ? [...NAV, { id: 'builder', key: 'nav_builder', icon: 'build' }] : NAV;
}

function navRow(item, active, badge) {
  const on = item.id === active ? ' on' : '';
  const b = badge ? `<span class="badge">${badge}</span>` : '';
  return `<div class="row${on}" data-nav="${item.id}">${icon(item.icon, 15)}<span>${i18n.t(item.key)}</span>${b}</div>`;
}

function paintSidebar() {
  const active = state.route === 'detail' ? 'apps' : state.route;
  const pending = state.rows.filter(r => r.update).length;
  const badge = pending ? String(pending) : '';

  document.getElementById('sidebar').innerHTML = `
    <div class="nav">${navItems().map(n => navRow(n, active, n.id === 'updates' ? badge : '')).join('')}</div>
    <div class="side-bottom">
      ${navRow({ id: 'settings', key: 'nav_settings', icon: 'sliders' }, active)}
      <div class="side-sep"></div>
      <div class="row" data-lang="${state.settings.lang === 'ar' ? 'en' : 'ar'}">
        ${icon('globe', 15)}<span>${i18n.t('other_lang')}</span>
      </div>
    </div>`;
}

/* When the catalog was last read. The shell sends the time it checked; the words come from
   here, so the line is true and it is in the language of the page. */
function checkedLine() {
  const at = Number(state.checkedAt);
  if (!Number.isFinite(at) || at <= 0) return '';
  const minutes = Math.floor((Date.now() - at) / 60000);
  if (minutes < 1) return i18n.t('checked_now');
  if (minutes < 60) return i18n.tf('checked_minutes', { n: minutes });
  return i18n.tf('checked_hours', { n: Math.floor(minutes / 60) });
}

function paintToolbar() {
  document.getElementById('tb-left').textContent = 'MatboHub';
  document.getElementById('search-icon').innerHTML = icon('search', 13);
  document.getElementById('q').placeholder = i18n.t('search');
  document.getElementById('checked').textContent = checkedLine();
  document.getElementById('more').innerHTML = icon('ellipsis', 14);
}

/* The two "..." menus. One panel for both: the app page's opens the things that belong to that
   app, the toolbar's opens the Hub's own places. Escape closes it, a click anywhere else closes
   it, and an item that cannot do its job says why inside the panel instead of closing on nothing. */
let openMenuEl = null;

function closeMenu() {
  if (!openMenuEl) return;
  openMenuEl.remove();
  openMenuEl = null;
}

function menuItems(kind) {
  // Remove only appears for an app that is on this machine: it is the one item in this menu
  // that takes something away, and offering it over nothing would be a threat, not a menu.
  const here = state.rows.find(r => r.id === state.app)?.installed;
  return kind === 'app'
    ? [['folder', i18n.t('menu_app_folder')], ['release', i18n.t('menu_release_page')],
       ['copyrepo', i18n.t('menu_copy_repo')],
       ...(here ? [['remove', i18n.t('menu_remove')]] : [])]
    : [['logs', i18n.t('menu_logs_folder')], ['data', i18n.t('menu_data_folder')],
       ['about', i18n.t('menu_about')]];
}

function openMenu(kind, anchor) {
  closeMenu();
  const el = document.createElement('div');
  el.className = 'menu';
  el.innerHTML = menuItems(kind).map(([act, label]) =>
    `<button type="button" class="mi" data-menu-act="${act}">${label}</button>`).join('') +
    '<div class="mnote" hidden></div>';
  document.body.appendChild(el);
  const box = anchor.getBoundingClientRect();
  const left = Math.max(8, Math.min(box.right - el.offsetWidth, window.innerWidth - el.offsetWidth - 8));
  el.style.left = `${left}px`;
  el.style.top = `${box.bottom + 6}px`;
  anchor.setAttribute('aria-expanded', 'true');
  openMenuEl = el;
  el.querySelector('button')?.focus();
}

/* The shells answer with a code and the data, never with a sentence: the page is the only place
   that knows which language the person is reading. A code this page does not know is shown as
   itself, so a new one is visible instead of silent. */
function menuError(out) {
  const known = {
    not_found: i18n.t('menu_err_not_found'),
    not_web_address: i18n.t('menu_err_not_web'),
    nothing_to_copy: i18n.t('menu_err_nothing_to_copy'),
    not_permitted: i18n.t('menu_err_not_permitted')
  };
  const code = out?.code ?? '';
  const base = known[code] ?? (code || i18n.t('menu_nothing_here'));
  return out?.path ? `${base}: ${out.path}` : base;
}

function menuNote(text) {
  const note = openMenuEl?.querySelector('.mnote');
  if (!note) return;
  note.hidden = false;
  note.textContent = text;
}

async function runMenuItem(act) {
  const row = state.rows.find(r => r.id === state.app);
  try {
    if (act === 'about') {
      const out = await invoke('shell:about');
      const note = openMenuEl?.querySelector('.mnote');
      if (!note) return;
      note.hidden = false;
      note.innerHTML = [
        `${i18n.t('menu_about_version')}: <b class="ltr">${out?.version ?? ''}</b>`,
        `${i18n.t('menu_about_commit')}: <b class="ltr">${out?.commit || i18n.t('menu_about_nocommit')}</b>`,
        `${i18n.t('menu_about_log')}: <span class="ltr">${out?.logPath ?? ''}</span>`
      ].join('<br>');
      return;
    }

    if (act === 'remove') {
      openRemovePanel();
      return;
    }

    let out;
    if (act === 'folder') out = await invoke('shell:openFolder', { which: 'app', id: state.app });
    else if (act === 'logs' || act === 'data') out = await invoke('shell:openFolder', { which: act });
    else if (act === 'release') out = await invoke('shell:openUrl', { url: row?.releaseUrl ?? '' });
    else if (act === 'copyrepo') out = await invoke('shell:copy', { text: row?.repo ? `github.com/${row.repo}` : '' });

    if (!out?.ok) return void menuNote(menuError(out));
    closeMenu();
  } catch (error) {
    menuNote(error.message);
  }
}

/* Removing an app deletes files, so it is asked for in a panel that says what goes, rather than
   done on the first press of a menu item. The data folder is a separate choice, and it is only
   offered by a shell that says it can carry it out: a checkbox the shell ignores is a promise
   the page cannot keep. */
async function openRemovePanel() {
  const row = state.rows.find(r => r.id === state.app);
  const panel = document.getElementById('rpanel');
  if (!row || !panel) return;

  closeMenu();

  let canRemoveData = false;
  try {
    const info = await invoke('app:uninstall-info', { id: row.id });
    canRemoveData = info?.canRemoveData === true;
  } catch { /* a shell that does not answer does not get the choice */ }

  panel.hidden = false;
  panel.innerHTML = `
    <div class="rline"><b>${i18n.tf('remove_title', { name: row.title })}</b></div>
    <div class="rline">${i18n.t('remove_body')}</div>
    ${canRemoveData ? `<label class="rcheck"><input type="checkbox" id="rm-data" /> ${i18n.t('remove_data')}</label>` : ''}
    <div class="rfoot">
      <button type="button" class="btn ghost" data-action="remove-cancel">${i18n.t('remove_cancel')}</button>
      <button type="button" class="btn accent" data-action="remove-send">${i18n.t('remove_confirm')}</button>
    </div>`;
}

function closeRemovePanel() {
  const panel = document.getElementById('rpanel');
  if (panel) { panel.hidden = true; panel.innerHTML = ''; }
}

function paint() {
  const root = document.documentElement;
  root.dataset.palette = state.settings.palette ?? 'matbo';
  // The accent he picked is his, and it is used only while its switch is on. Off, the palette's
  // own accent is what every page already has in its stylesheet.
  if (state.settings.accentOn !== false && state.settings.accent) root.style.setProperty('--accent', state.settings.accent);
  else root.style.removeProperty('--accent');

  // The interface size he chose. Drawn here rather than by a shell, so the same number means the
  // same thing on every machine the page runs on.
  const zoom = Number(state.settings.zoom);
  if (zoom && Math.abs(zoom - 1) > 0.001) root.style.zoom = String(zoom);
  else root.style.removeProperty('zoom');

  const rtl = state.settings.lang === 'ar';
  root.lang = rtl ? 'ar' : 'en';
  root.dir = rtl ? 'rtl' : 'ltr';
  root.classList.toggle('ar', rtl);
  root.classList.toggle('platform-mac', platform === 'mac');

  paintSidebar();
  paintToolbar();

  const view = PAGES[state.route] ?? home;
  syncMotion();
  // A page that arrives while the motion is stopped lands straight away: an animation started
  // and then paused sits on its first frame, which is a page with nothing on it.
  const noMotion = document.documentElement.classList.contains('no-motion') || paused();
  // The content is wrapped so the arrival animation has something of its own to move: the
  // scroll box stays where it is and only what is inside it comes in.
  page.innerHTML = `<div class="page-inner">${view.render(state)}</div>`;
  page.scrollTop = 0;

  // The content builds up instead of being present from the first frame: the billboard, then
  // each row, then each card in turn. The order is the page's own reading order, so nothing
  // has to be numbered by hand in every page.
  // The first paint waits for the window to land, the way the approved clip does. That wait is
  // baked into each block's own delay here, once. It used to be a --boot-delay variable set a
  // moment later and then removed, and changing a delay restarts the animation: the page
  // arrived, vanished and arrived again, which is a stutter with no cause on screen.
  // The content is the intro: the billboard first, then the rows and the cards behind it. There
  // is no logo screen and no held beat before it - the page arrives and the content moves in.
  const wait = 0;
  revealed = noMotion ? 0 : reveal(page.firstElementChild, wait);
  launchDecided = true;

  // The shell takes a picture of this page for a release, and it needs to know when the page has
  // drawn rather than guess with a timer. One word, after the content is in place.
  notify('ui:painted', { route: state.route });

  // Nothing may depend on the animation running to be visible. A window that is hidden, a
  // reduced-motion setting, a machine with no compositor: the arrival simply lands.
  clearTimeout(paint.watchdog);
  paint.watchdog = setTimeout(landed, 4000);
}

/* Everything that was waiting on its arrival is simply there. */
function landed() {
  for (const el of document.querySelectorAll('#page .reveal')) {
    el.style.removeProperty('--d');
    el.classList.add('reveal-done');
  }
}

/* Numbers what arrives, in the order it is read: each block, and each card inside a row.
   The first block is the page's billboard: it comes in on its own, and the rows and cards
   follow once it has landed, the way the approved clip does it. */
function reveal(root, wait = 0) {
  if (!root) return 0;
  const css = getComputedStyle(document.documentElement);
  const hero = parseFloat(css.getPropertyValue('--motion-hero')) || 400;
  const stagger = parseFloat(css.getPropertyValue('--motion-stagger')) || 110;
  let i = 0;
  const step = (el) => {
    if (!el.classList) return;
    const delay = wait + (i === 0 ? 0 : hero + (i - 1) * stagger);
    el.classList.add('reveal');
    el.style.setProperty('--d', `${delay}ms`);
    i++;
  };

  for (const child of root.children) {
    if (child.classList.contains('grid2')) {
      for (const card of child.children) step(card);
    } else {
      step(child);
    }
  }
  return i;
}

/* Whether the page moves at all. The switch in Settings used to skip only the launch and the
   reveals, so "off" still animated every page change, every view transition and every hover.
   One class decides it now, and both shells get it: a release render can still force it off
   from the URL, which is what a picture needs. */
let motionForced = false;
let launchDecided = false;

/* Whether the shell has stopped the Hub's motion, and why. Read from the system by the shell. */
function paused() {
  return state.motionPaused === true;
}

function syncMotion() {
  document.documentElement.classList.toggle('no-motion', motionForced || state.settings.animation === false);
}

/* A repaint that the browser is allowed to animate: the card art travels into the page,
   the rest crossfades. A picture taken for a release asks for no motion, and then this is
   just the repaint. */
function transition(run) {
  syncMotion();
  const root = document.documentElement;
  if (root.classList.contains('no-motion') || typeof document.startViewTransition !== 'function') {
    run();
    return;
  }
  document.startViewTransition(run);
}

async function loadBuilder() {
  try { state.builder = await invoke('builder:state'); }
  catch { state.builder = null; }
  paint();
}

function go(route, appId = null) {
  if (route === 'builder') { state.route = route; history.replaceState(null, '', '#builder'); void loadBuilder(); return; }
  state.route = route;
  state.app = appId;
  history.replaceState(null, '', appId ? `#${route}/${appId}` : `#${route}`);
  transition(paint);
}

async function save(patch) {
  state.settings = { ...state.settings, ...patch };
  try { await invoke('settings:set', patch); } catch { /* no shell */ }
  // A palette or a language changes the whole page, so the change is a crossfade rather
  // than a flash of the new colours.
  transition(paint);
}

document.addEventListener('click', async (event) => {
  const target = event.target.closest(
    '[data-nav],[data-app],[data-open],[data-launch],[data-t-cancel],[data-install],[data-palette-choice],[data-accent-choice],[data-lang],[data-action],[data-hero],[data-menu],[data-menu-act],[data-zoom],[data-b-add],[data-b-build],[data-b-cancel],[data-b-log],[data-b-tools]');
  if (!target) return;

  if (target.dataset.menu) {
    event.stopPropagation();
    return void openMenu(target.dataset.menu, target);
  }
  if (target.dataset.menuAct) {
    event.stopPropagation();
    return void runMenuItem(target.dataset.menuAct);
  }

  if (target.dataset.hero !== undefined) {
    home.setHero(state, target.dataset.hero);
    return void transition(paint);
  }
  if (target.dataset.paletteChoice) return void save({ palette: target.dataset.paletteChoice });
  // Picking a colour is a request to see it: the switch comes on with the pick.
  if (target.dataset.accentChoice) return void save({ accent: target.dataset.accentChoice, accentOn: true });
  if (target.dataset.zoom) return void save({ zoom: Number(target.dataset.zoom) });
  if (target.dataset.lang) {
    await i18n.load(target.dataset.lang);
    return void save({ lang: target.dataset.lang });
  }
  if (target.dataset.install) {
    event.stopPropagation();
    const id = target.dataset.install;
    if (state.installing === id) return;          // a second press while the first is running
    state.installing = id;
    paint();
    try { await invoke('app:install', { id }); }
    catch (error) {
      note(error.message);
      state.installing = null;
      paint();
    }
    return;
  }
  if (target.dataset.open) {
    event.stopPropagation();
    return void go('detail', target.dataset.open);
  }
  if (target.dataset.tCancel) {
    // A transfer the person started can be stopped. The shell answers false when there is
    // nothing left to stop, which is not a failure worth a message.
    event.stopPropagation();
    try { await invoke('transfer:cancel', { id: target.dataset.tCancel }); }
    catch (error) { note(error.message); }
    return;
  }
  if (target.dataset.launch) {
    // Open on an app's own page starts the app. It used to carry data-open, which meant "go to
    // this app's page", so the button redrew the page it was already on and nothing started.
    event.stopPropagation();
    try { await invoke('app:open', { id: target.dataset.launch }); }
    catch (error) { note(error.message); }
    return;
  }
  if (target.dataset.bAdd) {
    // The page cannot open a picker, so the shell does: it answers with the path, and the page
    // sends that straight back. Nothing is added without a path coming back.
    const kind = target.dataset.bAdd;
    try {
      const picked = await invoke('builder:choose', { kind });
      if (!picked?.path) return;
      await invoke('builder:add', { kind, path: picked.path });
      await loadBuilder();
    } catch (error) { note(error.message); }
    return;
  }
  if (target.dataset.bBuild) {
    try { await invoke('builder:build', { id: target.dataset.bBuild }); } catch (error) { note(error.message); }
    return;
  }
  if (target.dataset.bCancel) {
    try { await invoke('builder:cancel', { id: target.dataset.bCancel }); } catch (error) { note(error.message); }
    return;
  }
  if (target.dataset.bRemove) {
    // Forgets the project in the Builder list. The folder and its files are untouched, so
    // adding the folder again brings it back with its last build intact.
    try {
      await invoke('builder:remove', { id: target.dataset.bRemove });
      await loadBuilder();
    } catch (error) { note(error.message); }
    return;
  }
  if (target.dataset.bLog) {
    try { await invoke('builder:openLog', { id: target.dataset.bLog }); } catch (error) { note(error.message); }
    return;
  }
  if (target.dataset.bTools !== undefined) {
    try { await invoke('builder:installTools'); } catch (error) { note(error.message); }
    return;
  }
  if (target.dataset.nav) return void go(target.dataset.nav);
  if (target.dataset.app) return void go('detail', target.dataset.app);
  if (target.dataset.action === 'check') {
    note(i18n.t('checking'));
    try { await invoke('catalog:refresh'); } catch { /* no shell */ }
    return;
  }
  if (target.dataset.action === 'rollback') {
    const id = state.app;
    if (!id) return;
    try {
      const out = await invoke('app:rollback', { id });
      state.rows = await rows();
      state.checkedAt = lastCheck;
      note(out?.message || i18n.t('rolled_back'));
      paint();
    } catch (error) { note(error.message); }
    return;
  }
  if (target.dataset.action === 'remove-cancel') {
    closeRemovePanel();
    return;
  }
  if (target.dataset.action === 'remove-send') {
    const id = state.app;
    if (!id) return;
    const removeData = Boolean(document.getElementById('rm-data')?.checked);
    try {
      const out = await invoke('app:uninstall', { id, removeData });
      if (out && out.ok === false) {
        // The shell refused, and its sentence is the one to show: it knows why.
        const panel = document.getElementById('rpanel');
        if (panel) panel.innerHTML = `<div class="rline">${out.message ?? i18n.t('menu_nothing_here')}</div>
          <div class="rfoot"><button type="button" class="btn ghost" data-action="remove-cancel">${i18n.t('back')}</button></div>`;
        return;
      }
      closeRemovePanel();
      state.rows = await rows();
      state.checkedAt = lastCheck;
      note(i18n.t('removed_ok'));
      transition(() => go('apps'));
    } catch (error) {
      const panel = document.getElementById('rpanel');
      if (panel) panel.innerHTML = `<div class="rline">${error.message}</div>
        <div class="rfoot"><button type="button" class="btn ghost" data-action="remove-cancel">${i18n.t('back')}</button></div>`;
    }
    return;
  }
  if (target.dataset.action === 'toggle-animation') {
    return void save({ animation: state.settings.animation === false });
  }
  if (target.dataset.action === 'toggle-report') {
    return void save({ autoReport: state.settings.autoReport === false });
  }
  if (target.dataset.action === 'toggle-accent') {
    return void save({ accentOn: state.settings.accentOn === false });
  }
  if (target.dataset.action === 'report') {
    // Nothing is sent until the person has seen what is inside: the report is built, listed
    // here, and only then is there a button that sends it.
    const panel = document.getElementById('rpanel');
    if (!panel) return;
    panel.hidden = false;
    panel.innerHTML = `<div class="rline">${i18n.t('report_note')}</div>`;
    try {
      const preview = await invoke('report:preview');
      const lines = (preview?.included ?? []).map(l => `<li>${l}</li>`).join('');
      panel.innerHTML = `
        <div class="rlist"><ul>${lines}</ul></div>
        <div class="rfoot">
          <span class="rmeta">${(preview?.characters ?? 0).toLocaleString()} ${i18n.t('report_chars')}</span>
          <button type="button" class="btn ghost" data-action="report-cancel">${i18n.t('back')}</button>
          <button type="button" class="btn accent" data-action="report-send">${icon('arrowUpRight', 12)} ${i18n.t('send_report')}</button>
        </div>`;
    } catch (error) {
      // The preview is built by the shell; when it cannot be built the panel says what happened
      // rather than sitting on "reading the log" forever.
      panel.innerHTML = `<div class="rline">${i18n.t('report_preview_failed')}</div>
        <div class="rline">${error.message}</div>
        <div class="rfoot"><button type="button" class="btn ghost" data-action="report-cancel">${i18n.t('back')}</button></div>`;
    }
    return;
  }
  if (target.dataset.action === 'report-cancel') {
    const panel = document.getElementById('rpanel');
    if (panel) { panel.hidden = true; panel.innerHTML = ''; }
    return;
  }
  if (target.dataset.action === 'report-send') {
    const panel = document.getElementById('rpanel');
    try {
      const answer = await invoke('report:send');
      note(answer?.ok
        ? `${i18n.t('report_sent')}${answer.number ? ' #' + answer.number : ''}`
        : `${i18n.t('report_failed')}${answer?.message ? ': ' + answer.message : ''}`);
    } catch (error) {
      note(error.message);
    }
    if (panel) { panel.hidden = true; panel.innerHTML = ''; }
    return;
  }
  if (target.dataset.action === 'update-all') {
    // One at a time: two installs at once would fight over the same pointer.
    for (const row of state.rows.filter(r => r.update && r.canInstall !== false)) {
      try { await invoke('app:install', { id: row.id }); }
      catch (error) { note(error.message); break; }
    }
    return;
  }
});

/* One line, said once, for something that did not work. */
function note(text) {
  let el = document.querySelector('.toast');
  if (!el) {
    el = document.createElement('div');
    el.className = 'toast';
    document.body.append(el);
  }
  el.textContent = text;
  el.classList.add('on');
  clearTimeout(note.timer);
  note.timer = setTimeout(() => el.classList.remove('on'), 4200);
}

// A menu closes on Escape and on a click anywhere that is not the menu or its own control.
document.addEventListener('keydown', (event) => {
  if (event.key === 'Escape') closeMenu();

  // Ctrl+F (Cmd+F on the Mac) puts the caret in the search box, which is what the key means in
  // every other app. The Hub has no page-level find, so the box is the find.
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'f') {
    event.preventDefault();
    const box = document.getElementById('q');
    if (box) {
      box.focus();
      box.select();
    }
  }
});
document.addEventListener('click', (event) => {
  if (!openMenuEl) return;
  if (event.target.closest('.menu') || event.target.closest('[data-menu]')) return;
  closeMenu();
});

/* Typing searches at once, on the page the person is on: Home shows the results in place of
   the billboard, Apps narrows its own lists. Nothing navigates, so the caret stays in the box. */
document.getElementById('q').addEventListener('input', (event) => {
  state.query = event.target.value.trim();
  if (state.route !== 'home' && state.route !== 'apps') state.route = 'home';
  paint();
});

on('transfer:progress', (transfer) => paintTransfer(transfer.id, transfer));

// The shell answers a check or a finished install with the rows it now believes, so the page
// is redrawn from that rather than from a guess about what changed.
on('catalog:rows', (data) => {
  if (!Array.isArray(data?.rows) || !data.rows.length) return;
  state.rows = data.rows;
  if (Number.isFinite(Number(data?.checkedAt))) state.checkedAt = Number(data.checkedAt);
  paint();
});

/* Where an install landed. The Mac installs into ~/Applications when /Applications is not
   writable, and a person who then looks in Launchpad finds nothing. The shell says the folder
   it used; the page says it back, and says nothing when it is the usual one. */
/* The shell reads the system - the session locked, the window in the tray, another app
   fullscreen in front, the machine on its battery - and says when the Hub's motion should stop.
   Nothing here decides any of that, and nothing about the page's layout changes: the class stops
   what is running and keeps anything new from starting, and taking it off brings the motion back
   the moment the state changes. */
on('motion.state', (data) => {
  state.motionPaused = !!data?.paused;
  state.motionReason = typeof data?.reason === 'string' ? data.reason : '';
  document.documentElement.classList.toggle('motion-paused', state.motionPaused);
});

on('install.done', (data) => {
  const raw = [data?.path, data?.folder, data?.installedInto, data?.location]
    .find((value) => typeof value === 'string' && value.trim());
  if (!raw) return;
  const folder = raw.trim().replace(/\/+$/, '').replace(/\/[^/]+\.app$/i, '');
  if (!folder || folder === '/Applications') return;
  const name = state.rows.find((row) => row.id === data.id)?.title ?? data.id ?? '';
  note(i18n.tf('toast_installed_folder', { name, folder }).trim());
});

/* What went wrong, in this language. The shell answers with a code and the page owns the words.
   A code this page has no line for is shown as it is: a new failure is visible the day it
   exists instead of arriving as English prose or as nothing at all. */
function reason(data) {
  const code = typeof data?.code === 'string' ? data.code : '';
  if (code && i18n.has(`err_${code}`)) return i18n.t(`err_${code}`);
  if (code) return code;
  return data?.message ?? '';
}

/* The Builder reports its work as it happens. The page keeps the live part in state.blive and
   repaints on a step or a count; a log line is written straight into its own box so a build that
   prints quickly does not repaint the page once per line. */
function blive(id) {
  return state.blive[id] ?? (state.blive[id] = { steps: {}, lines: [] });
}

on('builder:step', (data) => {
  if (!data?.id) return;
  blive(data.id).steps[data.step] = data.state;
  if (state.route === 'builder') paint();
});

on('builder:counts', (data) => {
  if (!data?.id) return;
  blive(data.id).counts = { warnings: data.warnings ?? 0, errors: data.errors ?? 0 };
  if (state.route === 'builder') paint();
});

on('builder:install', (data) => {
  // No id: the shell is bringing in the build tools rather than building a project, so the line
  // belongs under the header where the missing-toolchain sentence is.
  if (!data?.id) {
    state.toolInstall = { stage: data?.stage ?? '' };
    if (state.route === 'builder') paint();
    return;
  }
  blive(data.id).install = { percent: data.percent ?? 0, stage: data.stage ?? '', stageCode: data.stageCode ?? '' };
  if (state.route === 'builder') paint();
});

on('builder:line', (data) => {
  if (!data?.id) return;
  const live = blive(data.id);
  live.lines.push(`${data.time ?? ''} ${data.text ?? ''}`.trim());
  const box = document.getElementById('blog');
  if (box && box.dataset.id === data.id) {
    box.textContent = live.lines.join('\n');
    box.scrollTop = box.scrollHeight;
  }
});

on('builder:done', async (data) => {
  if (!data?.id) {
    // The build-tools install finished: re-read the state so the line either becomes a version
    // or the button comes back.
    state.toolInstall = null;
    await loadBuilder();
    return;
  }
  state.blive[data.id] = { steps: {}, lines: state.blive[data.id]?.lines ?? [] };
  if (data.message) note(data.message);
  try { state.builder = await invoke('builder:state'); } catch { /* the row keeps its last state */ }
  // A build that registered an app changes the catalog too, so the list is read again rather
  // than left showing the apps that existed before the build.
  if (data.ok) { try { state.rows = await rows(); state.checkedAt = lastCheck; } catch { /* the old list stands */ } }
  if (state.route === 'builder') paint();
});

on('update:started', (data) => {
  const row = state.rows.find(r => r.id === data?.id);
  note(i18n.tf('toast_installing', { name: row?.title ?? data?.id ?? '', version: data?.version ?? '' }).trim());
});

on('update:result', (data) => {
  state.installing = null;
  if (data?.ok) note(i18n.t('installed_ok'));
  else if (data?.cancelled) note(i18n.t('cancelled'));
  else note(i18n.tf('toast_failed', { what: i18n.t('install_failed'), why: reason(data) }));
  paint();   // a failure has to hand the card back, or it sits on "Installing" with a dead bar
});

(async function boot() {
  state.settings = await readSettings();

  // A preview can ask for a language or a palette in the URL, which is how a render of the
  // Arabic page or the light palette is taken without a shell to change the setting.
  const asked = new URLSearchParams(location.search);
  if (asked.get('motion') === 'off') motionForced = true;
  syncMotion();
  if (asked.get('lang')) state.settings.lang = asked.get('lang');
  if (asked.get('palette')) state.settings.palette = asked.get('palette');

  await i18n.load(state.settings.lang);
  state.rows = await rows();
  state.checkedAt = lastCheck;

  // The app page prints what machine the app runs on, from the same reader the report uses.
  state.facts = await facts();

  // A shell that answers with the lock open gets the Builder row; one that does not answer, or
  // answers locked, does not. Nothing else in the page decides this.
  try { state.builder = await invoke('builder:state'); } catch { /* no Builder on this shell yet */ }

  try {
    const metrics = await invoke('shell:metrics');
    state.version = metrics.version ?? '';
    document.documentElement.style.setProperty('--titlebar-inset', `${metrics.titlebarInset ?? 0}px`);
  } catch { /* no shell */ }

  const [route, appId] = location.hash.replace(/^#/, '').split('/');
  if (route && PAGES[route]) {
    state.route = route;
    state.app = appId || null;
  }

  paint();

  // The launch: the window arrives the way the approved walkthrough opens, and is handed over
  // to the page once it has settled so nothing stays held back behind a later repaint.
  // The window itself does not arrive: no scale, no fade of the whole shell, and no logo screen
  // before the content. The intro is the content's own motion, in paint().

  for (const transfer of await transfers()) paintTransfer(transfer.id, transfer);
})();
