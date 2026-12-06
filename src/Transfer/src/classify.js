'use strict';
const path = require('path');
// Every failure becomes one cause, one sentence saying what will happen, and one action.
// Transient causes are retried automatically; decision causes wait for the user's click.
// Nothing here touches the source file. Ever.

const CAUSES = {
  'in-use': {
    transient: true, retries: 3, waitMs: 20000,
    ar: { cause: 'مفتوح في برنامج آخر', what: 'سأعيد المحاولة ثلاث مرات، بين كل محاولة عشرون ثانية.', approve: 'موافق، أعد المحاولة' },
    en: { cause: 'Open in another program', what: 'I will try three more times, twenty seconds apart.', approve: 'Retry now' }
  },
  'drive-offline': {
    transient: true, retries: 0, waitMs: 30000,
    ar: { cause: 'القرص غير متصل', what: 'سأنتظر عودة القرص ثم أكمل من حيث توقفت.', approve: 'موافق، انتظر القرص' },
    en: { cause: 'Drive not connected', what: 'I will wait for the drive, then carry on from where it stopped.', approve: 'Wait for the drive' }
  },
  permission: {
    transient: false, action: 'retry', thenSkip: true,
    ar: { cause: 'صلاحية مرفوضة', what: 'سأعيد المحاولة مرة واحدة، وإن رُفضت مرة أخرى سأتخطى هذا الملف وأكمل.', approve: 'موافق، أعد المحاولة' },
    en: { cause: 'Permission refused', what: 'I will try once more, and skip this file and carry on if it is refused again.', approve: 'Retry once' }
  },
  space: {
    transient: false, action: 'skip',
    ar: { cause: 'المساحة لا تكفي', what: 'سأتخطى الملفات التي لا تكفي لها المساحة وأكمل الباقي، وما نُقل يبقى كما هو.', approve: 'موافق، تخطَّ وأكمل' },
    en: { cause: 'Not enough space', what: 'I will skip the files that no longer fit and finish the rest; what was copied stays.', approve: 'Skip and carry on' }
  },
  'name-length': {
    transient: false, action: 'shorten',
    ar: { cause: 'الاسم أطول من المسموح', what: 'سأقصّر أسماء الملفات والمجلدات حتى يصير المسار كله في حدود المسموح وأكمل. الأسماء في المصدر لا تتغير.', approve: 'موافق، قصّر الاسم',
          many: { cause: 'الأسماء أطول من المسموح', what: 'سأقصّر أسماء الملفات والمجلدات حتى تصير المسارات كلها في حدود المسموح وأكمل. الأسماء في المصدر لا تتغير.' } },
    en: { cause: 'Name is too long', what: 'I will shorten the file and folder names until the whole path fits, and carry on. The names at the source are not touched.', approve: 'Shorten and carry on',
          many: { cause: 'Names are too long', what: 'I will shorten the file and folder names until every path fits, and carry on. The names at the source are not touched.' } }
  },
  'source-offline': {
    transient: false, action: 'retry',
    ar: { cause: 'قرص المصدر غير متصل', what: 'سأنتظر عودة قرص المصدر ثم أكمل من حيث توقفت. الملفات من الأقراص الأخرى تُنسخ في الأثناء.', approve: 'موافق، انتظر قرص المصدر',
          many: { cause: 'قرص المصدر غير متصل', what: 'سأنتظر عودة قرص المصدر ثم أكمل من حيث توقفت. الملفات من الأقراص الأخرى تُنسخ في الأثناء.' } },
    en: { cause: 'Source drive not connected', what: 'I will wait for the source drive, then carry on from where it stopped. Files from other drives keep copying meanwhile.', approve: 'Wait for the source drive',
          many: { cause: 'Source drive not connected', what: 'I will wait for the source drive, then carry on from where it stopped. Files from other drives keep copying meanwhile.' } }
  },
  'source-gone': {
    transient: false, action: 'retry', thenSkip: true,
    ar: { cause: 'الملف اختفى من المصدر', what: 'سأعيد المحاولة، وإن لم يعد سأتخطاه وأكمل.', approve: 'موافق، أعد المحاولة',
          many: { cause: 'ملفات اختفت من المصدر', what: 'سأعيد المحاولة، وإن لم تعد سأتخطاها وأكمل.' } },
    en: { cause: 'File is gone from the source', what: 'I will try again, and skip it if it does not come back.', approve: 'Retry',
          many: { cause: 'Files are gone from the source', what: 'I will try again, and skip the ones that do not come back.' } }
  },
  conflict: {
    transient: false, action: 'keep-both',
    ar: { cause: 'يوجد ملف بالاسم نفسه', what: 'سأحفظ النسختين: الموجود يبقى كما هو، والجديد يأخذ اسمًا ثانيًا.', approve: 'موافق، احفظ النسختين',
          many: { cause: 'توجد ملفات بالاسم نفسه', what: 'سأحفظ النسختين لكل ملف: الموجود يبقى كما هو، والجديد يأخذ اسمًا ثانيًا.' } },
    en: { cause: 'A file with this name exists', what: 'I will keep both: the existing file stays, the new one gets a second name.', approve: 'Keep both',
          many: { cause: 'Files with these names exist', what: 'I will keep both for each file: the existing file stays, the new one gets a second name.' } }
  },
  hash: {
    transient: false, action: 'retry',
    ar: { cause: 'النسخة لم تطابق الأصل', what: 'سأمسح النسخة الناقصة وأعيد نسخ هذا الملف من أوله.', approve: 'موافق، أعد النسخ',
          many: { cause: 'نسخ لم تطابق الأصل', what: 'سأمسح النسخ الناقصة وأعيد نسخ هذه الملفات من أولها.' } },
    en: { cause: 'Copy did not match the original', what: 'I will delete the incomplete copy and copy this file again from the start.', approve: 'Copy again',
          many: { cause: 'Copies did not match the original', what: 'I will delete the incomplete copies and copy these files again from the start.' } }
  },
  io: {
    transient: true, retries: 2, waitMs: 5000,
    ar: { cause: 'خطأ في القرص', what: 'سأعيد المحاولة مرتين، ثم أتخطاه وأكمل.', approve: 'موافق، أعد المحاولة' },
    en: { cause: 'Disk error', what: 'I will try twice more, then skip it and carry on.', approve: 'Retry' }
  },
  unknown: {
    transient: false, action: 'retry', thenSkip: true,
    ar: { cause: 'خطأ غير معروف', what: 'سأعيد المحاولة مرة واحدة، وإن تكرر أتخطاه وأكمل.', approve: 'موافق، أعد المحاولة' },
    en: { cause: 'Unknown error', what: 'I will try once more, and skip it if it happens again.', approve: 'Retry' }
  }
};

