import { t } from '../i18n.js';
import { icon } from '../icons.js';

/* The six palettes, with the mockup's own colours: the page background, the card and the
   accent of each one. Picking a tile sets data-palette on the root and every page follows. */
export const PALETTES = [
  { key: 'matbo', bg: '#202020', card: '#262626', accent: '#C8703D', light: false },
  { key: 'midnight', bg: '#101827', card: '#18223A', accent: '#5B8CFF', light: false },
  { key: 'paper', bg: '#F4F1EC', card: '#FFFFFF', accent: '#B4622F', light: true },
  { key: 'graphite', bg: '#232326', card: '#2C2C31', accent: '#A9B0BC', light: false },
  { key: 'amber', bg: '#211A12', card: '#2C2317', accent: '#E0A33E', light: false },
  { key: 'ink', bg: '#0D1416', card: '#142023', accent: '#38B2A3', light: false }
];

export const ACCENTS = ['#C8703D', '#4C8DFF', '#3AAE7A', '#D9538A', '#8B6BE0', '#A9B0BC', '#D9503F'];

const toggle = (on) => `<div class="tog${on ? ' on' : ''}"><div class="kn"></div></div>`;

function tile(p, current) {
  const fg = p.light ? 'rgba(0,0,0,.35)' : 'rgba(255,255,255,.32)';
  const now = p.key === current ? `<span class="now">${icon('check', 11)} ${t('current')}</span>` : '';
  return `<div class="tile${p.key === current ? ' on' : ''}" data-palette-choice="${p.key}">
    <div class="prev" style="background:${p.bg}">
      <div class="sb" style="background:${p.card}"></div>
      <div class="pn" style="background:${p.card}">
        <div class="bar" style="background:${fg};width:52%"></div>
        <div class="bar" style="background:${fg};width:34%"></div>
        <div class="cr"><div class="c" style="background:${p.accent}"></div><div class="c" style="background:${p.card}"></div></div>
        <div class="bar" style="background:${fg};width:44%;margin-top:4px"></div>
      </div>
    </div>
    <div class="cap">${t('palette_' + p.key)}${now}</div>
  </div>`;
}

export function render(state) {
  const current = state.settings.palette ?? 'matbo';
  const accentOn = state.settings.accentOn !== false;
  const accent = state.settings.accent ?? ACCENTS[0];

  const accents = ACCENTS.map(c =>
    `<div class="sw${c === accent ? ' on' : ''}" style="background:${c}" data-accent-choice="${c}"></div>`).join('');

  return `
  <div class="page-title">${t('themes_title')}</div>
  <div class="page-sub">${t('themes_sub')}</div>
  <div class="tgrid">${PALETTES.map(p => tile(p, current)).join('')}</div>
  <div class="accents${accentOn ? '' : ' off'}"><span class="lab">${t('accent')}</span>${accents}
    <span class="right">${t('accent_toggle')}<div data-action="toggle-accent">${toggle(accentOn)}</div></span>
  </div>
  <div class="pvwrap"><div class="pvlabel">${t('preview')}</div>
    <div class="pv">
      <div class="pvrail"><div class="r on"></div><div class="r"></div><div class="r"></div><div class="r"></div><div class="r"></div></div>
      <div class="pvmain">
        <div class="pvhero" style="background-image:url(img/transfer-hero.png)">
          <div class="s"></div><div class="e">${t('eyebrow')}</div><div class="t">Transfer 1.0.9</div>
        </div>
        <div class="pvrow">
          <div class="pvc" style="background-image:url(img/transfer-card.png)"></div>
          <div class="pvc" style="background-image:url(img/video-assets-card.png)"></div>
          <div class="pvc" style="background-image:url(img/project-archiver-card.png)"></div>
        </div>
      </div>
    </div>
  </div>`;
}
