import { t } from '../i18n.js';

/* The pages that are lists of what the catalog already carries. */
export function updates(rows) {
  return `
  <div class="page">
    <div class="page-head"><h1>${t('updates.title')}</h1></div>
    <p class="page-sub">${t('updates.sub')}</p>
    <section class="section">
      <div class="cards" style="grid-template-columns:1fr">
        ${rows.map((r, i) => `
          <div class="card reveal" style="--i:${i}; grid-template-columns:56px 1fr">
            <img class="icon" src="${r.icon}" style="width:56px;height:56px;border-radius:12px" alt="" />
            <div>
              <p class="name">${r.title} · ${r.version}</p>
              <p class="line">${r.notes ?? ''}</p>
            </div>
          </div>`).join('')}
      </div>
    </section>
  </div>`;
}

export function whatsnew(rows) {
  return `
  <div class="page">
    <div class="page-head"><h1>${t('whatsnew.title')}</h1></div>
    <p class="page-sub">${t('whatsnew.sub')}</p>
    ${rows.map((r, i) => `
      <section class="panel reveal" style="--i:${i}; margin-bottom:16px">
        <h3>${r.title} · ${r.version}</h3>
        <p>${r.notes ?? ''}</p>
      </section>`).join('')}
  </div>`;
}

export function settings(state) {
  return `
  <div class="page">
    <div class="page-head"><h1>${t('settings.title')}</h1></div>
    <p class="page-sub">${t('settings.sub')}</p>

    <section class="panel" style="margin-bottom:16px">
      <h3>${t('settings.animation')}</h3>
      <p>${state.animation ? 'On' : 'Off'}</p>
    </section>

    <section class="panel" style="margin-bottom:16px">
      <h3>${t('settings.language')}</h3>
      <div style="display:flex; gap:8px">
        <button class="btn" data-lang="en" aria-pressed="${state.lang === 'en'}">English</button>
        <button class="btn" data-lang="ar" aria-pressed="${state.lang === 'ar'}">العربية</button>
      </div>
    </section>
  </div>`;
}
