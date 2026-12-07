import { t } from '../i18n.js';
import { icon } from '../icons.js';
import { grid } from '../components/card.js';

export function render(state) {
  const rows = state.rows;
  const hero = rows.find(r => r.update) ?? rows[0];
  const updates = rows.filter(r => r.update);
  const installed = rows.filter(r => !r.update);

  const dots = rows.map((r, i) =>
    `<div class="dot${i === 0 ? ' on' : ''}">${i === 0 ? r.title : ''}</div>`).join('');

  const heroAction = hero.update
    ? `<span class="btn accent" data-install="${hero.id}">${t('update')}</span>`
    : `<span class="btn accent" data-open="${hero.id}">${t('open')}</span>`;

  return `
  <div class="hero">
    <div class="bg" style="background-image:url(${hero.hero})"></div>
    <div class="scrim"></div>
    <div class="arrow l">${icon('chevL', 15, 'mirror')}</div>
    <div class="arrow r">${icon('chevR', 15, 'mirror')}</div>
    <div class="body">
      <div class="eyebrow">${t('eyebrow')}</div>
      <div class="htitle">${hero.title} ${hero.version}</div>
      <div class="hsub">${state.settings.lang === 'ar' ? (hero.notesAr ?? hero.notes ?? '') : (hero.notes ?? hero.subtitle ?? '')}</div>
      <div class="hbtns">${heroAction}<span class="btn glass" data-open="${hero.id}">${t('hero_cta2')}</span></div>
    </div>
    <div class="dots">${dots}</div>
  </div>

  <div class="shead"><h2>${t('sec_updates')}</h2><span class="meta">${updates.length} ${t('apps_word')}</span>
    <div class="tools">
      <span class="btn ghost" data-action="check">${icon('refresh', 13)} ${t('check_again')}</span>
      <span class="btn accent" data-action="update-all">${t('update_all')}</span>
    </div>
  </div>
  ${grid(updates)}

  <div class="shead"><h2>${t('sec_installed')}</h2><span class="meta">${installed.length} ${t('apps_word')}</span></div>
  ${grid(installed)}`;
}
