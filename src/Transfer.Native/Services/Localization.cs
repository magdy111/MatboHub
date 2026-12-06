using System.Collections.Generic;

namespace Transfer.Services;

public enum Lang { Arabic, English }

/// <summary>
/// Every word the window shows, in both languages, in one place. Switching language re-applies
/// the words instead of hunting for them in the tree.
/// </summary>
public static class Localization
{
    public static Lang Current { get; private set; } = Lang.Arabic;
    public static bool IsArabic => Current == Lang.Arabic;
    public static void Set(Lang l) => Current = l;
    public static void Toggle() => Current = IsArabic ? Lang.English : Lang.Arabic;

    static readonly Dictionary<string, (string ar, string en)> Words = new()
    {
        ["app"] = ("نقل.", "Transfer."),
        ["drop"] = ("أفلت الملفات هنا.", "Drop your files here."),
        ["dropSub"] = ("أو اضغط للاختيار. أنقلها بالترتيب، وأتحقق من كل ملف بعد نسخه.",
                       "Or click to choose. They are copied in order, and every file is verified after it is written."),
        ["pick"] = ("اختيار", "Choose"),
        ["pickFiles"] = ("ملفات…", "Files…"),
        ["pickFolder"] = ("مجلد…", "A folder…"),
        ["clear"] = ("مسح", "Clear"),
        ["folder"] = ("مجلد", "folder"),
        ["to"] = ("إلى", "To"),
        ["change"] = ("تغيير", "Change"),
        ["settings"] = ("الإعدادات", "Settings"),
        ["back"] = ("رجوع", "Back"),

        ["logTitle"] = ("سجّل ما يجري في ملف", "Write what happens to a log file"),
        ["logSub"] = ("ملف على جهازك، تقدر تفتحه وتقرأه.", "A file on this PC that you can open and read."),
        ["repTitle"] = ("أرسل تقريرًا عند العطل", "Send a report when something fails"),
        ["repSub"] = ("نوع العطل والمرحلة والأعداد فقط. لا أسماء ملفات ولا مسارات.",
                      "The kind of failure, the stage and the counts only. No file names, no paths."),
        ["verTitle"] = ("تحقّق من كل ملف بعد نسخه", "Verify every file after copying"),
        ["verSub"] = ("يقرأ كل ملف مرة أخرى ويقارن البصمة. أبطأ، وأأمن.",
                      "Reads each file again and compares the fingerprint. Slower, safer."),
        ["pasteTitle"] = ("Ctrl+V داخل المستكشف", "Ctrl+V inside Explorer"),
        ["pasteSub"] = ("يشتغل بمحرك التطبيق بدل نسخ ويندوز، ويتوقف ويستأنف ويتحقق.",
                        "Uses this app's engine instead of Windows copy: it pauses, resumes and verifies."),
        ["pasteOff"] = ("المحرك لسه مش موصول، فالمفتاح متوقف لحد اليوم الخامس.",
                        "The engine is not connected yet, so this stays off until day five."),
        ["menuTitle"] = ("أضف «نقل» لقائمة الزر الأيمن", "Add \"Transfer\" to the right-click menu"),
        ["menuSub"] = ("يفتح التطبيق بالملفات المحددة ويبدأ.", "Opens the app with the selected items and starts."),
        ["parTitle"] = ("الملفات المنقولة في وقت واحد", "Files copied at the same time"),
        ["parSub"] = ("ملف واحد أهدأ للقرص، وأكثر من واحد أسرع في الملفات الصغيرة.",
                      "One file is gentler on the drive; more is faster on many small files."),
    };

    public static string T(string key) =>
        Words.TryGetValue(key, out var w) ? (IsArabic ? w.ar : w.en) : key;

    /// <summary>"عنصر واحد" / "3 عناصر" / "1 item" / "3 items", said properly in both languages.</summary>
    public static string Items(int n) =>
        IsArabic
            ? n == 1 ? "عنصر واحد" : n == 2 ? "عنصران" : $"{n} عناصر"
            : n == 1 ? "1 item" : $"{n} items";

    public static string Folders(int n) =>
        IsArabic
            ? n == 1 ? "مجلد واحد" : n == 2 ? "مجلدان" : $"{n} مجلدات"
            : n == 1 ? "1 folder" : $"{n} folders";
}
