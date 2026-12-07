/* Every string in the UI comes from i18n/<lang>.json, and both files carry the same keys.
   A missing key shows its own name rather than an empty space, so a gap is visible in the
   picture instead of quietly disappearing. */
let table = {};
let current = 'en';

export function lang() {
  return current;
}

export async function load(code) {
  current = code === 'ar' ? 'ar' : 'en';
  try {
    const answer = await fetch(`i18n/${current}.json`);
    table = await answer.json();
  } catch {
    table = {};
  }
  return current;
}

export function t(key) {
  return table[key] ?? key;
}
