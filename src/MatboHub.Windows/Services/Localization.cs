using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace MatboHub.Services;

public enum HubLanguage
{
    English,
    Arabic
}

/// <summary>
/// One place for every word the app shows, in both languages. Pages mark their text with
/// Tag="loc:some.key" and call Localization.Apply on load, so switching language is a
/// matter of re-applying, not of hunting through XAML.
/// </summary>
public static class Localization
{
    public static HubLanguage Current { get; private set; } = HubLanguage.English;

    public static bool IsArabic => Current == HubLanguage.Arabic;

    public static FlowDirection Direction =>
        Current == HubLanguage.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    public static event EventHandler? Changed;

    public static void Load()
    {
        try
        {
            var saved = SettingsStore.Load().Language;
            Current = string.Equals(saved, "ar", StringComparison.OrdinalIgnoreCase)
                ? HubLanguage.Arabic
                : HubLanguage.English;
        }
        catch
        {
            Current = HubLanguage.English;
        }
    }

    public static void Set(HubLanguage language)
    {
        if (Current == language) return;

        Current = language;

        try
        {
            var settings = SettingsStore.Load();
            settings.Language = language == HubLanguage.Arabic ? "ar" : "en";
            SettingsStore.Save(settings);
        }
        catch (Exception ex)
        {
            Log.Warn($"Language: the choice could not be saved ({ex.Message})");
        }

        Log.Info($"Language: switched to {language}");
        Changed?.Invoke(null, EventArgs.Empty);
    }

    public static void Toggle() => Set(IsArabic ? HubLanguage.English : HubLanguage.Arabic);

    /// <summary>
    /// Whichever of a pair matches the switch. The Arabic side of a changelog is optional, so an
    /// empty one falls back to English rather than showing a blank panel.
    /// </summary>
    public static string Pick(string english, string arabic) =>
        IsArabic && !string.IsNullOrWhiteSpace(arabic) ? arabic.Trim() : (english ?? "").Trim();

    public static string T(string key)
    {
        if (Strings.TryGetValue(key, out var pair))
        {
            return IsArabic ? pair.ar : pair.en;
        }

        return key;
    }

    /// <summary>Applies every loc: tag under this element. Call from Loaded.</summary>
    public static void Apply(DependencyObject root)
    {
        try
        {
            ApplyNode(root);
            NameButtons(root);
            // Each interface wears its own typeface - IBM Plex Sans Arabic, Quicksand for
            // English - put on here so a page load and a language switch both end up with it.
            HubType.Apply(root);
        }
        catch (Exception ex)
        {
            Log.Warn($"Language: the page text could not be applied ({ex.Message})");
        }
    }

    /// <summary>
    /// A button whose content is a panel (an icon over a label, an icon next to one) has no name
    /// the screen reader can say: Windows only reads a button's name from its content when the
    /// content is text. Every such button is named from its own label here, in the language on
    /// screen, so the rail, the language switch and the back arrow are all spoken.
    ///
    /// A name set in XAML is left alone: only the names this method wrote are ever replaced.
    /// </summary>
    private static void NameButtons(DependencyObject root)
    {
        foreach (var button in Buttons(root))
        {
            var name = NameFor(button);
            if (string.IsNullOrWhiteSpace(name)) continue;

            var current = AutomationProperties.GetName(button);
            if (!string.IsNullOrWhiteSpace(current) && !_named.TryGetValue(button, out _)) continue;

            AutomationProperties.SetName(button, name);
            _named.Remove(button);
            _named.Add(button, string.Empty);
        }
    }

    private static readonly ConditionalWeakTable<DependencyObject, string> _named = new();

