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

/** Does this language carry the key? A new failure shows its code rather than nothing. */
export function has(key) {
  return Object.prototype.hasOwnProperty.call(table, key);
}

/** A field the catalog may carry in both languages: Arabic wins when this page is Arabic and
    the app really has an Arabic line, so a missing translation falls back rather than blanks. */
export function both(english, arabic) {
  return current === 'ar' && typeof arabic === 'string' && arabic.trim() ? arabic : (english ?? '');
}

/** A line built from a key with its holes filled: tf('toast_installing', { name, version }).
    Filling a key keeps the word order of the language, which joining two strings never does. */
export function tf(key, vars = {}) {
  return t(key).replace(/\{(\w+)\}/g, (whole, name) =>
    Object.prototype.hasOwnProperty.call(vars, name) ? String(vars[name]) : whole);
}
