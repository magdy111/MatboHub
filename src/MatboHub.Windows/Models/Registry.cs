using System;
using System.Collections.Generic;

namespace MatboHub.Models;

public sealed class RegistryEntry
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";

    /// <summary>
    /// The same app in one full sentence, for the app's own page, where there is room for it.
    /// The card wears <see cref="Description"/>, which has to fit whole on one line beside the
    /// action, so the card's line and the page's sentence are deliberately not the same string.
    /// </summary>
    public string DescriptionLong { get; init; } = "";

    /// <summary>The one line in Arabic. Empty means the English line is shown.</summary>
    public string DescriptionAr { get; init; } = "";

    /// <summary>The full sentence in Arabic. Empty means the English one is shown.</summary>
    public string DescriptionLongAr { get; init; } = "";

    /// <summary>A beta app wears a tag beside its name, in both languages.</summary>
    public bool Beta { get; init; }

    public string Glyph { get; init; } = "\uE7B8";
    public string Repo { get; init; } = "";
    public string Notes { get; init; } = "";

    /// <summary>
    /// What kind of app this is, in the Store's sense: the word under the name on the app page.
    /// Part of the app's own record here, not something read from anywhere else.
    /// </summary>
    public string Category { get; init; } = "";

    /// <summary>The same word in Arabic.</summary>
    public string CategoryAr { get; init; } = "";

    /// <summary>
    /// What the app actually does, in the app's own terms: three to five short lines for the
    /// Features block on its page. Nothing aspirational, and nothing the app does not do.
    /// </summary>
    public IReadOnlyList<string> Features { get; init; } = Array.Empty<string>();

    /// <summary>The same lines in Arabic.</summary>
    public IReadOnlyList<string> FeaturesAr { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The folder this app keeps its own data in, under the user's LocalAppData. Used when the
    /// app is removed and he asks for its data to go too. Empty means the app keeps none.
    /// </summary>
    public string DataFolder { get; init; } = "";

    public bool HasRepo => !string.IsNullOrWhiteSpace(Repo);
}

