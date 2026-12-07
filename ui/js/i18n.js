/* Two dictionaries, one shape. Arabic is written by a person, not translated word
   for word, and every key exists in both files. */
let strings = {};
let lang = 'en';

export async function load(next) {
  lang = next === 'ar' ? 'ar' : 'en';
  const response = await fetch(`i18n/${lang}.json`);
  strings = await response.json();
  document.documentElement.lang = lang;
}

export const t = (key, fallback = '') => strings[key] ?? fallback ?? key;
export const language = () => lang;
