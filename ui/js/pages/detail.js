import { t } from '../i18n.js';

export function render(row) {
  const shots = (row.screenshots ?? []).slice(0, 2);
  return `
  <div class="page">
    <div class="detail-head">
      <button class="back" data-back aria-label="Back">‹</button>
      <h1>${row.title}</h1>
    </div>

    <section class="detail-hero">
      <img class="icon" src="${row.icon}" alt="" />
      <div>
        <h2>${row.title}</h2>
        <div class="meta">${row.category ?? ''} · v${row.version} · ${row.size ?? ''} · ${t('detail.free')}</div>
      </div>
      <div class="row-actions">
        <button class="btn primary" data-install="${row.id}">${t('card.install')} ${row.version}</button>
        <button class="btn ghost" data-open="${row.id}">${t('card.open')}</button>
      </div>
    </section>

    <div class="detail-grid">
      <div>
        <section class="panel" style="margin-bottom: var(--gap-lg)">
          <h3>${t('detail.whatsnew')} ${row.version}</h3>
          <p>${row.notes ?? ''}</p>
        </section>

        ${shots.length ? `<section class="section">
          <div class="section-head"><h3>${t('detail.screenshots')}</h3></div>
          <div class="shots">${shots.map(s => `<img src="${s}" alt="" />`).join('')}</div>
        </section>` : ''}
      </div>

      <aside class="panel">
        <h3>${t('detail.about')}</h3>
        <p>${t('detail.installed')}: ${row.installed || t('detail.notinstalled')}</p>
        <p>${t('detail.latest')}: ${row.version}</p>
        <p>${t('detail.size')}: ${row.size ?? '—'}</p>
        <p>${t('detail.published')}: ${row.published ?? '—'}</p>
        <button class="btn" style="margin-top:8px">${t('card.check')}</button>
      </aside>
    </div>
  </div>`;
}
