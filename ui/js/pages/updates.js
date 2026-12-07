import { t } from '../i18n.js';
import { icon } from '../icons.js';
import { grid } from '../components/card.js';

export function render(state) {
  const updates = state.rows.filter(r => r.update);

  return `
  <div class="page-title">${t('nav_updates')}</div>
  <div class="page-sub">${updates.length} ${t('with_updates')}</div>
  <div class="shead" style="margin-top:4px"><h2>${t('sec_updates')}</h2>
    <div class="tools">
      <button type="button" class="btn ghost" data-action="check">${icon('refresh', 13)} ${t('check_again')}</button>
      <button type="button" class="btn accent" data-action="update-all"${updates.length ? '' : ' disabled'}>${t('update_all')}</button>
    </div>
  </div>
  ${updates.length ? grid(updates, state) : `<div class="eline">${t('empty_no_updates')}</div>`}`;
}
