/* The shapes the shell hands the UI, and a fallback so the UI can be opened in a plain
   browser while it is being built. The fallback never ships: a shell is always there. */
import { invoke } from './bridge.js';

const art = (id, kind) => `img/${id}-${kind}.png`;

export const fallbackRows = [
  {
    id: 'transfer', title: 'Transfer', subtitle: 'Copy, verify, resume',
    icon: art('transfer', '256'), card: art('transfer', 'card'), hero: art('transfer', 'hero'),
    version: '1.0.9', installed: '1.0.7', update: true, size: '121 MB', category: 'Files',
    notes: 'A source drive that goes away no longer fails the whole queue: the copy waits for it, then carries on. 1.0.8 was skipped.',
    notesAr: 'لم يعد انقطاع قرص المصدر يُفشل الطابور: ينتظر النقل عودة القرص ثم يكمل من حيث توقّف. الإصدار 1.0.8 لم يُنشر.',
  },
  {
    id: 'project-archiver', title: 'Project Archiver', subtitle: 'Archive and restore',
    icon: art('project-archiver', '256'), card: art('project-archiver', 'card'), hero: art('project-archiver', 'hero'),
    version: '0.2.8', installed: '0.2.6', update: true, size: '119 MB', category: 'Utilities',
    notes: 'One copy runs at a time, and a second launch asks the running one for its window.',
    notesAr: 'نسخة واحدة تعمل في الوقت نفسه، والتشغيل الثاني يطلب نافذة النسخة العاملة.',
  },
  {
    id: 'video-assets', title: 'Video Assets', subtitle: 'Scenes, notes, media',
    icon: art('video-assets', '256'), card: art('video-assets', 'card'), hero: art('video-assets', 'hero'),
    version: '0.1.6', installed: '0.1.6', update: false, size: '12 MB', category: 'Video',
    notes: 'The lock is taken before the settings and the index are read.',
    notesAr: 'يُؤخذ القفل قبل قراءة الإعدادات والفهرس.',
  },
  {
    id: 'matbo-hub', title: 'MatboHub', subtitle: 'Every app, one place',
    icon: art('matbohub', '256'), card: art('matbohub', 'card'), hero: art('matbohub', 'hero'),
    version: '0.1.60', installed: '0.1.60', update: false, size: '13 MB', category: 'Utilities',
    notes: 'The Hub itself: every app, one place.',
    notesAr: 'الهب نفسه: كل التطبيقات في مكان واحد.',
  }
];

export async function rows() {
  try {
    const answer = await invoke('catalog:rows');
    if (Array.isArray(answer?.rows) && answer.rows.length) return answer.rows;
  } catch { /* no shell: the fallback is what a browser sees */ }
  return fallbackRows;
}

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
