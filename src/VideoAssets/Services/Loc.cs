using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace VideoAssets.Services;

/// <summary>
/// Every word the app shows, in English and in Arabic (fusha). The English sentence is the
/// key, so code and XAML keep reading as they did and a missing translation shows English
/// instead of a blank. Static texts in XAML are switched by Apply, which walks the page.
/// </summary>
public static class Loc
{
    public static bool IsArabic { get; private set; }

    public static FlowDirection Direction => IsArabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    public static event EventHandler? Changed;

    public static void Load()
    {
        IsArabic = string.Equals(Workspace.Settings.Language, "ar", StringComparison.OrdinalIgnoreCase);
        Log.Info("Language: " + (IsArabic ? "Arabic" : "English"));
    }

    public static void Set(bool arabic)
    {
        if (IsArabic == arabic) return;
        IsArabic = arabic;
        Workspace.Settings.Language = arabic ? "ar" : "en";
        Workspace.Save();
        Log.Info("Language: switched to " + (arabic ? "Arabic" : "English"));
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void Toggle() => Set(!IsArabic);

    /// <summary>
    /// A scene name is the folder's own name, so it stays as it is. "Unsorted" is the one
    /// name the app makes up itself, and that one follows the language.
    /// </summary>
    public static string Scene(string key) => key == "Unsorted" ? T("Unsorted") : key;

    public static string T(string english)
    {
        if (string.IsNullOrEmpty(english)) return english;
        return IsArabic && Words.TryGetValue(english, out var ar) ? ar : english;
    }

    public static string F(string english, params object[] args)
    {
        try
        {
            return string.Format(T(english), args);
        }
        catch (FormatException)
        {
            return english;
        }
    }

    /// <summary>Switches every known text under this element to the current language.</summary>
    public static void Apply(DependencyObject root)
    {
        try
        {
            if (root is FrameworkElement fe) fe.FlowDirection = Direction;
            Walk(root);
        }
        catch (Exception ex)
        {
            Log.Warn($"Language: the page text could not be applied ({ex.Message})");
        }
    }

    private static void Walk(DependencyObject node)
    {
        // Lists hold his own data (scene and file names); those are never translated.
        if (node is ListViewBase or ItemsRepeater) return;

        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++) Walk(VisualTreeHelper.GetChild(node, i));

        switch (node)
        {
            case TextBlock block:
                block.Text = Swap(block.Text);
                break;
            case ContentControl { Content: string text } control when node is Button or ToggleButton:
                control.Content = Swap(text);
                break;
            case TextBox box:
                box.PlaceholderText = Swap(box.PlaceholderText);
                break;
        }
    }

    private static string Swap(string current)
    {
        if (string.IsNullOrEmpty(current)) return current;
        string? english = Words.ContainsKey(current) ? current : (Back.TryGetValue(current, out var en) ? en : null);
        return english is null ? current : T(english);
    }

    private static readonly Dictionary<string, string> Back =
        Words_().GroupBy(p => p.Value).ToDictionary(g => g.Key, g => g.First().Key);

    private static readonly Dictionary<string, string> Words = Words_().ToDictionary(p => p.Key, p => p.Value);