/// <summary>
/// The app list, compiled into the Hub. Each entry names its GitHub repository and the
/// Hub reads that repository's catalog file, which the release workflows write.
/// </summary>
public static class AppRegistry
{
    /// <summary>
    /// Ids that were renamed, and the id that replaced them.
    ///
    /// An id is what a machine's records, its install folder and the catalog are filed under, so
    /// renaming an app leaves the old id behind in a cached catalog. Anything listed here is
    /// never offered as an app of its own: the rename is the app moving, not a second app.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Retired =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // The Hub itself, which was called Apps Hub. The catalog still carries that id, so
            // without this the page offers the old build beside the new one, and installing it
            // puts the old app back in its old folder with its old shortcut.
            [Services.Legacy.OldHubId] = "matbo-hub"
        };

    /// <summary>
    /// Every app the Hub works from: the ones compiled into this build, plus any the catalog
    /// lists that this build has never heard of. Reading the merged list is what makes a new
    /// app appear without a new Hub, and the compiled list is the floor when nothing is cached.
    /// </summary>
    public static IReadOnlyList<RegistryEntry> All => Services.CatalogEntries.Merged(Compiled);

    private static readonly IReadOnlyList<RegistryEntry> Compiled = new[]
    {
        new RegistryEntry
        {
            Id = "video-assets",
            Name = "Video Assets",
            Description = "Scenes, notes, media",
            DescriptionAr = "لكل مشهد صوره ونصه",
            DescriptionLongAr = "يفتح مجلد المشروع ويعرض كل مشهد وملفاته بجانب النص والملاحظة، ويحفظ المفضلة، ولا يغيّر شيئًا في مجلدك.",
            DescriptionLong = "A project folder, scene by scene, with a note and the script beside the frames, favourites, and the shots you already used.",
            Glyph = "\uE714",
            Repo = "magdy111/MatboHub",
            DataFolder = "VideoAssets",
            Category = "Video",
            CategoryAr = "فيديو",
            Features = new[]
            {
                "Point it at a project folder and it groups the media by scene, reading what is already there.",
                "A note for every scene, with the script line beside the frames.",
                "A search across the whole project, with Favourites and Used pages for the shots you starred or already cut in.",
                "Read-only: nothing in your folder is renamed, moved or deleted, and the index stays in your own AppData.",
                "Panels inside Premiere Pro and DaVinci Resolve."
            },
            FeaturesAr = new[]
            {
                "وجّهه إلى مجلد مشروع فيجمع الوسائط حسب المشهد من الملفات الموجودة أصلًا.",
                "ملاحظة لكل مشهد، وسطر السكربت بجانب الصور.",
                "بحث في المشروع كله، وصفحتا المفضلة والمستخدمة للقطات التي ميّزتها أو استخدمتها.",
                "للقراءة فقط: لا يُعاد تسمية أي ملف أو نقله أو حذفه، والفهرس يبقى في مجلد بياناتك.",
                "لوحات داخل Premiere Pro وDaVinci Resolve."
            },
            Notes = "The first real Windows app. Installs to Program Files\\MatboHub\\apps\\video-assets."
        },
        new RegistryEntry
        {
            Id = "project-archiver",
            Beta = true,
            Name = "Project Archiver",
            Description = "Archive and restore",
            DescriptionAr = "أرشفة المشروع واسترجاعه",
            DescriptionLongAr = "يأخذ مشروعك مع الملفات التي يستخدمها فقط ويحفظها في أرشيف واحد، وتستعيده وقت ما تريد، دون أن يمسّ المشروع الأصلي.",
            DescriptionLong = "Archive finished projects and the media they use, then restore them later.",
            Glyph = "\uE7B8",
            Repo = "magdy111/MatboHub",
            Category = "Utilities",
            CategoryAr = "أدوات",
            Features = new[]
            {
                "Reads Premiere Pro, After Effects and DaVinci Resolve projects and works out exactly which media they use.",
                "Saves a project and that media as one archive you can keep.",
                "Restores the archive later, and puts stored paths back only for the formats where rewriting is proven safe.",
                "Nothing outside the project is read, and no project is written that it cannot read back."
            },
            FeaturesAr = new[]
            {
                "يقرأ مشاريع Premiere Pro وAfter Effects وDaVinci Resolve ويحدد بدقة الوسائط التي تستخدمها.",
                "يحفظ المشروع وتلك الوسائط في أرشيف واحد تحتفظ به.",
                "يستعيد الأرشيف لاحقًا، ويعيد المسارات المحفوظة فقط في الصيغ التي تأكد أن إعادة كتابتها آمنة.",
                "لا يقرأ شيئًا خارج المشروع، ولا يكتب مشروعًا لا يستطيع قراءته مرة أخرى."
            },
            Notes = "Public repository, created by the user on 2026-12-04. No Windows build yet."
        },
        new RegistryEntry
        {
            Id = "transfer",
            Name = "Transfer",
            Description = "Copy, verify, resume",
            DescriptionAr = "ينسخ، يتحقق، يكمل",
            DescriptionLongAr = "ينقل ملفاتك ومجلداتك، وإذا توقف النقل يكمل من حيث توقف، ويتأكد أن كل ملف وصل سليمًا، ولا يغيّر الملف الأصلي.",
            DescriptionLong = "Copy files and folders with a queue that resumes, verifies every file, and asks before it fixes anything.",
            Glyph = "\uE8AB",
            Repo = "magdy111/MatboHub",
            Category = "Files",
            CategoryAr = "ملفات",
            Features = new[]
            {
                "A queue that carries on from where it stopped after a pause, a restart or a drive that went away.",
                "Every file is checked against its SHA-256 hash after the copy.",
                "A failure is one sentence: what happened, what happens next, and one button. A file open in another program is retried on its own.",
                "The source is never touched: nothing is deleted or moved out of it."
            },
            FeaturesAr = new[]
            {
                "طابور يكمل من حيث توقف بعد الإيقاف أو إعادة التشغيل أو انقطاع قرص.",
                "يُفحص كل ملف ببصمة SHA-256 بعد النسخ.",
                "الفشل جملة واحدة: ما حدث، وما سيحدث بعده، وزر واحد. والملف المفتوح في برنامج آخر يُعاد تلقائيًا.",
                "المصدر لا يُمسّ: لا يُحذف منه شيء ولا يُنقل."
            },
            Notes = "Installs to Program Files\\MatboHub\\apps\\transfer.",
            DataFolder = "Transfer"
        },
        new RegistryEntry
        {
            Id = "matbo-hub",
            Name = "MatboHub",
            Description = "Every app, one place",
            DescriptionAr = "يثبّت تطبيقاتك ويحدّثها",
            DescriptionLongAr = "يجمع تطبيقاتك كلها في شاشة واحدة، وينزّل التطبيق ويتأكد أن الملف سليم قبل تثبيته، ثم يحدّثه تلقائيًا ويحتفظ بالنسخة القديمة للرجوع إليها.",
            DescriptionLong = "The hub itself. Keep it current and it keeps everything else current.",
            Glyph = "\uE80F",
            Repo = "magdy111/MatboHub",
            Category = "Utilities",
            CategoryAr = "أدوات",
            Features = new[]
            {
                "Every app in one list, with its real icon, version and install state.",
                "Installs and updates after checking the download against its SHA-256, and keeps the previous version so a bad build can be rolled back.",
                "Removes an app completely: its files, its Start menu entry and its entry in Settings > Apps.",
                "Arabic and English, switched without a restart.",
                "Checks for updates in the background and stays in the tray."
            },
            FeaturesAr = new[]
            {
                "كل التطبيقات في قائمة واحدة، بأيقونتها ونسختها وحالة تثبيتها.",
                "يثبّت ويحدّث بعد فحص التنزيل ببصمة SHA-256، ويحتفظ بالنسخة السابقة للرجوع إليها.",
                "يزيل التطبيق بالكامل: ملفاته، ومدخله في قائمة ابدأ، ومدخله في Settings > Apps.",
                "العربية والإنجليزية، والتبديل بينهما بدون إعادة تشغيل.",
                "يفحص التحديثات في الخلفية ويبقى في شريط المهام."
            },
            Notes = "The Hub releases live in the same repository as Project Archiver, one release per app version."
        }
    };
}
