<!-- catalog:notes-ar -->

# Teleport 1.0.0

**هذه أول نسخة. اقرأ القسم الأخير قبل تشغيلها: فيه أجزاء لم تُجرَّب على ويندوز بعد.**

دليل الاستخدام الكامل بالعربية والإنجليزية: ملف `HOW-TO-AR-EN.txt` داخل الملف المضغوط، ومرفق بهذه الصفحة بصيغة markdown. فيه أول تشغيل، وتحذير ويندوز، والنسخ واللصق، والإيقاف المؤقت والاستئناف، وما يفعله مفتاح Ctrl+V وما لا يفعله.

## ما تفعله هذه النسخة

- **نافذة صغيرة على قدر المحتوى:** 420×420 وهي مطوية، وتكبر فقط عند فتح قائمة الملفات أو ظهور بطاقات القرار. تحتفظ بمقاسها ومكانها.
- **طابور نقل واحد:** أضف ملفات أو مجلدات، واختر مكان الوصول، ثم ابدأ. إيقاف مؤقت، واستئناف، وإلغاء، ومهمة جديدة.
- **الاستئناف من آخر بايت:** إذا أُغلق التطبيق أو انقطعت الكهرباء أو فُصل القرص، تعود المهمة متوقفة وتكمل من آخر بايت لكل ملف، لا من أوله.
- **تحقق SHA-256 لكل ملف** بعد نسخه. المصدر يُفتح للقراءة فقط، ولا يُعدَّل ولا يُحذف.
- **الأعطال مصنفة ومع كل عطل اقتراح:** يظهر السبب، ثم جملة «ما سيفعله»، ثم زر موافقة. لا يُنفَّذ شيء دون ضغطتك.
- **تقارير خاصة بالتطبيق:** سجل على جهازك، وتقرير عطل وسجل نجاح مختصر إلى نفس العامل (Worker) الخاص بالهاب، بمعرّف التطبيق، ودون أسماء ملفات أو مسارات أو محتوى.
- **العربية الفصحى والإنجليزية** بمفتاح واحد، مع اتجاه RTL وLTR كاملين.
- **شكل الهاب:** شبكة المسافات نفسها (8 بكسل)، والهامش نفسه (24)، والمقياس الطباعي المشترك من `assets/design/tokens.json` في مستودع الهاب. لا توجد نسخة خاصة داخل التطبيق.
- **قائمة الزر الأيمن** (اختيارية، من الإعدادات): «النقل بـ» على الملفات والمجلدات، لكل مستخدم، ودون حقن في المستكشف.
- **Ctrl+V داخل المستكشف** (اختيارية، ومفعّلة افتراضيًا): انظر القسم الأخير.

## الأرقام المقاسة

- سرعة المحرك: لا فرق مقاس على هذا الجهاز. ألفا ملف × 32 كيلوبايت: 6.36 ثانية قبل التعديل، و6.39 بعده. ملف واحد بحجم 800 ميجابايت: 2.05 ثانية قبل، و2.05 بعده. التعديل (قراءة المصدر مرة واحدة، والتوازي التكيفي) لا يزيد السرعة في الحالتين؛ ويظهر أثره إذا كان المصدر بطيئًا أو على الشبكة، ولم يُقس ذلك هنا.
- مقاس النافذة المطوية: 420×420، وكان 380 قبل شبكة المسافات؛ المحتوى يحتاج 324 بكسل، مع 44 للعنوان و52 للتذييل.

## ما جُرِّب فعليًا (على لينكس، بمحرك حقيقي وملفات حقيقية)

- النسخ والتحقق، وعدم مساس المصدر (بصمة المصدر ووقت تعديله لم يتغيرا).
- الاستئناف من بايت جزئي، والاستئناف بعد إعادة تشغيل المحرك.
- تعارض الأسماء ← «احفظ النسختين»، وفشل ملف لا يوقف الطابور، والموافقة على التخطي.
- تصنيف عشرة أسباب للفشل.
- تنقية السجل من المسارات، وسقف التقارير (3 أعطال و3 نجاحات يوميًا، و40 مشكلة مختلفة، و3 معلّقة، وصمت عند 429).
- منطق Ctrl+V كاملًا بمحاكاة: ثماني حالات، منها نقل ناجح، وفشل المحرك ← إعادة لصق، ومجلد بلا مسار ← إعادة لصق، وثلاث محاولات فاشلة ← إيقاف المفتاح وإشعار واحد، ونجاح بينها يصفّر العد، والمفتاح المغلق لا يثبّت شيئًا، وغياب المساعد ← «غير متاح».
- جميع الشاشات مرسومة من الواجهة الحقيقية: الرئيسية، والأعطال، والاستئناف، والإعدادات، والإنجليزية، والشريط الصغير، ونسخ مع شبكة المسافات.

