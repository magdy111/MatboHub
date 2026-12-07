import { t } from '../i18n.js';
import { card, sectionHead } from '../components/card.js';

export function render(rows) {
  const featured = rows.find(r => r.hero) ?? rows[0];
  const updates = rows.filter(r => r.update);
  const installed = rows.filter(r => r.installed);

  // The billboard says one thing: what this app needs. Install, update, or open.
  const action = !featured.installed
    ? `${t('card.install')} ${featured.version}`
    : featured.update ? `${t('card.update')} ${featured.version}` : t('card.open');

  return `
  <div class="page">
    <div class="page-head"><h1>${t('home.title')}</h1></div>
    <p class="page-sub">${t('home.sub')}</p>

    <section class="hero reveal" style="--i:0" data-hero="${featured.id}">
      <img class="art" src="${featured.hero}" alt="" />
      <div class="scrim"></div>
      <button class="nav prev" data-step="-1" aria-label="Previous">‹</button>
      <button class="nav next" data-step="1" aria-label="Next">›</button>
      <div class="words">
        <h2>${featured.title} ${featured.version}</h2>
        <p>${featured.notes ?? featured.subtitle ?? ''}</p>
        <div class="actions">
          <button class="btn primary" ${featured.installed && !featured.update ? `data-open` : `data-install`}="${featured.id}">${action}</button>
        </div>
      </div>
      <div class="dots"><i class="on"></i><i></i><i></i></div>
    </section>

    <section class="section">
      ${sectionHead(t('home.updates'), updates.length)}
      <div class="cards">${updates.map((r, i) => card(r, i)).join('')}</div>
    </section>

    <section class="section">
      ${sectionHead(t('home.installed'), installed.length)}
      <div class="cards">${installed.map((r, i) => card(r, i)).join('')}</div>
    </section>
  </div>`;
}
