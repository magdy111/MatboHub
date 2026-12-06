# Project Archiver 0.2.7

## English

- Restore: the start button is always available. If an archive or a destination folder is missing it says which one, instead of staying greyed out with no reason.
- Restore: a list of your archives sits on the page, built from the archives the app remembers and a scan of the last archive folder. Each row restores from its own path, so you no longer have to find the file again.
- Restore: if the app refuses a request because another operation is already running, it now says so plainly and gives the button back, instead of leaving the progress line reading forever.
- Restore: every refused press writes a line to the app log.
- Archive: with no used clips the button stays disabled but the page now says why, and an empty file list no longer draws an empty card.
- Archive: the "keep missing clips" box was checked and disabled, so it looked like a choice you were not allowed to make. It is now a line that explains what actually happens: missing clips are recorded in the report and not copied.
- The side rail has real icons instead of empty squares.
- Carried over from the working branch, unpublished until now: the page is the only thing allowed to drive the app (a token made fresh on every launch, plus a host and origin check), and a failed run removes its part file so nothing is left behind.

## العربية

- الاستعادة: زر البدء متاح دائمًا. إذا نقص الأرشيف أو مجلد الاستعادة يقول أيّهما ينقص، بدل أن يبقى معطّلًا بلا سبب.
- الاستعادة: قائمة بأرشيفاتك داخل الصفحة، تُبنى من الأرشيفات التي يتذكرها التطبيق ومن فحص آخر مجلد أرشيف. كل صف يستعيد من مساره هو، فلا تحتاج إلى البحث عن الملف مرة أخرى.
- الاستعادة: إذا رفض التطبيق الطلب لأن عملية أخرى تعمل، يقول ذلك بوضوح ويعيد الزر، بدل أن يبقى سطر التقدّم عالقًا.
- الاستعادة: كل ضغطة مرفوضة تُكتب في سجل التطبيق.
- الأرشفة: عند عدم وجود مقاطع مستخدمة يبقى الزر معطّلًا لكن الصفحة تذكر السبب، وقائمة الملفات الفارغة لم تعد ترسم بطاقة فارغة.
- الأرشفة: مربع «إبقاء المقاطع المفقودة» كان محددًا ومعطّلًا، فبدا كخيار غير مسموح لك. صار سطرًا يشرح ما يحدث فعلًا: المقاطع المفقودة تُسجَّل في التقرير ولا تُنسخ.
- شريط التنقّل الجانبي صار له أيقونات حقيقية بدل المربعات الفارغة.
- منقول من فرع العمل ولم يُنشر قبل الآن: الصفحة وحدها هي المسموح لها بتشغيل التطبيق (رمز يُجدَّد مع كل تشغيل، مع فحص للمضيف والمنشأ)، والتشغيل الذي يفشل يحذف ملفه الجزئي فلا يبقى شيء خلفه.
