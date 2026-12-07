using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ProjectArchiver.Services;

/// <summary>
/// Every word the window shows, in the two languages the old build shipped. Arabic is the default
/// because that is what he uses; the choice is remembered in settings.json, where the native
/// dialogs read it too.
/// </summary>
public static class Words
{
    private static string _lang = "ar";

    public static string Lang
    {
        get => _lang;
        set => _lang = value == "en" ? "en" : "ar";
    }

    public static bool Rtl => _lang == "ar";

    private static readonly Dictionary<string, (string Ar, string En)> Map = new()
    {
        ["app"] = ("أرشيف المشاريع", "Project Archiver"),
        ["brand"] = ("Project Archiver", "Project Archiver"),
        ["subtitle"] = ("أرشيف مشروعك مع الوسائط التي يستخدمها فقط.", "Archive your project with the media it uses, and nothing else."),
        ["archive"] = ("أرشفة", "Archive"),
        ["restore"] = ("استعادة", "Restore"),
        ["settings"] = ("الإعدادات", "Settings"),
        ["project"] = ("المشروع", "Project"),
        ["archiveFile"] = ("الأرشيف", "Archive"),
        ["folder"] = ("مجلد الاستعادة", "Restore folder"),
        ["chooseProject"] = ("اختر المشروع", "Choose the project"),
        ["chooseArchive"] = ("اختر الأرشيف", "Choose the archive"),
        ["chooseFolder"] = ("اختر المجلد", "Choose the folder"),
        ["startArchive"] = ("ابدأ الأرشفة", "Start archiving"),
        ["startRestore"] = ("ابدأ الاستعادة", "Start restoring"),
        ["beforeCopy"] = ("قبل النسخ", "Before you copy"),
        ["files"] = ("الملفات", "Files"),
        // After a number the noun drops its article: "6 ملفات", never "6 الملفات".
        ["filesCount"] = ("ملفات", "files"),
        ["missing"] = ("مفقودة", "Missing"),
        ["notUsed"] = ("غير مستخدمة", "Not used"),
        ["size"] = ("الحجم", "Size"),
        ["estimate"] = ("الوقت المتوقع", "Estimated"),
        ["unitSeconds"] = ("ث", "s"),
        ["unitMinutes"] = ("د", "m"),
        ["unitHours"] = ("س", "h"),
        ["recent"] = ("آخر الأرشفات", "Recent archives"),
        ["notChosen"] = ("لم تختر شيئاً بعد", "Nothing chosen yet"),
        ["ready"] = ("جاهز", "Ready"),
        ["running"] = ("جارٍ العمل", "Working"),
        ["done"] = ("تم", "Done"),
        ["failed"] = ("فشل", "Failed"),
        ["nothingToDo"] = ("اختر المشروع ومجلد الحفظ أولاً.", "Choose the project and where to save it first."),
        ["keepOriginal"] = ("الاستعادة تعيد كتابة مسارات المشروع إلى المجلد الجديد، وتحفظ الأصل دون تعديل.", "A restore rewrites the project's paths to the new folder and keeps the original untouched."),
        ["conflicts"] = ("هناك ملفات موجودة في المجلد. لن يُكتب فوقها شيء حتى تختار.", "Files are already in that folder. Nothing is written over them until you choose."),
        ["conflictKeepBoth"] = ("أبقِ الاثنين", "Keep both"),
        ["conflictReplace"] = ("استبدل", "Replace"),
        ["verify"] = ("تحقق من كل ملف بعد النسخ", "Verify every file after copying"),
        ["log"] = ("سجّل التشخيص", "Keep a diagnostic log"),
        ["autoReport"] = ("أرسل تقريراً عند الفشل", "Send a report when a run fails"),
        ["language"] = ("English", "العربية"),
        ["about"] = ("عن التطبيق", "About"),
        ["version"] = ("الإصدار", "Version"),
        ["nothingSelected"] = ("لم يتم اختيار شيء", "Nothing selected"),
        ["protect"] = ("احمِ الأرشيف بكلمة مرور", "Protect the archive with a password"),
        ["password"] = ("كلمة المرور", "Password"),
        ["passwordNote"] = ("لن تُحفظ كلمة المرور. بدونها لا يمكن فتح الأرشيف، لا نحن ولا أنت.", "The password is not saved anywhere. Without it the archive cannot be opened, not by us and not by you."),
        ["passwordPrompt"] = ("كلمة مرور الأرشيف", "The archive's password"),
        ["passwordWrong"] = ("كلمة المرور لا تفتح هذا الأرشيف، أو أن الملف تالف.", "That password does not open this archive, or the file is damaged."),
        ["passwordEmpty"] = ("اكتب كلمة مرور أولاً، أو ألغِ الخيار.", "Type a password first, or untick the option."),
        ["encryptedNote"] = ("أرشيف محمي بكلمة مرور.", "A password-protected archive."),

        // The drop target, the beta mark and the beta warning: the three things the old window
        // put in front of him before a single file was chosen.
        ["drop"] = ("اسحب ملف المشروع إلى هنا، أو انقر للاختيار (Premiere Pro، After Effects، DaVinci Resolve)",
                    "Drag the project file here, or click to choose (Premiere Pro, After Effects, DaVinci Resolve)"),
        ["beta"] = ("تجريبي", "beta"),
        ["betaLine"] = ("تجريبي: اعمل على نسخة من المشروع.", "Beta: work on a copy of the project."),

        // Compression, in the three steps the old build offered and the engine already takes.
        ["comp"] = ("الضغط", "Compression"),
        ["compStore"] = ("بلا ضغط", "Store"),
        ["compBalanced"] = ("متوازن", "Balanced"),
        ["compSmallest"] = ("أصغر حجم", "Smallest"),
        ["compNote"] = ("تقدير المساحة يبقى على الحجم قبل الضغط، فيكون أكبر من الحاجة.",
                        "The space estimate stays on the uncompressed size, so it is larger than you will need."),

        // What the scan found, file by file, and the two facts about it the old window showed.
        ["found"] = ("ما وُجد", "What was found"),
        ["present"] = ("موجود", "found"),
        ["moreFiles"] = ("و{0} ملفاً آخر", "and {0} more"),
        ["keepMissNote"] = ("المقاطع المفقودة تُسجَّل في تقرير الأرشيف ولا تُنسخ، ويظهر عددها بعد الاستعادة.",
                            "Missing clips are listed in the archive report and not copied; the restore tells you how many there are."),
        ["unreadNote"] = ("{0} مقطع في مكتبة الوسائط لم تُقرأ مساراته.", "{0} clips in the media library had no readable path."),
        ["unsupportedNote"] = ("{0} من ملفات الوسائط لا يمكن لهذا الإصدار قراءتها، وتُذكر في التقرير.",
                               "{0} media files cannot be read by this build and are listed in the report."),
        ["notFollowedNote"] = ("لم تُتبع {0} ملفات.", "{0} files were not followed."),
        ["archiveBad"] = ("تعذّرت قراءته", "Could not be read"),
        ["checkHint"] = ("يتحقق من كل ملف داخل الأرشيف بمقارنة بصمته، للأرشيف الذي بقي على قرص سنة.",
                         "Checks every file inside the archive against its hash, for an archive that has sat on a drive for a year."),
        ["archNone"] = ("لا توجد أرشفات بعد. أنشئ أرشيفاً أو اختر ملفاً بالزر أدناه.",
                        "No archives yet. Make one, or choose a file with the button below."),

        // The About page: the same per-format statements the old build showed, because they are
        // the honest ones and they are still true of this engine.
        ["aboutBlurb"] = ("أرشيف المشاريع يأخذ المشروع مع الوسائط التي يستخدمها فقط، ويعيده إلى مجلد جديد عند الحاجة، دون أن يمسّ الأصل.",
                          "Project Archiver takes a project with the media it uses, and puts it back together in a new folder when it is needed, without touching the original."),
        ["aboutFormats"] = ("ما جُرِّب فعلاً في كل صيغة", "What has actually been tried, per format"),
        ["vPrproj"] = ("Premiere Pro: قُرئت ملفات مشاريع حقيقية، وجُرّب النسخ والتحقق وإعادة الربط على ملف حقيقي منها. لم يُفتح أي مشروع في Premiere نفسه.",
                        "Premiere Pro: real project files were read, and copy, verify and relink were tried on one real file. No project was opened inside Premiere itself."),
        ["vAep"] = ("After Effects: قُرئ نحو 400 ملف حقيقي، وطابق ما عُدّ مستخدمًا قارئًا مستقلًا في كل الملفات عدا تسلسلات الصور التي لا تُتبع. أُعيد ربط 50 ملفًا وقُرئت من جديد بالقارئ المستقل. لم يُفتح أي مشروع في After Effects نفسه.",
                    "After Effects: about 400 real files were read, and the used count matched an independent reader in every file except image sequences, which are not followed. 50 files were relinked and read again with the independent reader. No project was opened inside After Effects itself."),
        ["vAepx"] = ("‎.aepx: جُرّب على ملف صنعناه فقط، ولم يتوفر ملف ‎.aepx حقيقي. استخدمه على نسخة.",
                     ".aepx: tried only on a file we made; no real .aepx was available. Use it on a copy."),
        ["vDrp"] = ("DaVinci Resolve: قُرئ ملف حقيقي من Resolve 21.1.1، والمشروع لا يُعدَّل. لم يُجرَّب مع Resolve نفسه، ولا مع مشاريع كبيرة فيها فيديو.",
                    "DaVinci Resolve: a real project from Resolve 21.1.1 was read, and the project is never modified. Not tried with Resolve itself, nor with large projects that carry video."),
    };

    public static string T(string key) =>
        Map.TryGetValue(key, out var v) ? (Rtl ? v.Ar : v.En) : key;

    /// <summary>The same lookup with one number in it, in the order each language puts it.</summary>
    public static string T(string key, object one) => string.Format(T(key), one);

    /// <summary>Sets the direction and the typeface on a page or a frame, so everything under it follows.</summary>
    public static void Style(Control control)
    {
        control.FlowDirection = Rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        var key = Rtl ? "ArabicFont" : "AppFont";
        if (Application.Current.Resources.TryGetValue(key, out var font) && font is FontFamily family)
            control.FontFamily = family;
    }

    public static void Save()
    {
        try { Core.AppLog.SetSettings(s => s.Lang = Lang); }
        catch { /* a language that cannot be saved is still the language of this session */ }
    }
}
