// The words the native side shows on its own: dialog titles, the window title, the tray menu
// and the finish notifications. The window's language lives in the UI's localStorage, which
// main.js cannot read, so the UI writes it to settings and these follow it.
'use strict';

const T = {
  ar: {
    project: 'اختيار ملف المشروع', save: 'حفظ الأرشيف', zip: 'اختيار الأرشيف', dir: 'اختيار المجلد',
    window: 'أرشيف المشاريع',
    trayShow: 'فتح أرشيف المشاريع', trayQuit: 'إغلاق',
    trayHintTitle: 'أرشيف المشاريع ما زال يعمل',
    trayHintBody: 'يبقى التطبيق في شريط المهام حتى ينتهي ما يفعله. لإغلاقه، انقر بزر الفأرة الأيمن على أيقونته في الشريط.',
    archDone: 'اكتمل الأرشيف', restDone: 'اكتملت الاستعادة', stopped: 'توقفت العملية',
    archBody: '{name} — {n} ملفاً', restBody: '{n} ملفاً في {folder}', failBody: '{m}'
  },
  en: {
    project: 'Choose the project file', save: 'Save the archive', zip: 'Choose the archive', dir: 'Choose the folder',
    window: 'Project Archiver',
    trayShow: 'Open Project Archiver', trayQuit: 'Quit',
    trayHintTitle: 'Project Archiver is still running',
    trayHintBody: 'It stays in the tray until the operation finishes. To quit, right-click its icon in the tray.',
    archDone: 'Archive finished', restDone: 'Restore finished', stopped: 'The operation stopped',
    archBody: '{name} — {n} files', restBody: '{n} files in {folder}', failBody: '{m}'
  }
};

const langOf = s => (s && s.lang === 'en' ? 'en' : 'ar');
const titles = s => T[langOf(s)];
const words = s => T[langOf(s)];
const fill = (s, o) => String(s || '').replace(/\{(\w+)\}/g, (_, k) => (o[k] == null ? '' : o[k]));

module.exports = { titles, words, langOf, fill, T };