    private static IEnumerable<KeyValuePair<string, string>> Words_()
    {
        var list = new (string en, string ar)[]
        {
            // the rail and the top bar
            ("Scenes", "المشاهد"),
            ("Notes", "الملاحظات"),
            ("Favourites", "المفضلة"),
            ("Used", "المستخدمة"),
            ("Settings", "الإعدادات"),
            ("Search this project", "ابحث في هذا المشروع"),
            ("+  Add folder", "+  إضافة مجلد"),
            ("Language", "اللغة"),

            // scenes page
            ("Sort: shot", "الترتيب: حسب اللقطة"),
            ("Sort: name", "الترتيب: حسب الاسم"),
            ("Read the folder again", "إعادة قراءة المجلد"),
            ("Choose a folder to start", "اختر مجلدًا للبدء"),
            ("Point it at a project folder. It reads what is inside, groups the media by scene, and keeps a note and a favourite on anything you like. Big folders index in the background, so the window stays usable while it works.",
             "وجّه التطبيق إلى مجلد مشروع. يقرأ ما بداخله، ويجمع الوسائط بحسب المشهد، ويحفظ ملاحظةً وتفضيلًا لأي ملف تشاء. تُفهرَس المجلدات الكبيرة في الخلفية، فتبقى النافذة قابلة للاستخدام أثناء العمل."),
            ("Choose a folder", "اختيار مجلد"),
            ("What it does", "ما الذي يفعله التطبيق"),
            ("Read-only: nothing in your folder is renamed, moved or deleted.", "للقراءة فقط: لا يُعاد تسمية أي شيء في مجلدك ولا يُنقل ولا يُحذف."),
            ("The index, notes and favourites live in your own AppData folder, not in the folder you pick.", "يُحفظ الفهرس والملاحظات والمفضلة في مجلد AppData الخاص بك، لا في المجلد الذي تختاره."),
            ("No account, no sync, no upload. It reads the folder and remembers.", "لا حساب ولا مزامنة ولا رفع. يقرأ المجلد ويتذكّر."),
            ("The folder for this project is not where it was", "مجلد هذا المشروع ليس في مكانه السابق"),
            ("The folder for \"{0}\" is not where it was", "مجلد «{0}» ليس في مكانه السابق"),
            ("this project", "هذا المشروع"),
            ("It was last read at this path:", "قُرئ آخر مرة من هذا المسار:"),
            ("If you renamed or moved it, point the app at it again: the notes, scripts and favourites you made stay, because they live with the project, not with the path.",
             "إذا غيّرت اسمه أو نقلته فوجّه التطبيق إليه من جديد. تبقى الملاحظات والنصوص والمفضلة، لأنها محفوظة مع المشروع لا مع المسار."),
            ("Locate the folder", "تحديد موقع المجلد"),
            ("Remove from the list", "إزالة من القائمة"),
            ("This scene has no media in it yet.", "لا توجد وسائط في هذا المشهد بعد."),
            ("Nothing here yet", "لا شيء هنا بعد"),
            ("This folder has no media in it.", "لا توجد وسائط في هذا المجلد."),
            ("Script", "النص"),
            ("Edit", "تحرير"),
            ("Done", "تم"),
            ("Note", "ملاحظة"),
            ("What this scene is for, what to use, what to avoid", "الغرض من هذا المشهد، وما يُستخدم فيه، وما يُتجنَّب"),
            ("Saved automatically", "يُحفظ تلقائيًا"),
            ("{0} of {1} items match", "يطابق {0} من أصل {1} عنصرًا"),
            ("{0} variants", "{0} نسخ"),
            ("Remove from favourites", "إزالة من المفضلة"),
            ("Add to favourites", "إضافة إلى المفضلة"),
            ("Clear the used mark", "مسح علامة الاستخدام"),
            ("Mark as used", "وضع علامة مستخدم"),
            ("Open in its folder", "فتح في مجلده"),
            ("Copy the path", "نسخ المسار"),
            ("Close", "إغلاق"),
            ("Previous", "السابق"),
            ("Next", "التالي"),

            // one card, big
            ("Clip", "مقطع"),
            ("Still", "صورة"),
            ("This file could not be opened.", "تعذّر فتح هذا الملف."),
            ("It plays here. Left and right move through the scene, Esc closes.", "يُشغَّل هنا. السهمان الأيسر والأيمن يتنقلان في المشهد، وEsc يغلق."),
            ("Ctrl + scroll or pinch to zoom, double-click to zoom in, Esc closes.", "Ctrl مع التمرير أو اللمس للتكبير، وانقر نقرًا مزدوجًا للتكبير، وEsc يغلق."),
            ("Remove this project from the list?", "هل تريد إزالة هذا المشروع من القائمة؟"),
            ("\"{0}\" leaves the list. Its index file stays on the disk, so its notes and favourites are still there if you point the app at that folder again.",
             "سيخرج «{0}» من القائمة. يبقى ملف فهرسه على القرص، فتبقى ملاحظاته ومفضلته إذا وجّهت التطبيق إلى ذلك المجلد من جديد."),
            ("Remove", "إزالة"),
            ("Keep it", "إبقاؤه"),
            ("It reads the folder you point it at and keeps an index of it, with a note and a script for every scene, a favourite on any file, and a green mark you set yourself for the shots you already used.\n\nIt only ever adds: a file or a folder you drop on a scene is copied into that scene's folder, and a drop on the empty space makes a new scene. Nothing in the folder is renamed, moved or deleted, and a name that is already taken is never written over. The index and the words live in your own AppData folder, and nothing is uploaded.",
             "يقرأ التطبيق المجلد الذي توجّهه إليه ويحتفظ بفهرس له، مع ملاحظة ونص لكل مشهد، وتفضيل على أي ملف، وعلامة خضراء تضعها بنفسك على اللقطات التي استخدمتها.\n\nيضيف فقط: الملف أو المجلد الذي تُفلته على مشهد يُنسخ إلى مجلد ذلك المشهد، والإفلات على المساحة الفارغة يُنشئ مشهدًا جديدًا. لا يُعاد تسمية شيء في المجلد ولا يُنقل ولا يُحذف، ولا يُكتب فوق اسم محجوز. يُحفظ الفهرس والنصوص في مجلد AppData الخاص بك، ولا يُرفع شيء."),

            // dropping files in
            ("Add to this scene", "أضف إلى هذا المشهد"),
            ("Drop to add to this scene", "أفلِت للإضافة إلى هذا المشهد"),
            ("Drop to make a new scene", "أفلِت لإنشاء مشهد جديد"),
            ("The files are copied into this scene's folder inside the project.", "تُنسخ الملفات إلى مجلد هذا المشهد داخل المشروع."),
            ("The files are copied into a new scene folder inside this project. Nothing is moved out of where it is now.",
             "تُنسخ الملفات إلى مجلد مشهد جديد داخل هذا المشروع. لا يُنقل شيء من مكانه الحالي."),
            ("It only adds: a file you drop is copied into that scene's folder. Nothing in your folder is renamed, moved or deleted.",
             "يضيف فقط: الملف الذي تُفلته يُنسخ إلى مجلد ذلك المشهد. لا يُعاد تسمية أي شيء في مجلدك ولا يُنقل ولا يُحذف."),
            ("Adding to {0}\u2026", "جارٍ الإضافة إلى {0}\u2026"),
            ("Adding {0} of {1}\u2026", "جارٍ إضافة {0} من {1}\u2026"),
            ("Added {0} to {1}", "أُضيف {0} إلى {1}"),
            ("Nothing was added to {0}", "لم يُضَف شيء إلى {0}"),
            ("{0} as a second copy", "{0} بنسخة ثانية"),
            ("{0} already there", "{0} موجودة سابقًا"),
            ("{0} not a picture or a clip", "{0} ليست صورة ولا مقطعًا"),
            ("{0} could not be copied", "تعذّر نسخ {0}"),
            ("The files could not be added. See the log.", "تعذّرت إضافة الملفات. راجع السجل."),

            // marks and notes pages
            ("The shots you marked as already used. Nothing here is read from an edit, it is your own record.", "اللقطات التي وضعت عليها علامة الاستخدام. لا يُقرأ شيء هنا من المونتاج، إنه سجلك الخاص."),
            ("Everything you marked, from every scene in this project.", "كل ما وضعت عليه علامة، من جميع مشاهد هذا المشروع."),
            ("All {0}", "الكل {0}"),
            ("Stills {0}", "الصور الثابتة {0}"),
            ("Clips {0}", "المقاطع {0}"),
            ("All", "الكل"),
            ("Stills", "الصور الثابتة"),
            ("Clips", "المقاطع"),
            ("Export a list", "تصدير قائمة"),
            ("Nothing marked as used yet. Right-click a tile and mark it.", "لم تُوضع علامة استخدام على شيء بعد. انقر بزر الفأرة الأيمن على بطاقة وضع العلامة."),
            ("Nothing starred yet. Right-click a tile and add it to favourites.", "لم يُفضَّل شيء بعد. انقر بزر الفأرة الأيمن على بطاقة وأضفها إلى المفضلة."),
            ("Open scene", "فتح المشهد"),
            ("project", "المشروع"),
            ("Exported {0}", "تاريخ التصدير {0}"),
            ("List saved to {0}", "حُفظت القائمة في {0}"),
            ("Text file", "ملف نصي"),
            ("No project open.", "لا يوجد مشروع مفتوح."),
            ("{0} \u00b7 {1} scenes with words", "{0} \u00b7 {1} مشهدًا فيه كلمات"),
            ("No notes yet. Open a scene, write the note under the frames, and it shows up here.", "لا ملاحظات بعد. افتح مشهدًا واكتب الملاحظة تحت اللقطات فتظهر هنا."),

            // settings page
            ("Nothing here uploads anything. The index, the notes and the favourites stay in your own AppData folder.", "لا يُرفع شيء من هنا. يبقى الفهرس والملاحظات والمفضلة في مجلد AppData الخاص بك."),
            ("This project", "هذا المشروع"),
            ("No project open", "لا يوجد مشروع مفتوح"),
            ("Open the folder", "فتح المجلد"),
            ("Pictures of the clips", "صور المقاطع"),
            ("No pictures cached yet. They are made the first time a clip is shown.", "لا توجد صور محفوظة بعد. تُنشأ عند عرض المقطع أول مرة."),
            ("{0} MB of clip pictures in {1}", "{0} ميغابايت من صور المقاطع في {1}"),
            ("Clear the pictures", "مسح الصور"),
            ("About", "حول التطبيق"),
            ("Everything it remembers lives in {0}", "كل ما يحفظه التطبيق موجود في {0}"),
            ("Open the app folder", "فتح مجلد التطبيق"),
            ("Open the log", "فتح السجل"),
            ("Video Assets reads folders and remembers what is in them. The only thing it writes is a file you drop, which it copies into that scene's folder; it never renames, moves or deletes a file.",
             "يقرأ التطبيق المجلدات ويتذكّر ما فيها. الشيء الوحيد الذي يكتبه هو ملف تُفلته، فينسخه إلى مجلد ذلك المشهد؛ ولا يعيد تسمية أي ملف ولا ينقله ولا يحذفه."),
            ("Removed from the list. Its notes and favourites are kept.", "أُزيل من القائمة. بقيت ملاحظاته ومفضلته."),

            // status line
            ("Reading the folder\u2026", "جارٍ قراءة المجلد\u2026"),
            ("Reading the folder\u2026 {0} files", "جارٍ قراءة المجلد\u2026 {0} ملفًا"),
            ("{0} files \u00b7 indexed {1}", "{0} ملفًا \u00b7 فُهرس في {1}"),
            ("{0} files \u00b7 indexed {1} \u00b7 {2} folders could not be read", "{0} ملفًا \u00b7 فُهرس في {1} \u00b7 تعذّرت قراءة {2} مجلدًا"),
            ("The folder could not be read. See the log.", "تعذّرت قراءة المجلد. راجع السجل."),
            ("{0} items \u00b7 {1} clips \u00b7 {2} stills", "{0} عنصرًا \u00b7 {1} مقطعًا \u00b7 {2} صورة ثابتة"),
            ("Unsorted", "غير مصنّف"),
        };

        foreach (var (en, ar) in list) yield return new KeyValuePair<string, string>(en, ar);
    }
}
