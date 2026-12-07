import { t } from '../i18n.js';

const accents = ['#C8703D', '#45A1BB', '#9B3EB7', '#216A84', '#3E8E5A', '#B4553F', '#C7A24A'];

export function render(settings) {
  const pages = [
    { id: 'dark', label: t('themes.dark') },
    { id: 'light', label: t('themes.light') }
  ];

  return `
  <div class="page">
    <div class="page-head"><h1>${t('themes.title')}</h1></div>
    <p class="page-sub">${t('themes.sub')}</p>

    <section class="section">
      <div class="section-head"><h3>${t('themes.page')}</h3></div>
      <div class="cards" style="grid-template-columns: repeat(2, minmax(0,1fr))">
        ${pages.map(p => `
          <button class="card" data-theme-choice="${p.id}" style="grid-template-columns:1fr; min-height:150px"
                  aria-pressed="${settings.theme === p.id}">
            <div style="display:flex; gap:12px; align-items:center">
              <span style="width:120px; height:80px; border-radius:12px; border:1px solid var(--border);
                           background:${p.id === 'dark' ? '#1E1E1E' : '#F7F5F2'}; display:block"></span>
              <span class="name">${p.label}</span>
            </div>
          </button>`).join('')}
      </div>
    </section>

    <section class="section">
      <div class="section-head"><h3>${t('themes.accent')}</h3></div>
      <div style="display:flex; gap:10px">
        ${accents.map(a => `<button data-accent="${a}" aria-label="${a}"
            style="width:36px;height:36px;border-radius:50%;border:1px solid var(--border);background:${a};cursor:pointer"></button>`).join('')}
      </div>
    </section>
  </div>`;
}
