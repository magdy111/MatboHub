/* The shapes the shell hands the UI, and a fallback so the UI can be opened in a plain
   browser while it is being built. The fallback never ships: a shell is always there. */
import { invoke } from './bridge.js';

const art = (id, kind) => `img/${id}-${kind}.png`;

/* One search rule for the whole page: the words a person types have to find an app by its name
   in either language, its one-line description, or its id - so "الناقل" and "transfer" both
   find Transfer. Case and the Arabic diacritics are ignored, because a search box is not a
   spelling test. */
const ARABIC_MARKS = /[\u0610-\u061A\u064B-\u065F\u0670\u06D6-\u06ED\u0640]/g;

export function normalise(text) {
  return String(text ?? '')
    .toLowerCase()
    .replace(ARABIC_MARKS, '')
    .replace(/[\u0622\u0623\u0625\u0627]/g, '\u0627')   // آ أ إ ا are one letter to a reader
    .replace(/\u0649/g, '\u064A')                            // ى and ي
    .replace(/\u0629/g, '\u0647')                            // ة and ه
    .replace(/\s+/g, ' ')
    .trim();
}

export function matches(row, query) {
  const q = normalise(query);
  if (!q) return true;
  const hay = [row.title, row.name, row.nameAr, row.name_ar, row.subtitle, row.subtitleAr, row.id]
    .map(normalise)
    .join(' ');
  return hay.includes(q);
}

export const fallbackRows = [
  {
    id: 'transfer', title: 'Transfer', subtitle: 'Copy, verify, resume',
    icon: art('transfer', '256'), card: art('transfer', 'card'), hero: art('transfer', 'hero'),
    version: '1.0.9', installed: '1.0.7', update: true, size: '121 MB', category: 'Files',
    published: 'Dec 6, 2026', shots: [art('transfer', 'card'), art('transfer', 'hero')],
    history: [{ version: '1.0.9', tag: 'downloaded', date: 'Dec 6, 2026' },
              { version: '1.0.7', tag: 'installed', date: 'Dec 5, 2026' }],
    notes: "# Transfer 1.0.9\n\n## English\n\n- Version 1.0.8 was never added to the catalog: its release step stopped before it got there. 1.0.9 is the same change, so go straight from 1.0.7.\n- A source drive that goes away no longer fails every file one by one. The copy shows a single card for the offline source, waits for the drive to come back (it checks every five seconds, for up to an hour) and carries on from the bytes already copied. Files on other drives keep copying meanwhile.\n\n## العربية\n\n- الإصدار 1.0.8 لم يُضف إلى الفهرس قط: توقفت خطوة إصداره قبل الوصول إلى ذلك. الإصدار 1.0.9 يحمل التغيير نفسه، فالانتقال يكون مباشرة من 1.0.7.\n- لم يعد انقطاع قرص المصدر يُفشل الملفات واحدًا بعد الآخر. تظهر بطاقة واحدة للمصدر المنقطع، وينتظر النقل عودة القرص (يفحصه كل خمس ثوانٍ وحتى ساعة)، ثم يكمل من البايتات التي نُسخت. أما الملفات على الأقراص الأخرى فيستمر نقلها خلال ذلك.\n",
    notesAr: 'لم يعد انقطاع قرص المصدر يُفشل الطابور: ينتظر النقل عودة القرص ثم يكمل من حيث توقّف. الإصدار 1.0.8 لم يُنشر.',
  },
  {
    id: 'project-archiver', title: 'Project Archiver', subtitle: 'Archive and restore',
    icon: art('project-archiver', '256'), card: art('project-archiver', 'card'), hero: art('project-archiver', 'hero'),
    version: '0.2.8', installed: '0.2.6', update: true, size: '119 MB', category: 'Utilities',
    published: 'Dec 6, 2026', shots: [art('project-archiver', 'card'), art('project-archiver', 'hero')],
    history: [{ version: '0.2.8', tag: 'downloaded', date: 'Dec 6, 2026' },
              { version: '0.2.6', tag: 'installed', date: 'Dec 4, 2026' }],
    notes: 'One copy runs at a time, and a second launch asks the running one for its window.',
    notesAr: 'نسخة واحدة تعمل في الوقت نفسه، والتشغيل الثاني يطلب نافذة النسخة العاملة.',
  },
  {
    id: 'video-assets', title: 'Video Assets', subtitle: 'Scenes, notes, media',
    icon: art('video-assets', '256'), card: art('video-assets', 'card'), hero: art('video-assets', 'hero'),
    version: '0.1.6', installed: '0.1.6', update: false, size: '12 MB', category: 'Video',
    published: 'Dec 3, 2026', shots: [art('video-assets', 'card'), art('video-assets', 'hero')],
    history: [{ version: '0.1.6', tag: 'installed', date: 'Dec 3, 2026' }],
    notes: 'The lock is taken before the settings and the index are read.',
    notesAr: 'يُؤخذ القفل قبل قراءة الإعدادات والفهرس.',
  },
  {
    id: 'matbo-hub', title: 'MatboHub', subtitle: 'Every app, one place',
    icon: art('matbohub', '256'), card: art('matbohub', 'card'), hero: art('matbohub', 'hero'),
    version: '0.1.60', installed: '0.1.60', update: false, size: '13 MB', category: 'Utilities',
    published: 'Dec 6, 2026', shots: [art('matbohub', 'card'), art('matbohub', 'hero')],
    history: [{ version: '0.1.60', tag: 'installed', date: 'Dec 6, 2026' }],
    notes: 'The Hub itself: every app, one place.',
    notesAr: 'الهب نفسه: كل التطبيقات في مكان واحد.',
  }
];

export async function rows() {
  try {
    const answer = await invoke('catalog:rows');
    if (Array.isArray(answer?.rows) && answer.rows.length) {
      lastCheck = Number(answer?.checkedAt) || 0;
      return answer.rows;
    }
  } catch { /* no shell: the fallback is what a browser sees */ }
  return fallbackRows;
}

/** When the shell last read the catalog, so the page can say how old the list is. */
export let lastCheck = 0;

export async function settings() {
  try {
    return await invoke('settings:get');
  } catch {
    return { palette: 'matbo', lang: 'en', animation: true };
  }
}

export async function transfers() {
  try {
    return (await invoke('transfer:list'))?.transfers ?? [];
  } catch {
    return [];
  }
}

/* The machine the app page prints under its version card. A browser has no machine to read,
   so the preview shows the same sample rows the approved mockup draws - never a real one. */
export async function facts() {
  try {
    const answer = await invoke('shell:facts');
    if (Array.isArray(answer?.rows) && answer.rows.length) return answer.rows;
  } catch { /* no shell */ }
  return [
    { k: 'os', v: '26.7.3 (25G85)' },
    { k: 'machine', v: 'Mac Pro · Ryzen 5 3600' },
    { k: 'memory', v: '16 GB' },
    { k: 'graphics', v: 'RTX 3050 8 GB' },
    { k: 'hub', v: '0.1.60 · Transfer 1.0.9' }
  ];
}
