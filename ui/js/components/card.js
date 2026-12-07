import { t } from '../i18n.js';

export function sectionHead(title, count) {
  return `<div class="section-head"><h3>${title}${count ? ` <span style="color:var(--text-dim);font-weight:400">${count}</span>` : ''}</h3>
    <button class="more">${t('home.seeall')}</button></div>`;
}

export function card(row, index = 0) {
  // One action, and it says what it will do: install, update, or open. A row that is
  // already installed and current has nothing to download, so its button only opens it.
  const action = !row.installed ? t('card.install') : row.update ? t('card.update') : t('card.open');
  const state = row.installed ? `${row.installed}${row.update ? ` → ${row.version}` : ''}` : row.version;
  return `
  <article class="card reveal" style="--i:${index}" data-app="${row.id}" tabindex="0">
    <img class="icon" src="${row.icon}" alt="" />
    <div>
      <p class="name">${row.title}</p>
      <p class="line">${row.subtitle ?? ''}</p>
      <p class="state">${state}</p>
      <div class="bar" data-bar="${row.id}" hidden><i></i></div>
    </div>
    <button class="btn go" data-open="${row.id}">${action}</button>
  </article>`;
}

/* A running transfer, drawn on the card and in the toast, from the same numbers. */
export function paintTransfer(id, transfer) {
  const cardBar = document.querySelector(`[data-bar="${id}"]`);
  if (cardBar) {
    cardBar.hidden = false;
    cardBar.querySelector('i').style.width = `${transfer.percent}%`;
  }

  let toast = document.querySelector('.toast');
  if (!toast) {
    toast = document.createElement('div');
    toast.className = 'toast';
    toast.innerHTML = '<div class="t"></div><div class="d"></div><div class="bar"><i></i></div>';
    document.body.append(toast);
  }

  toast.querySelector('.t').textContent = `${transfer.title} · ${t('card.downloading')}`;
  toast.querySelector('.d').textContent =
    `${transfer.percent}% · ${transfer.moved} of ${transfer.total} · ${transfer.rate}/s`;
  toast.querySelector('.bar i').style.width = `${transfer.percent}%`;
}