## ما لم يُجرَّب على ويندوز (ولا يمكن تجربته هنا)

1. **غلاف Electron:** النافذة بلا إطار، والأزرار، والشريط الصغير، وأيقونة التذييل وقائمتها، وتذكّر المقعد، والتثبيت والتحديث.
2. **Ctrl+V بالكامل:** خطاف لوحة المفاتيح، وقراءة مسار مجلد المستكشف، واعتراض المفتاح، وإعادة اللصق بـ SendInput. المساعد مكتوب ويُبنى في سير العمل، لكنه لم يعمل مرة واحدة على ويندوز.
3. **قائمة الزر الأيمن** في الريجستري.
4. **الأيقونة وأيقونة التذييل** على سطح مكتب حقيقي.
5. **التوقيع والتحديث التلقائي:** غير موجودين في هذه النسخة.

## فحص الستين ثانية (شغّله على جهازك وأبلغني بالنتيجة)

1. نزّل ملف zip، وفك الضغط، ثم شغّل `Transfer.exe`. إذا ظهر تحذير ويندوز: «مزيد من المعلومات» ← «تشغيل على أي حال» (النسخة غير موقعة).
2. انسخ أي ملف كبير أو مجلدًا فيه صور (Ctrl+C) من أي مكان.
3. افتح مستكشف ويندوز، وادخل مجلدًا فارغًا، ثم اضغط **Ctrl+V**.
4. **المتوقع:** تظهر نافذة «Teleport» وفيها اسم الملف والنسبة، وتظهر الملفات في المجلد.
5. إذا لصق ويندوز بالطريقة المعتادة: افتح الإعدادات وأخبرني بما يقوله سطر «Ctrl+V» (يعمل / غير متاح)، وهل ظهرت رسالة.
6. جرّب مرة في **مجلد على سطح المكتب**، ومرة في **مجلد داخل القرص D** إن وُجد، وأخبرني إن لُصقت الملفات مرتين.

## حدود معروفة

- النوافذ التي تعمل **بصلاحيات المسؤول** لا يمكن اعتراضها؛ واللصق فيها يعمل بالطريقة المعتادة.
- إذا كان المؤشر في **شريط العنوان أو مربع البحث أو حقل إعادة التسمية**، يبقى اللصق لويندوز.
- العناصر التي لا مسار حقيقي لها (داخل أرشيف، أو من هاتف، أو عناصر افتراضية) تبقى للصق ويندوز.
- Ctrl+Shift+V وCtrl+X والسحب والإفلات وقائمة الزر الأيمن لا تُلمس.
- بعد ثلاث محاولات فاشلة متتالية، يوقف التطبيق المفتاح بنفسه ويخبرك مرة واحدة.

---

<!-- catalog:notes-en -->

# Transfer 1.0.0 (English)

Full instructions in Arabic and English: `HOW-TO-AR-EN.txt` inside the zip, and attached to this page as markdown. It covers the first run, the Windows warning, copy and paste, pause and resume, and what the Ctrl+V switch does and does not do.

First build. Read the last section before running it: some parts have never run on Windows.

What it does: a compact 420×420 window that grows only for the file list or decision cards; one transfer queue with pause, resume, cancel; resume from the last byte of each file after a close, a power cut or an unplugged drive; SHA-256 verification per file; the source opened read-only and never modified or deleted; every failure classified with a written proposal and an approve button that never runs without you; an own log plus capped, switchable failure and success reports to the Hub's private logs Worker under its own app id, with no file names, paths or content; Arabic (فصحى) and English with full RTL; the Hub look from the shared tokens in the Hub repo; an optional per-user right-click entry; and an optional Ctrl+V takeover inside Explorer, on by default.

Measured: the engine change made no measurable difference on this machine (2000×32 KB: 6.36 s before, 6.39 s after; one 800 MB file: 2.05 s both). The gain would show on a slow or network source, which was not measured here.

Proved (Linux, real engine, real files): copy and verify; source untouched; resume from a partial byte and after an engine restart; keep-both on a name conflict; a failed file does not stop the queue; approve-skip; ten classified causes; log path scrubbing and report caps; the whole Ctrl+V decision chain against fakes (8 cases); every screen rendered from the real UI.

Never run on Windows: the Electron shell (frameless window, tray, mini window, remembered bounds), the entire Ctrl+V path (keyboard hook, Explorer folder resolution, key suppression, SendInput reinjection), the right-click registration, the icon and tray on a real desktop, signing and auto-update (not in this build).

Known limits: windows running as administrator cannot be intercepted; pastes into the address bar, search box or rename field stay native; items with no real path (inside an archive, from a phone) stay native; Ctrl+Shift+V, Ctrl+X, drag and drop and the context menu are untouched; after three consecutive failures the app turns the hook off itself and says so once.
