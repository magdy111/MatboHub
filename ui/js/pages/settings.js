import { t } from '../i18n.js';
import { icon } from '../icons.js';

function row(label, hint, ctl) {
  const h = hint ? `<div class="hint">${hint}</div>` : '';
  return `<div class="srow"><div><div class="lab">${label}</div>${h}</div><div class="ctl">${ctl}</div></div>`;
}

const toggle = (on) => `<div class="tog${on ? ' on' : ''}"><div class="kn"></div></div>`;

export function render(state) {
  const s = state.settings;
  return `
  <div class="page-title">${t('settings_title')}</div>
  <div class="page-sub">MatboHub ${state.version ?? ''}</div>

  <div class="gt">${t('g_updates')}</div>
  <div class="sgroup">
    ${row(t('check_every'), '', `<span class="select">${t('minutes')} ${icon('chevR', 11, 'mirror')}</span>
      <span class="btn" data-action="check">${icon('refresh', 13)} ${t('check_now')}</span>`)}
    ${row(t('channel'), '', `<span class="select">${t('stable')} ${icon('chevR', 11, 'mirror')}</span>`)}
  </div>

  <div class="gt">${t('g_look')}</div>
  <div class="sgroup">
    ${row(t('themes_row'), '', `<span class="select" data-nav="themes">${t('palette_' + (s.palette ?? 'matbo'))} ${icon('chevR', 11, 'mirror')}</span>`)}
    ${row(t('anim'), t('anim_hint'), `<div data-action="toggle-animation">${toggle(s.animation !== false)}</div>`)}
    ${row(t('follow_sys'), '', toggle(false))}
  </div>

  <div class="gt">${t('g_lang')}</div>
  <div class="sgroup">
    ${row(t('lang_label'), t('lang_hint'),
      `<div class="seg"><div class="s${s.lang !== 'ar' ? ' on' : ''}" data-lang="en">English</div>
       <div class="s${s.lang === 'ar' ? ' on' : ''}" data-lang="ar">العربية</div></div>`)}
  </div>

  <div class="gt">${t('g_reports')}</div>
  <div class="sgroup">
    ${row(t('auto_report'), t('auto_report_hint'),
      `<div data-action="toggle-report">${toggle(s.autoReport !== false)}</div>`)}
    ${row(t('report_includes'), t('report_note'),
      `<span class="btn" data-action="report">${icon('doc', 13)} ${t('send_report')}</span>`)}
  </div>
  <div class="rpanel" id="rpanel" hidden></div>

  <div class="vline">${t('version_line')}</div>`;
}