const BY_CODE = {
  EBUSY: 'in-use', ETXTBSY: 'in-use',
  EACCES: 'permission', EPERM: 'permission',
  ENOSPC: 'space', EDQUOT: 'space',
  ENAMETOOLONG: 'name-length',
  ENOENT: 'source-gone', ENOTDIR: 'source-gone',
  ENOTCONN: 'drive-offline', ENODEV: 'drive-offline', UNKNOWN_DRIVE: 'drive-offline',
  EEXIST: 'conflict',
  EIO: 'io', EMFILE: 'io'
};

// The same error means different things on the two ends of a copy. A file that is gone
// from the destination side is the drive or the folder going away, not the source file.
function causeAt(err, destRoot) {
  const c = causeOf(err);
  if (c !== 'source-gone' || !err || !err.path || !destRoot) return c;
  const inside = path.resolve(err.path).startsWith(path.resolve(destRoot) + path.sep);
  return inside ? 'drive-offline' : c;
}

// Windows answers ENOENT for a path that is only too long, so a file whose name pushes the
// whole path past the limit looked exactly like a file that was gone - and the card sent him
// looking for a drive that was plugged in all along.
const MAX_PATH = 260;

function causeOf(err) {
  if (!err) return 'unknown';
  if (err.cause && CAUSES[err.cause]) return err.cause;
  const byCode = BY_CODE[String(err.code || '')] || 'unknown';
  if ((byCode === 'source-gone' || byCode === 'drive-offline') && err.path && String(err.path).length >= MAX_PATH) return 'name-length';
  return byCode;
}

// The sentence the user reads. `lang` is 'ar' or 'en'. `n` is how many files the card
// covers, so one card for a disconnected drive reads as many files, not one.
function proposal(err, lang, n) {
  const key = causeOf(err), d = CAUSES[key], side = lang === 'en' ? 'en' : 'ar';
  const one = d[side];
  const t = (n > 1 && one.many) ? Object.assign({}, one, one.many) : one;
  return {
    cause: key, transient: !!d.transient, retries: d.retries || 0, waitMs: d.waitMs || 0,
    action: d.action || 'retry', label: t.cause, what: t.what, approve: t.approve
  };
}

// A one-line cause for the report and the log. No paths, no names.
function summaryOf(err) {
  const p = proposal(err, 'en');
  return p.cause + (err && err.code ? ' (' + String(err.code).slice(0, 20) + ')' : '');
}

module.exports = { CAUSES, causeOf, causeAt, proposal, summaryOf, MAX_PATH };