    private static IEnumerable<DependencyObject> Buttons(DependencyObject node)
    {
        if (node is Button or ToggleButton or HyperlinkButton) yield return node;

        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            foreach (var found in Buttons(VisualTreeHelper.GetChild(node, i))) yield return found;
        }
    }

    /// <summary>The words already on the button, in the language on screen.</summary>
    private static string NameFor(DependencyObject button)
    {
        if (button is not FrameworkElement element) return "";

        if (element.Tag is string tag && tag.StartsWith("loc:", StringComparison.Ordinal))
        {
            return T(tag.Substring(4));
        }

        if (element is ContentControl { Content: string text } && !string.IsNullOrWhiteSpace(text))
        {
            return text.Trim();
        }

        var label = Label(element);
        if (!string.IsNullOrWhiteSpace(label)) return label;

        return ToolTipService.GetToolTip(element) as string ?? "";
    }

    private static string Label(DependencyObject node)
    {
        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);

            if (child is TextBlock { Tag: string tag } && tag.StartsWith("loc:", StringComparison.Ordinal))
            {
                return T(tag.Substring(4));
            }

            var deeper = Label(child);
            if (!string.IsNullOrWhiteSpace(deeper)) return deeper;
        }

        // Second pass: a label with no loc: tag still says what the button does.
        return Text(node);
    }

    private static string Text(DependencyObject node)
    {
        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is TextBlock block && !string.IsNullOrWhiteSpace(block.Text)) return block.Text.Trim();

            var deeper = Text(child);
            if (!string.IsNullOrWhiteSpace(deeper)) return deeper;
        }

        return "";
    }

    private static void ApplyNode(DependencyObject node)
    {
        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            ApplyNode(VisualTreeHelper.GetChild(node, i));
        }

        if (node is not FrameworkElement element) return;
        if (element.Tag is not string tag || !tag.StartsWith("loc:", StringComparison.Ordinal)) return;

        var text = T(tag.Substring(4));
        switch (node)
        {
            case TextBlock block:
                block.Text = text;
                break;
            case Button button:
                button.Content = text;
                break;
            case ToggleButton toggle:
                toggle.Content = text;
                break;
            case HyperlinkButton link:
                link.Content = text;
                break;
            case TextBox box:
                box.PlaceholderText = text;
                break;
            case ComboBoxItem item:
                item.Content = text;
                break;
        }
    }

    private static readonly Dictionary<string, (string en, string ar)> Strings = new()
    {
        // shell
        ["nav.home"] = ("Home", "الرئيسية"),
        ["nav.apps"] = ("Apps", "التطبيقات"),
        ["nav.updates"] = ("Updates", "التحديثات"),
        ["nav.builder"] = ("Builder", "Builder"),
        ["nav.settings"] = ("Settings", "الإعدادات"),
        ["nav.themes"] = ("Themes", "الثيمات"),
        ["themes.title"] = ("Themes", "الثيمات"),
        ["themes.sub"] = ("Pick how the Hub looks. Every page follows, and the choice is remembered.",
                          "اختار شكل الهَب. كل الصفحات بتتبع الاختيار، والاختيار بيتحفظ."),
        ["themes.page"] = ("The page", "الصفحة"),
        ["themes.dark"] = ("Dark", "غامق"),
        ["themes.light"] = ("Light", "فاتح"),
        ["themes.active"] = ("In use", "شغّال"),
        ["themes.accent"] = ("Accent", "لون التمييز"),
        ["themes.fromapp"] = ("Colour from an app's card", "لون من كارت برنامج"),
        ["themes.fromapp.note"] = ("The whole page takes the colour of that app's card picture. A colour too faint to read on goes back to the default page instead of a page you cannot read.",
                                   "الصفحة كلها بتاخد لون صورة الكارت بتاعة البرنامج. ولو اللون فاتح لدرجة مش مقروء عليها، بترجع للصفحة الافتراضية بدل صفحة مش هتتقري."),
        ["shell.search"] = ("Search apps", "البحث عن تطبيق"),
        ["shell.checked"] = ("Checked today {0}", "آخر فحص اليوم {0}"),
        ["shell.never"] = ("Not checked yet", "لم يتم الفحص بعد"),
        ["lang.switch"] = ("العربية", "English"),
        ["lang.name"] = ("Language", "اللغة"),
        ["lang.hint"] = ("The whole app changes the moment you pick one. Nothing to restart.", "تتغير الواجهة كلها فور اختيار اللغة. لا حاجة لإعادة التشغيل."),

        // updates (service lines are composed here so the whole line follows the language)
        ["updates.checking"] = ("Checking...", "جارٍ الفحص..."),
        ["updates.lastchecked"] = ("Last checked {0}", "آخر فحص {0}"),
        ["updates.count"] = ("{0} update(s) available", "{0} تحديث متاح"),
        ["updates.noupdates"] = ("Everything is up to date", "كل شيء محدّث"),
        ["updates.failedline"] = ("The check did not go through", "لم يكتمل الفحص"),
        ["updates.nosourceline"] = ("No update source set", "لا يوجد مصدر تحديثات محدد"),
        ["helper.repair"] = ("Put it back", "استعادة"),

        // builder
        ["builder.title"] = ("Builder", "Builder"),
        ["builder.beta"] = ("Beta", "تجريبي"),
        ["builder.line"] = ("Builds your apps on this machine", "يبني تطبيقاتك على جهازك"),
        ["builder.addproject.plus"] = ("+ Add project", "+ إضافة مشروع"),
        ["builder.addproject"] = ("Add project", "إضافة مشروع"),
        ["builder.cancel"] = ("Cancel", "إلغاء"),
        ["builder.openlog"] = ("Open the log", "فتح السجل"),
        ["builder.rebuild"] = ("Rebuild", "إعادة البناء"),
        ["builder.build"] = ("Build", "بناء"),
        ["builder.choosezip"] = ("Choose a zip", "اختيار ملف zip"),
        ["builder.empty"] = ("No projects yet", "لا توجد مشاريع بعد"),
        ["builder.empty.sub"] = ("Point the Hub at a project folder or drop a .zip. It builds the app, adds it to All apps, and installs it like any other app.", "يبني التطبيق من مجلد مشروع أو ملف zip على جهازك، ويضيفه مع باقي التطبيقات، ويسجّل كل خطوة أولًا بأول."),
        ["builder.needs"] = ("Needs a hubbuild.json, or a .NET project (.sln or .csproj)", "يلزم ملف hubbuild.json أو مشروع .NET (.sln أو .csproj)"),
        ["builder.drop"] = ("Drop a project folder or a .zip anywhere on this page", "أفلِت مجلد مشروع أو ملف .zip في أي مكان في هذه الصفحة"),
        ["builder.drop.sub"] = ("A folder needs a hubbuild.json, or a .NET project the Builder can publish. A zip is unpacked to a staging folder first.", "يحتاج المجلد إلى ملف hubbuild.json أو مشروع .NET يمكن للـ Builder نشره. ويُفك ملف zip في مجلد مؤقت أولًا."),
        ["builder.logsaved"] = ("Log is saved as you go", "يُحفظ السجل أولًا بأول"),
        ["builder.counters"] = ("0 warnings, 0 errors so far", "0 تحذير، 0 خطأ حتى الآن"),

        // home
        ["home.title"] = ("Home", "الرئيسية"),
        ["home.sub"] = ("Everything you build or install on this PC, in one place.", "كل ما تبنيه أو تثبّته على هذا الجهاز في مكان واحد."),
        ["home.featured"] = ("Featured", "مميّز"),
        ["home.section.updates"] = ("Updates available", "تحديثات متاحة"),
        ["home.section.installed"] = ("Installed on this PC", "مثبّت على هذا الجهاز"),
        ["home.yourapps"] = ("Your apps", "تطبيقاتك"),
        ["home.seeall"] = ("See all", "عرض الكل"),
        ["home.uptodate"] = ("Everything is up to date", "كل شيء محدّث"),
        ["home.buildtitle"] = ("Build on this PC", "البناء على هذا الجهاز"),
        ["home.buildcard"] = ("Build an app from a project folder", "بناء تطبيق من مجلد مشروع"),
        ["home.buildcard.sub"] = ("Point it at a folder or a .zip. It builds, installs and lists the app here.", "وجّهه إلى مجلد أو ملف .zip، وسيبني التطبيق ويثبّته ويضيفه هنا."),
        ["home.openbuilder"] = ("Open the Builder", "فتح Builder"),

        // apps page
        ["apps.title"] = ("Apps", "التطبيقات"),
        ["apps.sub"] = ("Everything in the catalog, plus anything you built on this PC.", "كل ما في الكتالوج، وأي تطبيق بنيته على هذا الجهاز."),
        ["apps.all"] = ("All", "الكل"),
        ["apps.installed"] = ("Installed", "المثبّتة"),
        ["apps.updatesonly"] = ("Updates", "التحديثات"),
        ["apps.built"] = ("Built on this PC", "بُني على هذا الجهاز"),
        ["apps.builtempty"] = ("Nothing built yet", "لا يوجد شيء مبني بعد"),
        ["apps.builtempty.sub"] = ("Point the Builder at a project folder or a .zip and it shows up here, installed like any other app.", "وجّه Builder إلى مجلد مشروع أو ملف .zip، وسيظهر هنا مثبّتًا مثل أي تطبيق آخر."),
        ["apps.nothing"] = ("Nothing matches that search.", "لا توجد نتائج بهذا الاسم."),

        // cards and actions
        ["action.install"] = ("Install", "تثبيت"),
        ["action.update"] = ("Update", "تحديث"),
        ["action.open"] = ("Open", "فتح"),
        ["action.check"] = ("Check again", "التحقق مرة أخرى"),
        ["action.checknow"] = ("Check now", "التحقق الآن"),
        ["public.update.title"] = ("Updates", "التحديثات"),
        ["public.update.hint"] = ("Nothing is downloaded or installed until you press Install.", "لا يُنزَّل شيء ولا يُثبَّت حتى تضغط تثبيت."),
        ["public.update.check"] = ("Check for an update", "التحقق من وجود تحديث"),
        ["public.update.install"] = ("Review and install", "مراجعة وتثبيت"),
        ["public.update.none"] = ("You have the latest version.", "أنت على أحدث إصدار."),
        ["public.update.offline"] = ("The update server could not be reached.", "تعذّر الوصول إلى خادم التحديثات."),
        ["state.notinstalled"] = ("Not installed", "غير مثبّت"),
        ["state.installed"] = ("Installed", "مثبّت"),
        ["state.uptodate"] = ("Up to date", "محدّث"),
        ["state.updateavailable"] = ("Update available", "يتوفر تحديث"),
        ["state.notavailable"] = ("Not available yet", "غير متاح بعد"),

        // detail page
        ["detail.back"] = ("Apps", "التطبيقات"),
        ["detail.back.name"] = ("Back", "رجوع"),
        ["detail.features"] = ("Features", "المزايا"),
        ["detail.whatsnew"] = ("What's new in this version", "ما الجديد في هذه النسخة"),
        ["detail.shots"] = ("Screenshots", "لقطات الشاشة"),
        ["detail.shots.empty"] = ("No screenshots for this app yet.", "لا توجد لقطات لهذا التطبيق بعد."),
        ["detail.shots.next"] = ("More screenshots", "لقطات أكثر"),
        ["detail.description"] = ("Description", "الوصف"),
        ["detail.showmore"] = ("Show more", "عرض المزيد"),
        ["detail.showless"] = ("Show less", "عرض أقل"),
        ["detail.share"] = ("Copy the release link", "نسخ رابط الإصدار"),
        ["detail.shared"] = ("Link copied", "نُسخ الرابط"),
        ["detail.shared.body"] = ("The release page is on your clipboard.", "صفحة الإصدار في الحافظة."),
        ["detail.facts"] = ("Additional information", "معلومات إضافية"),
        ["detail.discover"] = ("Discover more", "اكتشف المزيد"),
        ["detail.publishedby"] = ("Published by", "الناشر"),
        ["detail.releasedate"] = ("Release date", "تاريخ الإصدار"),
        ["detail.category"] = ("Category", "الفئة"),
        ["detail.approxsize"] = ("Approximate size", "الحجم التقريبي"),
        ["detail.install"] = ("Installation", "طريقة التثبيت"),
        ["detail.price"] = ("Price", "السعر"),
        ["detail.free"] = ("Free", "مجاني"),
        ["detail.owned"] = ("Installed", "مثبّت"),
        ["detail.updatelabel"] = ("Update", "تحديث"),
        ["detail.shot"] = ("screenshot", "صورة"),
        ["detail.reqs"] = ("System requirements", "متطلبات النظام"),
        ["detail.req.os"] = ("Windows 10 version 2004 (build 19041) or later", "ويندوز 10 إصدار 2004 (بناء 19041) أو أحدث"),
        ["detail.req.arch"] = ("64-bit (x64)", "64 بت (x64)"),
        ["detail.req.runtime"] = ("Windows App Runtime 2.7 and the .NET 10 desktop runtime, both installed by Setup", "Windows App Runtime 2.7 ووقت تشغيل .NET 10 لسطح المكتب، ويثبّتهما ملف التثبيت"),
        ["detail.arch"] = ("Architecture", "المعمارية"),
        ["detail.runtime"] = ("Runtime", "وقت التشغيل"),
        ["detail.os"] = ("OS", "نظام التشغيل"),
        ["detail.version"] = ("Version", "النسخة"),
        ["detail.size"] = ("Size", "الحجم"),
        ["detail.source"] = ("Source", "المصدر"),
        ["detail.rollback"] = ("Roll back", "الرجوع إلى النسخة السابقة"),
        ["detail.rollback.confirm"] = ("Roll back to {0}? Press again to do it", "أرجع إلى {0}؟ اضغط مرة أخرى للتنفيذ"),
        ["detail.rollback.none"] = ("There is no earlier version on this machine to go back to.", "لا يوجد إصدار أقدم على هذا الجهاز للرجوع إليه."),
        // panel installs
        ["detail.panels"] = ("Panels in your editor", "اللوحات في برنامج المونتاج"),
        ["detail.panels.hint"] = ("Installs the panel into the editor that is already on this machine. One permission prompt, then everything else is automatic.",
            "يثبّت اللوحة في برنامج المونتاج الموجود على هذا الجهاز. موافقة واحدة من ويندوز ثم يتم الباقي تلقائيًا."),
        ["panel.install"] = ("Install panel", "تثبيت اللوحة"),
        ["panel.reinstall"] = ("Install again", "إعادة التثبيت"),
        ["panel.installing"] = ("Installing...", "جاري التثبيت..."),
        ["panel.ready"] = ("Ready to install", "جاهز للتثبيت"),
        ["panel.restart"] = ("Updates once Premiere is closed", "يكتمل التحديث بعد إغلاق Premiere"),
        ["panel.installed"] = ("Installed", "مثبّتة"),
        ["panel.needsadmin"] = ("Needs one admin approval", "تحتاج إلى موافقة المسؤول مرة واحدة"),
        ["panel.needsbridge"] = ("Installed, but the Resolve bridge file was not found", "مثبّتة، لكن ملف الربط من Resolve غير موجود"),
        ["panel.nofiles"] = ("The panel files are missing next to the app", "ملفات اللوحة غير موجودة بجانب التطبيق"),
        ["panel.nohost"] = ("Not installed on this machine", "غير مثبّت على هذا الجهاز"),
        ["panel.failed"] = ("The install did not finish", "لم يكتمل التثبيت"),
        ["panel.failed.body"] = ("Nothing was changed that you have to undo. The log has the reason, and sending a report passes it on.",
            "لم يتغير شيء تحتاج إلى التراجع عنه. السبب في السجل، وإرسال تقرير يوصله معه."),
        ["panel.cancelled"] = ("Cancelled at the Windows prompt", "أُلغي عند رسالة ويندوز"),
        ["panel.cancelled.body"] = ("Nothing was installed. Press the button again when you want to go ahead.",
            "لم يُثبَّت شيء. اضغط الزر مرة أخرى عندما تريد المتابعة."),
        ["panel.done"] = ("Panel installed", "تم تثبيت اللوحة"),
        ["panel.nextsteps.premiere"] = ("Close Premiere Pro and open it again. The panel is under Window > UXP Plugins > Video Assets.",
            "أغلق Premiere وافتحه من جديد. اللوحة موجودة في Window ← UXP Plugins ← Video Assets."),
        ["panel.nextsteps.resolve"] = ("Close DaVinci Resolve and open it again. The panel is under Workspace > Workflow Integrations > Video Assets. Resolve loads panels only in the Studio version; the free version does not show it.",
            "أغلق DaVinci Resolve وافتحه من جديد. اللوحة موجودة في Workspace ← Workflow Integrations ← Video Assets. يحمّل Resolve اللوحات في نسخة Studio فقط، ولا تظهر في النسخة المجانية."),
        ["detail.installedlabel"] = ("Installed", "المثبّتة"),
        ["detail.latest"] = ("Latest", "الأحدث"),
        ["detail.published"] = ("Published", "تاريخ النشر"),
        ["detail.loading"] = ("Loading", "جارٍ التحميل"),
        ["detail.nonotes"] = ("No notes for this release.", "لا توجد ملاحظات لهذا الإصدار."),
        ["detail.close"] = ("Close", "إغلاق"),
        ["detail.reportfailed"] = ("The report was not written", "لم يُكتب التقرير"),
        ["detail.sendreport"] = ("Send a report", "إرسال تقرير"),
        ["detail.sendingreport"] = ("Collecting the log...", "جارٍ جمع السجل..."),
        ["detail.reportsent"] = ("Report sent", "تم إرسال التقرير"),
        ["detail.reportsent.body"] = ("It is issue {0} in the logs repository.", "فُتح العدد رقم {0} في مستودع السجلات."),
        ["detail.openissue"] = ("Open it", "فتحه"),
        ["detail.reportbrowser"] = ("The server was not reachable, so the report opened in the browser instead.", "تعذّر الوصول إلى الخادم، ففُتح التقرير في المتصفح بدلًا من ذلك."),
        ["detail.reporttoolong"] = ("The report is on your clipboard", "التقرير في الحافظة"),
        ["detail.reporttoolong.body"] = ("It was too long to put in a link. Paste it into a new issue here:\n{0}", "كان أطول من أن يوضع في رابط. الصقه في عدد جديد هنا:\n{0}"),
        ["detail.remove"] = ("Remove", "إزالة التطبيق"),
        ["detail.remove.body"] = ("This takes {0} away: its files, its Start menu entry, and its entry in Settings > Apps. You can install it again from here at any time.", "ستؤدي هذه الخطوة إلى إزالة {0}: ملفاته، ومدخله في قائمة ابدأ، ومدخله في Settings > Apps. يمكنك تثبيته مرة أخرى من هنا في أي وقت."),
        ["detail.removedata"] = ("Delete its own data too (notes and settings)", "حذف بياناته أيضًا (الملاحظات والإعدادات)"),
        ["detail.removing"] = ("Removing...", "جارٍ الإزالة..."),
        ["detail.removed"] = ("Removed", "تمت الإزالة"),
        // home and apps: the blocks under the list, and the one first-run line
        ["home.recent"] = ("Recent updates", "آخر التحديثات"),
        ["home.recent.sub"] = ("What changed in the apps on this PC.", "ما تغيّر في تطبيقات هذا الجهاز."),
        ["home.recent.row"] = ("{0} → {1}", "{0} → {1}"),
        ["home.installed"] = ("Recently installed", "آخر ما ثُبّت"),
        ["home.installed.sub"] = ("The apps that landed on this PC most recently.", "أحدث التطبيقات التي وصلت إلى هذا الجهاز."),
        ["home.recent.installedon"] = ("Installed {0}", "ثُبّت في {0}"),
        ["firstrun.title"] = ("Add your first app", "أضف أول تطبيق"),
        ["firstrun.body"] = ("The Apps page lists everything you can install on this PC. Open it, pick an app, and press Install.", "صفحة التطبيقات فيها كل ما يمكن تثبيته على هذا الجهاز. افتحها، اختر تطبيقًا، واضغط تثبيت."),
        ["firstrun.open"] = ("Open Apps", "افتح التطبيقات"),
        ["auto.on"] = ("Install updates by itself when the Hub is idle", "تثبيت التحديثات تلقائيًا عندما لا يكون الهاب مشغولًا"),
        ["auto.hint"] = ("It downloads in the background and installs while the window is out of the way, then opens the new version. If the elevated helper is not running it waits, and one click finishes it, so a permission prompt never appears on its own.", "ينزّل التحديث في الخلفية ويثبّته عندما لا تكون النافذة أمامك، ثم يفتح النسخة الجديدة. إن لم يكن المساعد المرتفع الصلاحيات يعمل ينتظر، وتكفيه نقرة واحدة، حتى لا تظهر نافذة صلاحيات من تلقاء نفسها."),
        ["auto.needsclick"] = ("An update is downloaded and waiting for one click", "يوجد تحديث جاهز وينتظر نقرة واحدة"),
        ["auto.installing"] = ("Installing {0} {1}", "جارٍ تثبيت {0} {1}"),
        ["startup.title"] = ("Open with Windows", "الفتح مع ويندوز"),
        ["startup.hint"] = ("Starts the Hub when you sign in, in the tray rather than on screen. Off unless you turn it on.", "يشغّل الهاب عند تسجيل الدخول، في شريط النظام لا على الشاشة. مطفأ حتى تشغّله."),
        ["startup.failed"] = ("Windows would not take the change", "ويندوز لم يقبل التغيير"),
        ["settings.interval"] = ("Check for updates every", "التحقق من التحديثات كل"),
        ["settings.minutes.one"] = ("1 minute", "دقيقة"),
        ["settings.minutes.n"] = ("{0} minutes", "{0} دقائق"),
        ["settings.minutes.hour"] = ("60 minutes (an hour)", "60 دقيقة (ساعة واحدة)"),
        // detail page status lines - every one he can see while installing, updating or rolling back
        ["detail.unknown"] = ("Unknown app", "تطبيق غير معروف"),
        ["detail.unknown.body"] = ("This app is not in the list.", "هذا التطبيق ليس في القائمة."),
        ["detail.norepo"] = ("Waiting on the repository name", "في انتظار اسم المستودع"),
        ["detail.norepo.body"] = ("Nothing to check until this app has a GitHub repository with a release in it.", "لا شيء للفحص حتى يكون لهذا التطبيق مستودع على GitHub فيه إصدار."),
        ["detail.nobuild"] = ("No Windows build in this release", "لا يوجد بناء Windows في هذا الإصدار"),
        ["detail.nobuild.short"] = ("no Windows build in this release", "لا يوجد إصدار لويندوز في هذا الإصدار"),
        ["settings.version.unknown"] = ("unknown", "غير معروف"),
        ["native.remove.noname"] = ("No app was named to remove.", "لم يُحدَّد تطبيق للإزالة."),
        ["native.remove.title"] = ("Remove {0}", "إزالة {0}"),
        ["native.remove.confirm"] = ("Remove {0} from this PC?\n\nIts files, its Start menu entry and its entry in Settings > Apps go.\n\n{0}'s own data stays.", "هل تريد إزالة {0} من هذا الجهاز؟\n\nتُحذف ملفاته وإدخاله في قائمة ابدأ وفي الإعدادات > التطبيقات.\n\nتبقى بيانات {0} الخاصة به."),
        ["native.remove.done"] = ("{0} was removed.", "أُزيل {0}."),
        ["native.remove.failed"] = ("Could not remove {0}.\n\n{1}", "تعذّرت إزالة {0}.\n\n{1}"),
        ["native.rollback"] = ("{0} did not start, so you are still on {1}.", "لم يعمل الإصدار {0}، لذلك بقيتَ على الإصدار {1}."),
        ["native.crash.details"] = ("Details were written to:", "كُتبت التفاصيل في:"),
        ["detail.nobuild.body"] = ("The release exists but has no .zip for this app yet.", "الإصدار موجود، لكن لا يوجد ملف .zip لهذا التطبيق بعد."),
        ["detail.ready"] = ("{0} is ready to install", "{0} جاهز للتثبيت"),
        ["detail.ready.body"] = ("{0} will be downloaded and checked before it runs.", "سيُحمَّل {0} ويُفحص قبل التشغيل."),
        ["detail.updateavail"] = ("Update available: {0} to {1}", "يتوفر تحديث: من {0} إلى {1}"),
        ["detail.uptodate.body"] = ("Installed version {0}.", "النسخة المثبّتة {0}."),
        ["detail.downloading"] = ("Downloading {0}...", "جارٍ تحميل {0}..."),
        ["detail.verifying"] = ("Checksum matched. Asking Windows for permission to write Program Files...", "تطابقت البصمة. جارٍ طلب إذن Windows للكتابة في Program Files..."),
        ["detail.downloadrefused"] = ("Download refused", "تم رفض التحميل"),
        ["detail.installcancelled"] = ("Install cancelled", "أُلغي التثبيت"),
        ["detail.installfailed"] = ("Install failed", "فشل التثبيت"),
        ["detail.installed"] = ("{0} {1} installed", "تم تثبيت {0} {1}"),
        ["detail.installed.reopening"] = ("Closing and opening the new version...", "جارٍ إغلاق النسخة الجديدة وفتحها..."),
        ["detail.installed.relaunching"] = ("Closing the old copy and opening the new one...", "جارٍ إغلاق النسخة القديمة وفتح الجديدة..."),
        ["update.checking"] = ("Checking for updates...", "جارٍ البحث عن تحديثات..."),
        ["update.nosource"] = ("No app has a repository yet", "لا يوجد تطبيق له مستودع بعد"),
        ["update.failed"] = ("Could not check for updates", "تعذّر البحث عن تحديثات"),
        ["update.uptodate"] = ("Up to date", "كل شيء محدّث"),
        ["update.available.one"] = ("{0} update available", "يوجد تحديث واحد"),
        ["update.available.many"] = ("{0} updates available", "توجد {0} تحديثات"),
        ["update.offline.saved"] = ("Offline, showing the catalog the Hub saved", "لا يوجد اتصال، وتُعرض القائمة المحفوظة"),
        ["builder.sdk.install"] = ("Install the .NET SDK", "تثبيت .NET SDK"),
        ["catalog.trust.signed"] = ("Catalog signed and verified", "الكتالوج موقّع ومُتحقَّق منه"),
        ["catalog.trust.unsigned"] = ("Official catalog, not signed yet", "الكتالوج الرسمي، غير موقّع بعد"),
        ["catalog.trust.pasted"] = ("Your own catalog address, checksums only", "رابط كتالوج خاص بك، التحقق بالبصمات فقط"),
        ["catalog.trust.unverified"] = ("Catalog could not be verified, showing the last copy that was", "تعذّر التحقق من الكتالوج، وتُعرض آخر نسخة موثوقة"),
        ["update.offline.at"] = ("Offline, showing what was checked at {0}", "لا يوجد اتصال، وتُعرض نتيجة الفحص عند {0}"),
        ["update.row.norepo"] = ("Waiting on the repository name", "بانتظار اسم المستودع"),
        ["update.row.notinstalled"] = ("Not installed, {0} available", "غير مثبّت، والإصدار {0} متاح"),
        ["update.row.update"] = ("Update {0} to {1}", "تحديث من {0} إلى {1}"),
        ["update.row.uptodate"] = ("Up to date, {0}", "محدّث، {0}"),
        ["detail.busywarn.title"] = ("{0} is busy right now", "{0} مشغول الآن"),
        ["detail.busywarn.body"] = ("{0} is in the middle of work ({1}). Updating now closes it and the work stops. You can update anyway, or leave it and update when it is done.", "{0} في منتصف عمل ({1}). التحديث الآن سيغلقه ويوقف العمل. يمكنك التحديث رغم ذلك، أو تركه والتحديث بعد انتهائه."),
        ["detail.busywarn.update"] = ("Close it and update", "أغلقه وحدّث"),
        ["detail.busywarn.wait"] = ("Not now", "ليس الآن"),
        ["detail.busywarn.waiting"] = ("Installed. {0} is still working, so it keeps running and uses the new version the next time it opens.", "تم التثبيت. {0} ما زال يعمل، لذلك يستمر بالعمل وسيستخدم النسخة الجديدة عند فتحه في المرة القادمة."),
        ["detail.installed.at"] = ("Installed in {0}", "ثُبّت في {0}"),
        ["detail.notreopened"] = ("Installed, but it did not reopen", "تم التثبيت، لكنه لم يُعد فتحه"),
        ["detail.notreopened.body"] = ("Close the Hub and open it again to run the new version.", "أغلق Hub وافتحه مرة أخرى لتشغيل النسخة الجديدة."),
        ["detail.nothingtoopen"] = ("Nothing to open", "لا يوجد ما يُفتح"),
        ["detail.nothingtoopen.body"] = ("This app is not installed.", "هذا التطبيق غير مثبّت."),
        ["detail.rollbackfailed"] = ("Rollback failed", "فشل الرجوع إلى النسخة السابقة"),
        ["detail.rolledback"] = ("Rolled back", "تم الرجوع إلى النسخة السابقة"),
        ["detail.rolledback.opening"] = ("Opening the earlier version...", "جارٍ فتح النسخة السابقة..."),
        ["detail.rolledback.at"] = ("Now on the earlier version, in {0}", "الآن على النسخة السابقة، في {0}"),
        ["detail.rolledback.failed"] = ("The earlier version did not start", "لم تبدأ النسخة السابقة"),
        ["detail.rolledback.failed.body"] = ("Close the Hub and open it again to run the earlier version.", "أغلق Hub وافتحه مرة أخرى لتشغيل النسخة السابقة."),
        ["transfer.busy"] = ("Another update is already running. It finishes first.", "ثمّة تحديث آخر قيد التنزيل. سيكتمل أولًا."),
        ["transfer.cancelled"] = ("Download cancelled.", "أُلغي التنزيل."),
        ["transfer.cancelling"] = ("Cancelling...", "جارٍ الإلغاء..."),
        ["transfer.cancel"] = ("Cancel", "إلغاء"),
        ["transfer.toolate.title"] = ("This step cannot be cancelled", "هذه الخطوة لا يمكن إلغاؤها"),
        ["transfer.toolate"] = ("The file is already downloaded and the install is running. Closing the Hub now would not stop it; the previous version is put back if it fails.", "الملف تم تنزيله والتثبيت جارٍ. إغلاق الهاب الآن لن يوقفه، وتُعاد النسخة السابقة إذا فشل."),
        ["transfer.rate"] = ("{0} of {1} · {2}/s · {3} left", "{0} من {1} · {2}/ث · باقٍ {3}"),
        ["transfer.rate.unknown"] = ("{0} of {1}", "{0} من {1}"),
        ["transfer.stage.downloading"] = ("Downloading", "جارٍ التنزيل"),
        ["transfer.stage.checking"] = ("Checking the file", "جارٍ فحص الملف"),
        ["transfer.stage.publisher"] = ("Checking the publisher", "جارٍ التحقق من الناشر"),
        ["transfer.stage.unpacking"] = ("Unpacking", "جارٍ فك الضغط"),
        ["transfer.stage.installing"] = ("Installing", "جارٍ التثبيت"),
        ["transfer.stage.done"] = ("Done", "تم"),
        ["transfer.stage.failed"] = ("Stopped", "توقّف"),
        ["transfer.stage.cancelled"] = ("Cancelled", "أُلغي"),
        ["updates.couldnot"] = ("Could not check for updates", "تعذّر التحقق من التحديثات"),
        ["updates.norelease"] = ("No release yet", "لا يوجد إصدار بعد"),
        ["updates.betaonly"] = ("Only a beta release so far", "لا يوجد سوى إصدار تجريبي حتى الآن"),
        ["detail.checking"] = ("Checking GitHub Releases...", "جارٍ التحقق من إصدارات GitHub..."),

        // builder page status lines
        ["builder.notbuilt"] = ("Not built yet", "لم يُبنَ بعد"),
        ["builder.builtlocal"] = ("Built locally, {0}", "بُني محليًا، {0}"),

        // updates page
        ["updates.title"] = ("Updates and downloads", "التحديثات والتنزيلات"),
        ["updates.checkall"] = ("Check for updates", "التحقق من التحديثات"),
        ["updates.action.moreinfo"] = ("More info", "مزيد من المعلومات"),
        ["updates.action.checkone"] = ("Check for updates now", "التحقق من التحديثات الآن"),
        ["updates.action.release"] = ("Open the release page", "فتح صفحة الإصدار"),
        ["updates.menu"] = ("More options", "خيارات أخرى"),
        ["updates.modified"] = ("Installed {0}", "مثبّت {0}"),
        ["updates.line"] = ("Updates come straight from the repository's own releases. Nothing is sent anywhere.", "تأتي التحديثات من إصدارات المستودع نفسه. ولا يُرسل أي شيء إلى أي مكان."),
        ["updates.empty"] = ("Nothing to list yet. Once a source is set, the apps from the catalog show up here.", "لا يوجد ما يُعرض بعد. بعد تحديد المصدر، ستظهر تطبيقات الكتالوج هنا."),
        ["updates.nosource"] = ("No update source set yet", "لم يُحدَّد مصدر تحديثات"),
        ["updates.nosource.body"] = ("Paste the catalog URL in Settings to turn checking on.", "ألصق رابط الكتالوج في الإعدادات لتشغيل الفحص."),
        ["updates.failed"] = ("Could not check for updates", "تعذّر التحقق من التحديثات"),
        ["updates.offline"] = ("Offline", "دون اتصال"),
        ["updates.offline.body"] = ("Everything here comes from the last check that worked.", "كل ما هنا من آخر فحص ناجح."),
        ["updates.opensettings"] = ("Open Settings", "فتح الإعدادات"),
        ["updates.never"] = ("Never checked", "لم يتم الفحص مطلقًا"),

        // sent page
        ["sent.title"] = ("What was sent", "ما تم إرساله"),
        ["sent.line1"] = ("Nothing is uploaded in this build. Logs stay on this machine until report uploading is built and you turn it on.", "هذه النسخة لا ترفع أي شيء. تبقى السجلات على هذا الجهاز حتى يُبنى رفع التقارير وتشغّله بنفسك."),
        ["sent.line2"] = ("When it ships, each report will go to a private GitHub repo that only you can read: the full log file, one issue per report, and the log cleaned of anything personal before it leaves the machine.", "عند إطلاقه، سيذهب كل تقرير إلى مستودع GitHub خاص لا يقرأه غيرك: ملف السجل كامل، وعدد واحد لكل تقرير، والسجل منقّى من أي بيانات شخصية قبل أن يغادر الجهاز."),
        ["sent.openfolder"] = ("Open the logs folder", "فتح مجلد السجلات"),

        // settings page
        ["settings.title"] = ("Settings", "الإعدادات"),
        ["settings.source"] = ("Update source (catalog JSON)", "مصدر التحديثات (ملف الكتالوج)"),
        ["settings.fallback"] = ("Fallback source, used when the first one fails", "مصدر بديل، يُستخدم إذا فشل الأول"),
        ["settings.channel"] = ("Channel", "القناة"),
        ["channel.stable"] = ("stable", "مستقر"),
        ["channel.beta"] = ("beta", "تجريبي"),
        ["settings.helper"] = ("Elevated helper", "المساعد بصلاحيات مرتفعة"),
        ["nav.whatsnew"] = ("What's new", "ما الجديد"),
        ["whatsnew.title"] = ("What's new", "ما الجديد"),
        ["whatsnew.subtitle"] = ("Every app's latest version and what changed in it, read from the catalog the Hub already carries. Nothing opens a browser.", "أحدث نسخة من كل تطبيق وما تغيّر فيها، مقروءة من الكتالوج الذي يحمله الهَب. لا يفتح شيء متصفحًا."),
        ["whatsnew.empty"] = ("No release notes yet. Check for updates, then come back.", "لا ملاحظات إصدار بعد. تحقّق من التحديثات ثم عُد."),
        ["updates.whatsnew"] = ("What's new in the apps", "ما الجديد في التطبيقات"),
        ["log.title"] = ("The log", "السجل"),
        ["log.hint"] = ("Every app writes its own log in that folder while it runs, from its first line to its last. This button puts them all in one file there, for when something goes wrong.",
                        "كل تطبيق يكتب سجله الخاص في ذلك المجلد أثناء عمله، من أول سطر إلى آخر سطر. وهذا الزر يجمعها كلها في ملف واحد هناك، عند حدوث مشكلة."),
        ["log.save"] = ("Save one log file", "احفظ ملف السجل"),
        ["log.saved"] = ("Saved", "تم الحفظ"),
        ["log.failed"] = ("Not saved", "لم يُحفظ"),
        ["log.parts"] = ("app logs", "سجلات تطبيقات"),
        ["report.title"] = ("Send a report", "إرسال تقرير"),
        ["report.hint"] = ("Gathers the log of every app, the facts about this machine and the build, and the crash file, into one report. Nothing is sent until you have seen what is inside and pressed Send.", "يجمع سجل كل تطبيق، ووقائع هذا الجهاز والبناء، وملف العطل، في تقرير واحد. لا يُرسل شيء حتى ترى ما داخله وتضغط إرسال."),
        ["report.build"] = ("Build the report", "تجهيز التقرير"),
        ["report.dialog.title"] = ("What will be sent", "ما سيُرسل"),
        ["report.dialog.body"] = ("The report carries these parts:", "يحمل التقرير هذه الأجزاء:"),
        ["report.dialog.size"] = ("Size:", "الحجم:"),
        ["report.dialog.chars"] = ("characters", "حرفًا"),
        ["report.dialog.send"] = ("Send", "إرسال"),
        ["report.dialog.cancel"] = ("Cancel", "إلغاء"),
        ["report.sent"] = ("Report sent", "أُرسل التقرير"),
        ["report.sent.body"] = ("It arrived. Its number is", "وصل التقرير. رقمه"),
        ["report.failed"] = ("The report did not go", "لم يُرسل التقرير"),
        ["settings.save"] = ("Save", "حفظ"),
        ["settings.opendata"] = ("Open the data folder", "فتح مجلد البيانات"),
        ["settings.copy"] = ("Copy settings", "نسخ الإعدادات"),
        ["settings.saved"] = ("Saved", "تم الحفظ"),
        ["settings.saved.body"] = ("Settings were written to disk.", "تم حفظ الإعدادات على القرص."),
        ["settings.copied"] = ("Copied", "تم النسخ"),
        ["settings.copied.body"] = ("A summary of the settings is on the clipboard, ready to paste.", "ملخص الإعدادات في الحافظة، جاهز للصق."),
        ["settings.copyfailed"] = ("Could not copy", "تعذّر النسخ"),
        ["home.loading"] = ("Loading the apps on this PC...", "جارٍ تحميل التطبيقات على هذا الجهاز..."),
        ["hero.prev"] = ("Previous app", "التطبيق السابق"),
        ["hero.next"] = ("Next app", "التطبيق التالي"),
        ["shell.restart"] = ("Version {0} is installed. Quit the Hub from its icon beside the clock, then open it again to finish the update.", "الإصدار {0} مثبّت. أغلق الهب من أيقونته بجانب الساعة ثم افتحه من جديد لإتمام التحديث."),
        ["settings.anim.windows"] = ("Windows is the one turning animation off. Turn on Animation effects in Windows Settings, Accessibility, Visual effects.", "ويندوز هو الذي يوقف الحركة. شغّل «تأثيرات الحركة» من إعدادات ويندوز، تسهيلات الاستخدام، التأثيرات البصرية."),
        ["hero.slide"] = ("Slide {0} of {1}", "الشريحة {0} من {1}"),
        ["hero.current"] = ("current", "الحالية"),
        ["settings.anim"] = ("Animation", "الحركة"),
        ["settings.anim.hint"] = (
            "Soft movement when pages and apps open. Off, everything appears at once. Windows' own animation setting is always respected.",
            "حركة هادئة عند فتح الصفحات والتطبيقات. عند الإيقاف يظهر كل شيء دفعة واحدة. إعداد الحركة في ويندوز محترم دائمًا."),
        ["settings.autoreport"] = ("Send a report by itself when something fails", "إرسال تقرير تلقائيًا عند حدوث خطأ"),
        ["settings.autoreport.hint"] = (
            "Only when an app fails to install, or the Hub stops, or a new build does not start. One report per problem, three a day at most, and the same log the button sends: no file names, nothing about your work. This switch covers the Hub only; Transfer and Project Archiver each have their own, in their own settings.",
            "يُرسَل فقط عند فشل تثبيت تطبيق، أو توقف التطبيق الرئيسي، أو عدم تشغيل نسخة جديدة. تقرير واحد لكل مشكلة، وثلاثة تقارير في اليوم كحد أقصى، وهو السجل نفسه الذي يرسله الزر: بلا أسماء ملفات وبلا أي شيء عن عملك. هذا المفتاح يخصّ التطبيق الرئيسي وحده؛ ولكل من Transfer وProject Archiver مفتاحه في إعداداته."),

        // builder lines that were built in code and never switched
        ["builder.building"] = ("Building", "جارٍ البناء"),
        ["builder.stopping"] = ("Stopping...", "جارٍ الإيقاف..."),
        ["builder.built"] = ("Built", "تم البناء"),
        ["builder.stopped"] = ("Stopped", "توقف"),
        ["builder.cancelled"] = ("Cancelled", "أُلغي"),
        ["builder.close"] = ("Close", "إغلاق"),
        ["builder.elapsed"] = ("{0} elapsed", "مضى {0}"),
        ["builder.logview"] = ("View log", "عرض السجل"),
        ["builder.toolchain"] = ("This PC: reading the toolchain...", "هذا الجهاز: جارٍ قراءة أدوات البناء..."),
        ["builder.thispc"] = ("This PC: {0}", "هذا الجهاز: {0}"),
        ["builder.installroot"] = ("Apps install under {0}", "التطبيقات تُثبَّت في {0}"),
        ["builder.stoppedafter"] = ("Stopped after {0}", "توقف بعد {0}"),
        ["builder.took"] = ("Took {0}", "استغرق {0}"),
        ["builder.neverbuilt"] = ("Never built", "لم يُبنَ مطلقًا"),
        ["builder.versionfrom"] = ("Version {0} from project", "النسخة {0} من المشروع"),

        // settings: the helper lines, which were English in both languages
        ["settings.helper.ready"] = ("Registered and running. Updates install without a permission prompt.", "مسجّل ويعمل. تُثبَّت التحديثات دون طلب إذن."),
        ["settings.helper.notrunning"] = ("Registered, but not running right now. It starts with Windows; an update in this session may still ask for permission once.", "مسجّل لكنه لا يعمل الآن. يبدأ مع Windows، وقد يطلب تحديث في هذه الجلسة الإذن مرة واحدة."),
        ["settings.helper.notregistered"] = ("Not registered. Every update asks Windows for permission once. Put it back and it stops asking.", "غير مسجّل. كل تحديث يطلب إذن Windows مرة واحدة. استعده فيتوقف الطلب."),
        ["settings.helper.task"] = ("Task runs: {0}", "يعمل من: {0}"),
        ["settings.helper.nokey"] = ("No key file yet; one is made the first time the Hub asks the helper for something.", "لا يوجد ملف مفتاح بعد؛ يُنشأ أول مرة يطلب فيها Hub شيئًا من المساعد."),
        ["settings.helper.settingup"] = ("Setting up the helper", "جارٍ إعداد المساعد"),
        ["settings.helper.settingup.body"] = ("Answering the Windows permission prompt if it appears...", "جارٍ الرد على طلب إذن Windows إن ظهر..."),
        ["settings.helper.ok"] = ("Helper registered", "تم تسجيل المساعد"),
        ["settings.helper.failed"] = ("The helper was not registered", "لم يُسجَّل المساعد"),

        // updates page lines that were English in both languages
        ["updates.cached.body"] = ("Everything here comes from the last check that worked. The Hub tries again by itself.", "كل ما هنا من آخر فحص ناجح، ويحاول Hub مرة أخرى بنفسه."),
        ["updates.nothing"] = ("Nothing to check yet", "لا يوجد ما يُفحص بعد"),
        ["updates.nothing.body"] = ("No app in the list has a repository configured yet.", "لا يوجد تطبيق في القائمة له مستودع بعد."),

        // a notice left for the next launch: stored as a key, worded when it is shown
        ["health.still"] = ("{0} did not start, so you are still on {1}.", "{0} لم تبدأ، فأنت لا تزال على {1}."),

        // the poster on a card: a small all-caps kicker, a large title, one line under it
        ["card.eyebrow.project-archiver"] = ("KEEP EVERYTHING", "احتفظ بكل حاجة"),
        ["card.title.project-archiver"] = ("Your archive, rebuilt", "أرشيفك، مبني من جديد"),
        ["card.sub.project-archiver"] = ("Archive a project and restore it in one pass.", "أرشفة المشروع واسترجاعه مرة واحدة."),
        ["card.eyebrow.video-assets"] = ("EVERY CLIP IN PLACE", "كل مقطع في مكانه"),
        ["card.title.video-assets"] = ("Find it before you need it", "لاقيه قبل ما تحتاجه"),
        ["card.sub.video-assets"] = ("Scenes, notes and media, kept together.", "مشاهد وملاحظات ووسائط، مع بعض."),
        ["card.eyebrow.matbo-hub"] = ("ONE PLACE", "مكان واحد"),
        ["card.title.matbo-hub"] = ("Every app, one place", "كل التطبيقات في مكان واحد"),
        ["card.sub.matbo-hub"] = ("Install, update and open from a single window.", "ثبّت، حدّث، وافتح من نافذة واحدة."),

        // language switch entry
        ["lang.row"] = ("Interface language", "لغة الواجهة"),
    };
}
