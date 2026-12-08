import { t } from '../i18n.js';
import { icon } from '../icons.js';
import { grid } from '../components/card.js';

export function render(state) {
  const rows = state.query
    ? state.rows.filter(r => r.title.toLowerCase().includes(state.query) || r.id.includes(state.query))
    : state.rows;
  const updates = rows.filter(r => r.update);
  const installed = rows.filter(r => !r.update && r.installed);
  const available = rows.filter(r => !r.update && !r.installed);

  return `
  <div class="page-title">${t('nav_apps')}</div>
  <div class="page-sub">${rows.length} ${t('apps_word')} · ${updates.length} ${t('with_updates')}</div>
  <div class="shead" style="margin-top:4px"><h2>${t('sec_updates')}</h2><span class="meta">${updates.length} ${t('apps_word')}</span>
    <div class="tools">
      <button type="button" class="btn ghost" data-action="check">${icon('refresh', 13)} ${t('check_again')}</button>
      <button type="button" class="btn accent" data-action="update-all"${updates.length ? '' : ' disabled'}>${t('update_all')}</button>
    </div>
  </div>
  ${updates.length ? grid(updates, state) : `<div class="eline">${t('empty_no_updates')}</div>`}
  <div class="shead"><h2>${t('sec_installed')}</h2><span class="meta">${installed.length} ${t('apps_word')}</span></div>
  ${installed.length ? grid(installed, state) : `<div class="eline">${t('empty_no_apps')}</div>`}
  ${available.length ? `<div class="shead"><h2>${t('sec_available')}</h2><span class="meta">${available.length} ${t('apps_word')}</span></div>${grid(available, state)}` : ''}`;
}
