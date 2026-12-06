using System.Collections.Generic;
using MatboHub.Services;

namespace MatboHub.Models;

/// <summary>
/// One sentence per panel, saying the one thing that panel shows.
///
/// The pictures are the app's own screens, so the words are ours: a caption that names what the
/// screen is for turns a thumbnail into an argument. They are written here rather than fetched
/// from the release, because a release should not have to carry prose in two languages for the
/// Hub to be able to explain it.
/// </summary>
public static class ShotCaptions
{
    private static readonly Dictionary<string, (string En, string Ar)[]> ByApp = new()
    {
        ["project-archiver"] = new[]
        {
            ("Choose what to archive", "اختر ما تريد أرشفته"),
            ("Watch the scan count what it finds", "شاهد الفحص يعدّ ما يجده"),
            ("Restore it later, exactly as it was", "استعده لاحقًا كما كان تمامًا")
        },
        ["transfer"] = new[]
        {
            ("Pick the source and the destination", "اختر المصدر والوجهة"),
            ("Every file checked as it copies", "كل ملف يُفحص أثناء النسخ"),
            ("Resume after a stop, without starting over", "أكمل بعد التوقف دون البدء من جديد")
        },
        ["video-assets"] = new[]
        {
            ("A folder, scene by scene", "مجلد، مشهدًا بمشهد"),
            ("Notes and the script beside the frames", "الملاحظات والنص بجانب الإطارات"),
            ("Only the shots you actually used", "فقط اللقطات التي استخدمتها")
        },
        ["matbo-hub"] = new[]
        {
            ("Every app in one list", "كل التطبيقات في قائمة واحدة"),
            ("Updates that install themselves", "تحديثات تثبّت نفسها"),
            ("Arabic and English, without a restart", "العربية والإنجليزية دون إعادة تشغيل")
        }
    };

    /// <summary>The caption for one panel, in the language the Hub is showing.</summary>
    public static string For(string appId, int index)
    {
        if (!ByApp.TryGetValue(appId, out var lines) || lines.Length == 0) return "";

        var line = lines[index % lines.Length];
        return Localization.IsArabic ? line.Ar : line.En;
    }
}
