import { t, both } from '../i18n.js';
import { icon } from '../icons.js';
import { grid } from '../components/card.js';
import { matches } from '../data.js';

/* The billboard shows one app at a time and both its arrows and its dots move between them.
   The apps that have an update come first, because that is the one thing the billboard is for;
   a machine with nothing to update still gets a billboard, over what is installed. */
export function heroList(state) {
  const withUpdates = state.rows.filter(r => r.update);
  return withUpdates.length ? withUpdates : state.rows;
}

export function setHero(state, value) {
  const count = heroList(state).length;
  if (!count) return;
  const current = (state.hero ?? 0) % count;
  const wanted = value === 'next' ? current + 1 : value === 'prev' ? current - 1 : Number(value);
  state.hero = ((wanted % count) + count) % count;
}

/* What a machine with nothing to show gets: a first run whose catalog has not arrived, or a
   check that failed with nothing cached. It says so and offers the check, instead of reading
   rows[0].hero and throwing, which is what an empty catalog used to do - a blank window. */
function nothing() {
  return `
  <div class="page-title">${t('nav_home')}</div>
  <div class="empty">
    <div class="etitle">${t('empty_no_apps')}</div>
    <div class="etext">${t('empty_no_apps_body')}</div>
    <button type="button" class="btn accent" data-action="check">${icon('refresh', 13)} ${t('check_again')}</button>
  </div>`;
}

export function render(state) {
  const rows = state.rows;
  if (!rows.length) return nothing();

  // A search shows its results where the person is looking, in the same cards, instead of
  // sending them to another page first. Both languages are searched, see data.js.
  if (state.query) {
    const found = rows.filter(r => matches(r, state.query));
    return `
  <div class="page-title">${t('search_results')}</div>
  <div class="page-sub">${found.length} ${t('apps_word')}</div>
  ${found.length ? grid(found, state) : `<div class="eline">${t('search_nothing')}</div>`}`;
  }

  const list = heroList(state);
  const index = list.length ? ((state.hero ?? 0) % list.length) : 0;
  const hero = list[index] ?? rows[0];
  const updates = rows.filter(r => r.update);
  const installed = rows.filter(r => !r.update && r.installed);
  const available = rows.filter(r => !r.update && !r.installed);

  const dots = list.map((r, i) =>
    `<button type="button" class="dot${i === index ? ' on' : ''}" data-hero="${i}"
      aria-label="${r.title}"${i === index ? ' aria-current="true"' : ''}>${i === index ? r.title : ''}</button>`).join('');

  const heroAction = hero.update
    ? `<button type="button" class="btn accent" data-install="${hero.id}">${t('update')}</button>`
    : hero.installed
      ? `<button type="button" class="btn accent" data-open="${hero.id}">${t('open')}</button>`
      : `<button type="button" class="btn accent" data-install="${hero.id}">${t('install')}</button>`;

  return `
  <div class="hero">
    <div class="bg" style="background-image:url(${hero.hero})"></div>
    <div class="scrim"></div>
    <button type="button" class="arrow l" data-hero="prev" aria-label="${t('hero_prev')}">${icon('chevL', 15, 'mirror')}</button>
    <button type="button" class="arrow r" data-hero="next" aria-label="${t('hero_next')}">${icon('chevR', 15, 'mirror')}</button>
    <div class="body">
      <div class="eyebrow">${t('eyebrow')}</div>
      <div class="htitle">${hero.title} ${hero.version}${hero.beta ? ` <span class="btag">${t('beta')}</span>` : ''}</div>
      <div class="hsub">${both(hero.subtitle, hero.subtitleAr)}</div>
      <div class="hbtns">${heroAction}<button type="button" class="btn glass" data-open="${hero.id}">${t('hero_cta2')}</button></div>
    </div>
    <div class="dots">${dots}</div>
  </div>

  <div class="shead"><h2>${t('sec_updates')}</h2><span class="meta">${updates.length} ${t('apps_word')}</span>
    <div class="tools">
      <button type="button" class="btn ghost" data-action="check">${icon('refresh', 13)} ${t('check_again')}</button>
      <button type="button" class="btn accent" data-action="update-all"${updates.length ? '' : ' disabled'}>${t('update_all')}</button>
    </div>
  </div>
  ${grid(updates, state)}

  ${installed.length ? `<div class="shead"><h2>${t('sec_installed')}</h2><span class="meta">${installed.length} ${t('apps_word')}</span></div>${grid(installed, state)}` : ''}
  ${available.length ? `<div class="shead"><h2>${t('sec_available')}</h2><span class="meta">${available.length} ${t('apps_word')}</span></div>${grid(available, state)}` : ''}`;
}
