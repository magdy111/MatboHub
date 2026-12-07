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
        ["missing"] = ("مفقودة", "Missing"),
        ["notUsed"] = ("غير مستخدمة", "Not used"),
        ["size"] = ("الحجم", "Size"),
        ["estimate"] = ("الوقت المتوقع", "Estimated"),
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
        ["verify"] = ("تحقق من الأرشيف بعد كتابته", "Verify the archive after writing it"),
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
    };

    public static string T(string key) =>
        Map.TryGetValue(key, out var v) ? (Rtl ? v.Ar : v.En) : key;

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
