import { t } from '../i18n.js';
import { icon } from '../icons.js';

/* The app page, in the order the approved walkthrough draws it: the head, the version card,
   what changed and the pictures, then the machine the app runs on and the versions behind it.
   The right column is 316 wide and the left takes the rest, so nothing is left as empty space
   under the words. */

function hwBlock(facts) {
  if (!facts || !facts.length) return '';
  const rows = facts
    .map(r => `<div class="l"><span>${t('fact_' + r.k) || r.k}</span><span class="ltr">${r.v || '—'}</span></div>`)
    .join('');
  return `<div class="hw">
    <div class="t">${icon('chip', 12)} ${t('report_includes')}</div>
    <div class="hwgrid">${rows}</div>
    <div class="note">${t('report_note')}</div>
  </div>`;
}

/* The catalog's notes arrive as one blob: markdown headings, then the English block, then the
   Arabic one behind an "العربية:" marker. Drawn as they arrive they read as machine output - the
   hashes, the headings and both languages glued together. The headings come off, the two
   languages are separated, and what is left becomes one line per point. */
function noteLines(text, ar) {
  const clean = String(text || '')
    .replace(/#{1,6}\s*/g, '')
    .replace(/\s+/g, ' ')
    .trim();
  const cut = clean.split(/-?\s*العربية\s*:/);
  const arabic = cut.slice(1).join(' ').trim();
  const chosen = ar ? (arabic || clean) : (cut[0] || clean);
  return chosen
    .split(/\s+-\s+/)
    .map(s => s.replace(/[&<>]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;' }[c])).trim())
    .filter(Boolean)
    .slice(0, 6);
}

export function render(state) {
  const a = state.rows.find(r => r.id === state.app);
  if (!a) return `<div class="page-title">${t('nav_apps')}</div>`;

  const ar = state.settings.lang === 'ar';
  const notes = ar ? (a.notesAr ?? a.notes ?? '') : (a.notes ?? a.subtitle ?? '');
  const shots = (a.shots ?? []).slice(0, 2)
    .map(s => `<div class="s" style="background-image:url(${s})"></div>`).join('');

  const action = a.update
    ? `<span class="btn accent" data-install="${a.id}">${t('update')}</span>`
    : `<span class="btn" data-open="${a.id}">${t('open')}</span>`;

  const line = a.update
    ? `<span style="color:var(--accent);display:inline-flex;vertical-align:-2px">${icon('check', 13)}</span> ${t('update_ready')}`
    : t('uptodate');

  const history = (a.history ?? []).map((v, i) => `
    <div class="vhr">
      <span class="ver ltr">${v.version}</span>
      <span class="tag${i === 0 ? ' on' : ''}">${v.tag === 'downloaded' ? t('downloaded') : t('installed_tag')}</span>
      ${v.date ? `<span class="d">${v.date}</span>` : ''}
      ${i > 0 ? `<span class="btn sm" data-action="rollback">${t('restore')}</span>` : ''}
    </div>`).join('');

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
      <div class="txt" data-prog-text="${a.id}">${line}</div>
      <div class="acts"><span class="btn" data-nav="apps">${t('later')}</span>${action}</div>
    </div>
  </div>

  <div class="cols">
    <div>
      <h3 class="h3">${t('whatsnew')}</h3>
      <ul class="notes">${noteLines(notes, ar).map(n => `<li>${n}</li>`).join('')}</ul>
      ${shots ? `<h3 class="h3" style="margin-top:18px">${t('screenshots')}</h3><div class="shots">${shots}</div>` : ''}
      <h3 class="h3" style="margin-top:18px">${t('support')}</h3>
      <div class="support">
        <div class="stxt">${t('support_note')}</div>
        <span class="btn" data-action="report">${icon('doc', 13)} ${t('send_report')}</span>
      </div>
    </div>
    <div>
      <div class="side-card">
        <div class="kv"><span>${t('installed')}</span><b class="ltr">${a.installed || '—'}</b></div>
        <div class="kv"><span>${t('latest')}</span><b class="ltr">${a.version}</b></div>
        <div class="kv"><span>${t('size')}</span><b class="ltr">${a.size || '—'}</b></div>
        <div class="kv"><span>${t('published')}</span><b class="ltr">${a.published || '—'}</b></div>
        <div style="margin-top:11px"><span class="btn" style="width:100%;justify-content:center"
          data-action="report">${icon('doc', 13)} ${t('send_report')}</span></div>
        ${hwBlock(state.facts)}
      </div>
    </div>
  </div>

  ${history ? `<div class="vhist"><h3 class="h3">${t('version_history')}</h3><div class="vh">${history}</div></div>` : ''}`;
}
