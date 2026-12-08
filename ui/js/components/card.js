import * as i18n from '../i18n.js';
import { t } from '../i18n.js';
import { icon } from '../icons.js';

/* One card, exactly as the mockup draws it: artwork on top, the app's own strip under it,
   and one pill that says what pressing it does. */
export function card(a, index = 0, busy = false) {
  // Between pressing Install and the first byte there is nothing to draw yet, and the pill used
  // to stay pressable the whole time - a second press while the first was running. While it is
  // busy the pill says so, is disabled, and the progress strip is on from the start.
  if (busy) {
    return `<div class="card reveal" style="--i:${index}" data-app="${a.id}">
    <div class="art" style="background-image:url(${a.card})"><div class="veil"></div>
      <div class="cprog" data-prog="${a.id}"><div class="cbar"><div class="cin"></div></div><div class="ctxt">${t('installing')}</div></div>
    </div>
    <div class="strip"><img src="${a.icon}" alt="" style="view-transition-name:art-${a.id}" />
      <div><div class="nm">${a.title}${a.beta ? ` <span class="btag">${t('beta')}</span>` : ''}</div><div class="ver"><span class="ltr">${a.version}</span></div></div>
      <div class="act"><button type="button" class="pill" data-t-cancel="${a.id}">${t('cancel')}</button></div>
    </div>
  </div>`;
  }

  // What the card offers follows what is on the machine, the same way the app's own page does:
  // an app that is not installed cannot be opened, and saying "up to date" about it is a lie.
  const here = Boolean(a.installed);
  const act = a.update
    ? `<button type="button" class="pill up" data-install="${a.id}">${t('update')}</button>`
    : here
      ? `<button type="button" class="pill op" data-open="${a.id}">${icon('arrowUpRight', 12)} ${t('open')}</button>`
      : `<button type="button" class="pill up" data-install="${a.id}">${t('install')}</button>`;

  const ver = a.update
    ? `<span class="ltr">${a.installed} \u2192 ${a.version}</span>`
    : here
      ? `<span class="ltr">${a.version}</span><span>· ${t('uptodate')}</span>`
      : `<span class="ltr">${a.version}</span><span>· ${t('not_installed')}</span>`;

  return `<div class="card reveal" style="--i:${index}" data-app="${a.id}">
    <div class="art" style="background-image:url(${a.card})"><div class="veil"></div>
      <div class="cprog" data-prog="${a.id}" hidden><div class="cbar"><div class="cin"></div></div><div class="ctxt"></div></div>
    </div>
    <div class="strip"><img src="${a.icon}" alt="" style="view-transition-name:art-${a.id}" />
      <div><div class="nm">${a.title}${a.beta ? ` <span class="btag">${t('beta')}</span>` : ''}</div><div class="ver">${ver}</div></div>
      <div class="act">${act}</div>
    </div>
  </div>`;
}

export function grid(list, state) {
  const busy = state?.installing;
  return `<div class="grid2">${list.map((a, i) => card(a, i, Boolean(busy) && busy === a.id)).join('')}</div>`;
}

/* A size written the way this language writes it: the shell sends the bytes, so the units are
   the page's to choose. An older shell that sends a ready string still works. */
function size(bytes, ready) {
  if (!Number.isFinite(bytes)) return ready ?? '';
  const units = ['unit_b', 'unit_kb', 'unit_mb', 'unit_gb'];
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) { value /= 1024; unit++; }
  const shown = unit === 0 ? String(Math.round(value)) : String(Math.round(value * 10) / 10);
  return `${shown} ${i18n.t(units[unit])}`;
}

/* A running transfer, drawn from the same numbers on the card and nowhere else. */
export function paintTransfer(id, transfer) {
  const line = i18n.tf('transfer_line', {
    percent: transfer.percent,
    moved: size(transfer.movedBytes, transfer.moved),
    total: size(transfer.totalBytes, transfer.total),
    rate: size(transfer.rateBytes, transfer.rate)
  });

  // Stopping is only possible while the shell is still moving bytes: once it is installing, a
  // Cancel that cannot work is worse than no button, so it goes.
  const stop = document.querySelector(`[data-t-cancel="${id}"]`);
  if (stop && transfer.cancellable === false) stop.hidden = true;

  const holder = document.querySelector(`[data-prog="${id}"]`);
  if (holder) {
    holder.hidden = false;
    holder.querySelector('.cin').style.width = `${transfer.percent}%`;
    holder.querySelector('.ctxt').textContent = line;
  }

  // The app page draws the same transfer as a bar with a line of text under it.
  const bar = document.querySelector(`[data-prog-in="${id}"]`);
  if (bar) bar.style.width = `${transfer.percent}%`;
  const text = document.querySelector(`[data-prog-text="${id}"]`);
  if (text) text.textContent = line;
}
