import { t, lang, both } from '../i18n.js';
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

/* The catalog's notes arrive as one blob: markdown headings, an English block, then an Arabic
   one under its own heading. Drawn as they arrive they read as machine output - headings turned
   into bullets, both languages glued together. So a heading is read as a label and never drawn,
   the language it names decides which list a point belongs to, and every point is its own line.
   A line about our own release machinery is dropped: it is a note to us, not to the person
   looking at the page. Both languages are drawn, each under its own label - the Arabic block is
   not a fallback for the English one, it is the half a reader of Arabic opens the page for. */
const PROCESS = /(catalog|release step|workflow|release notes|الفهرس|خطوة إصدار|سير العمل)/i;
const ARABIC = /[\u0600-\u06FF]/;
const esc = s => s.replace(/[&<>]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;' }[c]));

function noteBlocks(text) {
  const side = { en: [], ar: [] };
  let current = null;
  for (const raw of String(text || '').split(/\r?\n/)) {
    const line = raw.trim();
    if (!line) continue;
    const heading = line.match(/^#{1,6}\s*(.*)$/);
    if (heading) {
      if (/العربية|عربي|Arabic/i.test(heading[1])) current = 'ar';
      else if (/English|الإنجليزية/i.test(heading[1])) current = 'en';
      continue;                                   // a heading is a label, never a point
    }
    const point = line.replace(/^[-*•·]\s*/, '').trim();
    if (!point || PROCESS.test(point)) continue;  // our machinery, line by line, both languages
    side[current ?? (ARABIC.test(point) ? 'ar' : 'en')].push(point);
  }
  return { en: side.en.slice(0, 6), ar: side.ar.slice(0, 6) };
}

function notesHtml(text) {
  const b = noteBlocks(text);
  const both = b.en.length > 0 && b.ar.length > 0;
  const block = (label, list, rtl) => list.length === 0 ? '' :
    `<div class="nblock" dir="${rtl ? 'rtl' : 'ltr'}">` +
    (both ? `<div class="nlabel">${esc(label)}</div>` : '') +
    `<ul class="notes">${list.map(n => `<li>${esc(n)}</li>`).join('')}</ul></div>`;
  // The page's own language comes first: an Arabic page opens on the Arabic points, an English
  // page on the English ones. The other language follows under its label, never dropped.
  const en = block(t('notes_en'), b.en, false);
  const ar = block(t('notes_ar'), b.ar, true);
  return lang() === 'ar' ? ar + en : en + ar;
}

export function render(state) {
  const a = state.rows.find(r => r.id === state.app);
  if (!a) return `<div class="page-title">${t('nav_apps')}</div>`;

  const ar = state.settings.lang === 'ar';
  // The catalog sends the whole markdown blob in notes, Arabic block and all; notesAr is the
  // Arabic half on its own and only matters when notes does not carry it.
  const notes = a.notes && ARABIC.test(a.notes) ? a.notes
    : [a.notes, a.notesAr].filter(Boolean).join('\n') || both(a.subtitle, a.subtitleAr) || '';
  const shots = (a.shots ?? []).slice(0, 2)
    .map(s => `<div class="s" style="background-image:url(${s})"></div>`).join('');

  const here = Boolean(a.installed);
  const busy = state.installing === a.id;
  const action = busy
    ? `<button type="button" class="btn accent" disabled>${t('installing')}</button>
       <button type="button" class="btn" data-t-cancel="${a.id}">${t('cancel')}</button>`
    : a.update || !here
    ? `<button type="button" class="btn accent" data-install="${a.id}">${t(a.update ? 'update' : 'install')}</button>`
    : `<button type="button" class="btn" data-launch="${a.id}">${t('open')}</button>`;

  const line = a.update
    ? `<span style="color:var(--accent);display:inline-flex;vertical-align:-2px">${icon('check', 13)}</span> ${t('update_ready')}`
    : here ? t('uptodate') : t('install_hint');

  const history = (a.history ?? []).map((v, i) => `
    <div class="vhr">
      <span class="ver ltr">${v.version}</span>
      <span class="tag${i === 0 ? ' on' : ''}">${v.tag === 'downloaded' ? t('downloaded') : t('installed_tag')}</span>
      ${v.date ? `<span class="d">${v.date}</span>` : ''}
      ${i > 0 ? `<button type="button" class="btn sm" data-action="rollback">${t('restore')}</button>` : ''}
    </div>`).join('');

  return `
  <div class="back" data-nav="apps">${icon('chevL', 13, 'mirror')} ${t('back')}</div>
  <div class="dhead">
    <img src="${a.icon}" alt="" style="view-transition-name:art-${a.id}" />
    <div><h1>${a.title}${a.beta ? ` <span class="btag">${t('beta')}</span>` : ''}</h1><div class="sub">${both(a.subtitle, a.subtitleAr)}${a.repo ? ` · ${a.repo}` : ''}</div></div>
    <div class="acts">
      <button type="button" class="btn" data-action="check">${icon('refresh', 13)} ${t('check_again')}</button>
      <button type="button" class="btn" data-action="rollback">${icon('undo', 13)} ${t('roll_back')}</button>
      <button type="button" class="circ" data-menu="app" aria-haspopup="menu" aria-expanded="false"
        aria-label="${t('menu_more')}">${icon('ellipsis', 14)}</button>
    </div>
  </div>

  <div class="vcard">
    <div class="vrow">
      <div class="vitem"><div class="k">${t('installed')}</div><div class="v${here ? ' ltr' : ''}">${a.installed || t('not_installed')}</div></div>
      <div class="vitem"><div class="k">${t('latest')}</div><div class="v ltr">${a.version}</div></div>
      <div class="vitem"><div class="k">${t('size')}</div><div class="v ltr">${a.size || '—'}</div></div>
      <div class="vitem"><div class="k">${t('published')}</div><div class="v ltr">${a.published || '—'}</div></div>
    </div>
    <div class="prog"><div class="in" data-prog-in="${a.id}" style="width:0%"></div></div>
    <div class="pline">
      <div class="txt" data-prog-text="${a.id}">${line}</div>
      <div class="acts"><button type="button" class="btn" data-nav="apps">${t('later')}</button>${action}</div>
    </div>
  </div>

  <div class="cols">
    <div>
      <h3 class="h3">${t('whatsnew').replace('{v}', a.version ?? '')}</h3>
      ${notesHtml(notes)}
      ${shots ? `<h3 class="h3" style="margin-top:18px">${t('screenshots')}</h3><div class="shots">${shots}</div>` : ''}
      <h3 class="h3" style="margin-top:18px">${t('support')}</h3>
      <div class="support">
        <div class="stxt">${t('support_note')}</div>
        <button type="button" class="btn" data-action="report">${icon('doc', 13)} ${t('send_report')}</button>
      </div>
    </div>
    <div>
      <div class="side-card">
        <div class="kv"><span>${t('installed')}</span><b class="${here ? 'ltr' : ''}">${a.installed || t('not_installed')}</b></div>
        <div class="kv"><span>${t('latest')}</span><b class="ltr">${a.version}</b></div>
        <div class="kv"><span>${t('size')}</span><b class="ltr">${a.size || '—'}</b></div>
        <div class="kv"><span>${t('published')}</span><b class="ltr">${a.published || '—'}</b></div>
        <div style="margin-top:11px"><button type="button" class="btn" style="width:100%;justify-content:center"
          data-action="report">${icon('doc', 13)} ${t('send_report')}</button></div>
        ${hwBlock(state.facts)}
      </div>
    </div>
  </div>

  ${history ? `<div class="vhist"><h3 class="h3">${t('version_history')}</h3><div class="vh">${history}</div></div>` : ''}`;
}
