import { t } from '../i18n.js';
import { icon } from '../icons.js';

export function render(state) {
  const a = state.rows.find(r => r.id === state.app);
  if (!a) return `<div class="page-title">${t('nav_apps')}</div>`;

  const action = a.update
    ? `<span class="btn accent" data-install="${a.id}">${t('update')}</span>`
    : `<span class="btn" data-open="${a.id}">${t('open')}</span>`;

  return `
  <div class="back" data-nav="apps">${icon('chevL', 13, 'mirror')} ${t('back')}</div>
  <div class="dhead">
    <img src="${a.icon}" alt="" style="view-transition-name:art-${a.id}" />
    <div><h1>${a.title}</h1><div class="sub">${a.subtitle ?? ''} · magdy111/MatboHub</div></div>
    <div class="acts">
      <span class="btn" data-action="check">${icon('refresh', 13)} ${t('check_again')}</span>
      <span class="btn" data-action="rollback">${icon('undo', 13)} ${t('roll_back')}</span>
      <span class="circ">${icon('ellipsis', 14)}</span>
    </div>
  </div>

  <div class="vcard">
    <div class="vrow">
      <div class="vitem"><div class="k">${t('installed')}</div><div class="v ltr">${a.installed || '—'}</div></div>
      <div class="vitem"><div class="k">${t('latest')}</div><div class="v ltr">${a.version}</div></div>
      <div class="vitem"><div class="k">${t('size')}</div><div class="v ltr">${a.size || '—'}</div></div>
      <div class="vitem"><div class="k">${t('published')}</div><div class="v ltr">${a.published || '—'}</div></div>
    </div>
    <div class="prog"><div class="in" data-prog-in="${a.id}" style="width:0%"></div></div>
    <div class="pline">
      <div class="txt" data-prog-text="${a.id}">${a.update ? t('update_ready') : t('uptodate')}</div>
      <div class="acts"><span class="btn" data-nav="apps">${t('later')}</span>${action}</div>
    </div>
  </div>

  <div class="cols">
    <div>
      <h3 class="h3">${t('whatsnew')}</h3>
      <ul class="notes"><li>${state.settings.lang === 'ar' ? (a.notesAr ?? a.notes ?? '') : (a.notes ?? a.subtitle ?? '')}</li></ul>
    </div>
    <div>
      <div class="side-card">
        <div class="kv"><span>${t('installed')}</span><b class="ltr">${a.installed || '—'}</b></div>
        <div class="kv"><span>${t('latest')}</span><b class="ltr">${a.version}</b></div>
        <div class="kv"><span>${t('size')}</span><b class="ltr">${a.size || '—'}</b></div>
      </div>
    </div>
  </div>`;
}
