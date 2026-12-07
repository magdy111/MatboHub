import { t } from '../i18n.js';
import { card, sectionHead } from '../components/card.js';

export function render(rows) {
  const updates = rows.filter(r => r.update);
  const installed = rows.filter(r => r.installed);

  return `
  <div class="page">
    <div class="page-head"><h1>${t('apps.title')}</h1></div>
    <p class="page-sub">${t('apps.sub')}</p>

    ${updates.length ? `<section class="section">
      ${sectionHead(t('apps.updates'), updates.length)}
      <div class="cards">${updates.map((r, i) => card(r, i)).join('')}</div>
    </section>` : ''}

    <section class="section">
      ${sectionHead(t('apps.installed'), installed.length)}
      <div class="cards">${installed.map((r, i) => card(r, i)).join('')}</div>
    </section>
  </div>`;
}
