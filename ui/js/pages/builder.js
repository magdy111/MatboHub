/* The Builder page. One page, two shells.
   Everything here comes from the builder: commands in BRIDGE.md: the Mac engine and the Windows
   shell answer the same way, so this file never learns which one is running it. */
import { t, has } from '../i18n.js';
import { icon } from '../icons.js';

const STEP_KEYS = ['builder_step_read', 'builder_step_resolve', 'builder_step_build', 'builder_step_package', 'builder_step_register'];

/* A build's date, in the language the page is in. The shell sends the moment, not a sentence:
   a date written by the shell arrives in the shell's language, which is not always this one. */
function when(row) {
  const iso = row.builtAtISO;
  if (!iso) return row.builtAt ?? '';
  const at = new Date(iso);
  if (Number.isNaN(at.getTime())) return row.builtAt ?? iso;
  return new Intl.DateTimeFormat(document.documentElement.lang || 'en',
    { day: 'numeric', month: 'short', year: 'numeric' }).format(at);
}

function pill(name, state) {
  const s = state ? ` is-${state}` : '';
  return `<span class="bstep${s}">${name}</span>`;
}

/* The five steps of the build that is running, in the order the shell reports them. A step the
   shell has not mentioned yet is drawn as waiting rather than left out, so the strip never
   changes width under the reader's eyes. */
function strip(names, live) {
  /* The shell sends the five step names in its own language, which is English. An Arabic page
     shows its own words for the same steps: a run of Latin words in an RTL line lays out right
     to left, so the strip read in reverse and the build looked like it ran backwards. The index
     still matches, so a step's state lands on the same pill either way. */
  const arabic = (document.documentElement.lang || '').toLowerCase().startsWith('ar');
  const list = (!arabic && names?.length) ? names : STEP_KEYS.map(k => t(k));
  return `<div class="bsteps">${list.map((name, i) => pill(name, live?.steps?.[i])).join('')}</div>`;
}

function rowActions(row, live) {
  if (row.running) return `<button type="button" class="btn" data-b-cancel="${row.id}">${t('builder_cancel')}</button>`;
  const label = row.status === 'built' ? t('builder_rebuild') : t('builder_build');
  const log = row.logPath ? `<button type="button" class="btn ghost" data-b-log="${row.id}">${t('builder_openlog')}</button>` : '';
  const remove = `<button type="button" class="btn ghost" data-b-remove="${row.id}" title="${t('builder_remove')}">${t('builder_remove')}</button>`;
  return `${remove}${log}<button type="button" class="btn accent" data-b-build="${row.id}">${label}</button>`;
}

function projectRow(row, live) {
  const counts = live?.counts;
  const counted = counts && (counts.warnings || counts.errors)
    ? ` · ${counts.warnings} ${t('builder_warnings')}, ${counts.errors} ${t('builder_errors')}`
    : '';
  const detail = row.detail ?? '';
  const built = when(row);
  const meta = row.status === 'built' && built
    ? `${t('builder_built_at')} ${built}${row.duration ? ` · <span class="ltr">${row.duration}</span>` : ''}`
    : row.status === 'failed' && row.message
      ? row.message
      : t('builder_status_never');

  return `<div class="brow${row.running ? ' is-running' : ''}${row.status === 'failed' ? ' is-failed' : ''}">
    <div class="bico">${icon('build', 16)}</div>
    <div class="bmain">
      <div class="btitle">${row.name}${row.version ? `<span class="bver" dir="ltr">${row.version}</span>` : ''}</div>
      <div class="bhint">${detail}${counted}</div>
      <div class="bstatus">${meta}</div>
    </div>
    <div class="bact">${rowActions(row, live)}</div>
  </div>`;
}

function activeCard(row, live, names) {
  if (!row) return '';
  const counts = live?.counts ?? { warnings: 0, errors: 0 };
  const install = live?.install;
  /* The shell sends a code beside the sentence it would have written. A page that carries the
     code shows its own words, so an Arabic page never prints an English stage; a shell that
     sends only the sentence still gets it shown. */
  const stageKey = install?.stageCode ? `builder_stage_${install.stageCode}` : '';
  const stageWord = stageKey && has(stageKey) ? t(stageKey) : (install?.stage ?? '');
  const bar = install && install.percent < 100
    ? `<div class="binst"><div class="binst-bar" style="width:${Math.max(0, Math.min(100, install.percent))}%"></div>
       <span>${stageWord} ${Math.round(install.percent)}%</span></div>`
    : '';

  return `<div class="bactive">
    <div class="bactive-head">
      <div class="bico">${icon('build', 16)}</div>
      <div class="bmain">
        <div class="btitle">${row.name}</div>
        <div class="bhint">${row.detail ?? ''}</div>
      </div>
      <div class="bact">
        <span class="bbuilding">${t('builder_building')}</span>
        <button type="button" class="btn" data-b-cancel="${row.id}">${t('builder_cancel')}</button>
      </div>
    </div>
    ${strip(names, live)}
    ${bar}
    <div class="blog" id="blog" data-id="${row.id}">${(live?.lines ?? []).join('\n')}</div>
    <div class="bfoot">
      <span>${counts.warnings} ${t('builder_warnings')}, ${counts.errors} ${t('builder_errors')} · ${t('builder_logsaved')}</span>
      <button type="button" class="btn ghost" data-b-log="${row.id}">${t('builder_openlog')}</button>
    </div>
  </div>`;
}

export function render(state) {
  const b = state.builder;
  if (!b) return `<div class="page-title">${t('builder_title')}</div><div class="eline">${t('builder_loading')}</div>`;

  const live = state.blive ?? {};
  const projects = b.projects ?? [];
  const active = projects.find(r => r.running);
  const tool = b.toolchain ?? {};

  const install = state.toolInstall;
  const tools = tool.found
    ? `<div class="page-sub">${t('builder_toolchain')} <span class="bmono" dir="ltr">\u200E${tool.version ?? ''}</span></div>`
    : `<div class="page-sub">${t('builder_no_toolchain')}</div>
       ${install
         ? `<div class="bhint">${install.stage || t('builder_installing_tools')}</div>`
         : `<button type="button" class="btn accent" data-b-tools>${t('builder_install_tools')}</button>`}`;

  const empty = !projects.length
    ? `<div class="bempty">
         <div class="bempty-title">${t('builder_empty')}</div>
         <div class="bhint">${t('builder_empty_sub')}</div>
         <div class="bact">
           <button type="button" class="btn accent" data-b-add="folder">${t('builder_add')}</button>
           <button type="button" class="btn" data-b-add="zip">${t('builder_zip')}</button>
         </div>
       </div>`
    : '';

  return `
  <div class="bhead">
    <div>
      <div class="page-title">${t('builder_title')}<span class="btag">${t('builder_beta')}</span></div>
      <div class="page-sub">${t('builder_line')}</div>
      ${tools}
    </div>
    <div class="bact">
      <button type="button" class="btn" data-b-add="zip">${t('builder_zip')}</button>
      <button type="button" class="btn accent" data-b-add="folder">${t('builder_add')}</button>
    </div>
  </div>
  ${activeCard(active, live[active?.id], b.steps)}
  <div class="shead"><h2>${t('builder_projects')}</h2><span class="meta">${projects.length}</span></div>
  <div class="bproj">${projects.map(r => projectRow(r, live[r.id])).join('')}</div>
  ${empty}
  <div class="bdrop">${t('builder_drop')}<span class="bhint">${t('builder_drop_sub')}</span></div>
  <div class="vline">${b.root ? `${t('builder_root')} ${b.root}` : ''}</div>`;
}
