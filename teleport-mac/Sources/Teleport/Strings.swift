import Foundation

/// كل النصوص في مكان واحد — عربي فصحى افتراضيًا وإنجليزي بنفس المفاتيح.
struct L {
    let isArabic: Bool
    init(_ code: String) { isArabic = (code == "ar") }

    var appName: String { isArabic ? "تيليبورت" : "Teleport" }
    var to: String { isArabic ? "إلى" : "To" }
    var speedNow: String { isArabic ? "السرعة الآن" : "Current speed" }
    var files: String { isArabic ? "الملفات" : "Files" }
    var waiting: String { isArabic ? "في الانتظار" : "Waiting" }
    var done: String { isArabic ? "تم" : "Done" }
    var failed: String { isArabic ? "فشل" : "Failed" }
    var pause: String { isArabic ? "إيقاف مؤقت" : "Pause" }
    var resume: String { isArabic ? "استئناف" : "Resume" }
    var cancel: String { isArabic ? "إلغاء" : "Cancel" }
    var chooseFiles: String { isArabic ? "اختيار ملفات" : "Choose files" }
    var dropHere: String { isArabic ? "اسحب الملفات أو المجلدات هنا" : "Drop files or folders here" }
    var dropSub: String { isArabic ? "نقل ونسخ على نفس الجهاز · يكمل بعد القطع\nوملف فاشل مايوقفش الباقي"
                                   : "Copy and move on this Mac · resumes after a break\none failed file never stops the rest" }
    var or: String { isArabic ? "أو" : "or" }
    var lastDestination: String { isArabic ? "آخر وجهة" : "Last destination" }
    var desktop: String { isArabic ? "سطح المكتب" : "Desktop" }
    var downloads: String { isArabic ? "التنزيلات" : "Downloads" }
    var openDestination: String { isArabic ? "فتح الوجهة" : "Open destination" }
    var miniBar: String { isArabic ? "الشريط المصغّر" : "Mini bar" }
    var miniBarClosed: String { isArabic ? "الشريط المصغّر: مغلق" : "Mini bar: off" }
    var startAtLogin: String { isArabic ? "يعمل مع بدء التشغيل" : "Start at login" }
    var log: String { isArabic ? "السجل" : "Log" }
    var about: String { isArabic ? "عن التطبيق" : "About" }
    var quit: String { isArabic ? "إنهاء" : "Quit" }
    var settings: String { isArabic ? "الإعدادات" : "Settings" }
    var remaining: String { isArabic ? "باقي" : "left" }
    var of: String { isArabic ? "من" : "of" }
    var filesWord: String { isArabic ? "ملفًا" : "files" }
    var paused: String { isArabic ? "متوقف مؤقتًا" : "Paused" }
    var doneAll: String { isArabic ? "تم النقل" : "Transfer complete" }
    var waitingForFiles: String { isArabic ? "مفيش ملفات لسه" : "No files yet" }
    var suggestedFix: String { isArabic ? "المقترح" : "Suggested fix" }
    var applyFix: String { isArabic ? "تطبيق الإصلاح" : "Apply fix" }
    var skip: String { isArabic ? "تخطّي الملف" : "Skip file" }
    var otherFolder: String { isArabic ? "اختيار مجلد آخر" : "Choose another folder" }
    var continueAnyway: String { isArabic ? "باقي الملفات مكملة عادي — ملف فاشل مايوقفش الطابور"
                                        : "The rest keep going — one failed file never stops the queue" }
    var noSpace: String { isArabic ? "المساحة غير كافية في الوجهة" : "Not enough space at the destination" }
    var move: String { isArabic ? "نقل" : "Move" }
    var copy: String { isArabic ? "نسخ" : "Copy" }
    var browse: String { isArabic ? "اختيار وجهة" : "Choose destination" }
    var chooseDestination: String { isArabic ? "اختيار وجهة" : "Choose destination" }
    var language: String { isArabic ? "اللغة" : "Language" }
    var arabic: String { isArabic ? "العربية" : "Arabic" }
    var english: String { isArabic ? "الإنجليزية" : "English" }

    func filesCount(_ done: Int, _ total: Int) -> String {
        isArabic ? "\(done) من \(total) ملفًا" : "\(done) of \(total) files"
    }
    func eta(_ seconds: Int) -> String {
        if seconds <= 0 { return isArabic ? "—" : "—" }
        let m = seconds / 60, s = seconds % 60
        if m > 0 { return isArabic ? "باقي \(m) د \(s) ث" : "\(m)m \(s)s left" }
        return isArabic ? "باقي \(s) ثانية" : "\(s)s left"
    }
}
