# دليل الاستخدام — نقل

اقرأ هذا الدليل قبل أول تشغيل. هذه النسخة الأولى، وفيها أجزاء لم تُجرَّب على ويندوز بعد؛ القسم السادس يذكرها، ويليه فحص قصير يحتاج دقيقة واحدة.

## 1. أول تشغيل

- فك ضغط ملف النسخة في مجلد ثابت على جهازك، مثل `C:\Users\<اسمك>\Apps\Transfer`، ثم شغّل `Transfer.exe` من داخله. لا تشغّله من داخل الملف المضغوط.
- لا يحتاج التطبيق إلى تثبيت، ولا إلى حساب، ولا إلى اتصال بالإنترنت.
- تظهر نافذة صغيرة (420×420) في أسفل يمين الشاشة، وهي مطوية: لا يظهر فيها إلا مكان إفلات الملفات. وتكبر عند إضافة ملفات أو عند ظهور بطاقة قرار.
- يحتفظ التطبيق بمقاس النافذة ومكانها بين التشغيلات.
- زر الإغلاق (×) يخفي النافذة ولا يوقف التطبيق: يبقى في شريط النظام، وتظهر قائمته بالزر الأيمن عليه: فتح، الشكل المصغّر، إيقاف مؤقت، استئناف، خروج. وللخروج نهائيًا اختر «خروج» من تلك القائمة.
- لإضافة ملفات: أفلتها في النافذة، أو انقر مكان الإفلات لاختيارها، أو استخدم زر «إضافة». ثم اختر مكان النقل بزر «تغيير»، ثم اضغط «ابدأ النقل».

## 2. تحذير ويندوز عند أول تشغيل (SmartScreen)

- النسخة غير موقعة رقميًا، فيظهر تحذير ويندوز: «Windows protected your PC».
- اضغط «More info»، ثم «Run anyway».
- يظهر التحذير عند تشغيل أول نسخة تنزّلها، ولا يظهر في التشغيل العادي بعد ذلك.
- التوقيع الرقمي غير موجود في هذه النسخة؛ ويمكن إضافته في نسخة لاحقة إن أردت ألا يظهر التحذير.

## 3. النسخ واللصق

- Ctrl+C لا يُمَس: النسخ في ويندوز يبقى كما هو دائمًا.
- داخل نافذة التطبيق لا يوجد لصق: الملفات تدخل بالإفلات، أو بالنقر للاختيار، أو من قائمة الزر الأيمن إن فعّلتها.
- اللصق داخل المستكشف: انسخ الملفات (Ctrl+C) من أي مكان، وافتح مجلد الهدف في مستكشف ويندوز، واضغط Ctrl+V. إن كان مفتاح Ctrl+V مفعّلًا، وهو مفعّل افتراضيًا، ينقلها التطبيق بمحركه: يظهر في النافذة اسم الملف والنسبة، ويستأنف عند الانقطاع، ويتحقق من كل ملف. وإن تعذر أي جزء من السلسلة، يلصق ويندوز بالطريقة المعتادة.
- في مجلد على الشبكة أو على قرص خارجي، انتبه إلى المساحة الفارغة: يظهر مقدارها في التطبيق عند اختيار مكان النقل.

## 4. الإيقاف المؤقت والاستئناف

- «إيقاف مؤقت»، من النافذة أو من قائمة شريط النظام، يوقف النقل بعد الملف الجاري.
- «استئناف» يكمل من آخر بايت لكل ملف، لا من أوله.
- إذا أُغلق التطبيق، أو انقطعت الكهرباء، أو فُصل القرص، تعود المهمة متوقفة عند التشغيل التالي، وتكمل من حيث توقفت.
- «إلغاء» يوقف المهمة الحالية، و«مهمة جديدة» يفرّغ الطابور.
- لإعادة المحاولة على الملفات الفاشلة وحدها: «أعد محاولة الملفات الفاشلة».
- المصدر لا يُعدَّل ولا يُحذف في أي حالة، ويُفتح للقراءة فقط.

## 5. مفتاح Ctrl+V: ما يفعله وما لا يفعله

ما يفعله عندما يكون مفعّلًا:

- داخل مجلد في المستكشف، عند الضغط على Ctrl+V، ينقل الملفات الموجودة في الحافظة بمحرك التطبيق: طابور، وإيقاف واستئناف، وتحقق SHA-256 لكل ملف، واستئناف بعد إعادة التشغيل.
- يُظهر نافذة التطبيق بحالة النقل.
- بعد ثلاث محاولات فاشلة متتالية يوقف نفسه، ويعود Ctrl+V إلى ويندوز، ويخبرك مرة واحدة. ويمكنك تشغيله مرة أخرى من الإعدادات.

ما لا يفعله:

- لا يعترض النوافذ التي تعمل بصلاحيات المسؤول؛ اللصق فيها يبقى لويندوز.
- لا يعمل إذا كان المؤشر في شريط العنوان أو مربع البحث أو حقل إعادة التسمية؛ يبقى اللصق لويندوز.
- لا يعمل على العناصر التي لا مسار حقيقي لها، مثل عنصر داخل أرشيف، أو عنصر من هاتف، أو عنصر افتراضي؛ يبقى اللصق لويندوز.
- لا يلمس Ctrl+X، ولا Ctrl+Shift+V، ولا السحب والإفلات، ولا قائمة الزر الأيمن.
- لا يقرأ الحافظة إلا عند الضغط على Ctrl+V، ولا يرسل محتواها إلى أي مكان.
- لا يعمل إن لم يكن المساعد الأصلي مبنيًا على جهازك؛ ويظهر في الإعدادات: «غير متاح على هذا الجهاز».

التبديل: الإعدادات ← «اجعل Ctrl+V يعمل بمحرك التطبيق داخل المستكشف». وسطر الحالة تحته يقول أحد ثلاثة: «يعمل الآن داخل المستكشف»، أو «متوقف: يعود Ctrl+V إلى نسخ ويندوز»، أو «غير متاح على هذا الجهاز، ويعمل Ctrl+V بالطريقة المعتادة».

## 6. ما لم يُجرَّب على ويندوز بعد

1. غلاف Electron: النافذة بلا إطار، وأزرارها، والشكل المصغّر، وأيقونة شريط النظام وقائمته، وتذكّر المقاس والمكان.
2. سلسلة Ctrl+V كاملة: خطاف لوحة المفاتيح، وقراءة مسار مجلد المستكشف، واعتراض المفتاح، وإعادة اللصق.
3. تسجيل قائمة الزر الأيمن في الريجستري.
4. الأيقونة وأيقونة شريط النظام على سطح مكتب حقيقي.
5. التوقيع الرقمي والتحديث التلقائي: غير موجودين في هذه النسخة.

## 7. فحص الدقيقة

1. شغّل `Transfer.exe`، وتجاوز تحذير ويندوز إن ظهر.
2. انسخ مجلدًا فيه صور (Ctrl+C).
3. افتح مستكشف ويندوز، وادخل مجلدًا فارغًا، واضغط Ctrl+V.
4. المتوقع: تظهر نافذة نقل فيها اسم الملف والنسبة، وتظهر الملفات في المجلد.
5. إن لصق ويندوز بالطريقة المعتادة: افتح الإعدادات، وأبلغ بما يقوله سطر Ctrl+V، وهل ظهرت رسالة.
6. جرّب مجلدًا على سطح المكتب، ومجلدًا على قرص آخر إن وُجد، وأبلغ إن لُصقت الملفات مرتين.

---

# Transfer — How to use

Read this before the first run. This is the first build, and some parts have never run on Windows; section 6 lists them, and section 7 is a one-minute check.

## 1. First run

- Unzip the download into a fixed folder on the PC, for example `C:\Users\<you>\Apps\Transfer`, then run `Transfer.exe` from inside it. Do not run it from inside the zip.
- The app needs no installation, no account and no internet connection.
- A small window (420×420) opens at the bottom right of the screen, collapsed: only the drop area shows. It grows when you add files or when a decision card appears.
- The window's size and position are remembered between runs.
- The close button (×) hides the window; it does not stop the app. It stays in the notification area, and right-clicking its icon opens: Open, Mini window, Pause, Resume, Quit. To stop it for good, choose Quit there.
- To add files: drop them on the window, click the drop area to choose them, or use Add. Then pick the destination with Change, and press Start.

## 2. The Windows warning on first run (SmartScreen)

- This build is not code-signed, so Windows shows "Windows protected your PC".
- Press "More info", then "Run anyway".
- The warning appears when you first run a downloaded build, and not on normal runs after that.
- Code signing is not in this build. It can be added in a later build if you want the warning gone.

## 3. Copy and paste

- Ctrl+C is untouched: copying in Windows works exactly as before.
- There is no paste inside the app window. Files come in by dropping, by clicking to choose, or from the right-click entry if you turn it on.
- Pasting inside Explorer: copy the files (Ctrl+C) from anywhere, open the target folder in Windows Explorer, and press Ctrl+V. With the Ctrl+V switch on, which is the default, the app copies them with its own engine: the window shows the file name and the percentage, the job resumes after an interruption, and every file is verified. If any step in the chain fails, Windows pastes normally.
- On a network folder or an external drive, watch the free space: the app shows it when you pick the destination.

## 4. Pause and resume

- Pause, from the window or from the notification-area menu, stops after the file in progress.
- Resume continues from the last byte of each file, not from the start.
- If the app is closed, the power is cut, or the drive is unplugged, the job comes back paused on the next run and continues where it stopped.
- Cancel stops the current job; New job clears the queue.
- To retry only the files that failed: Retry failed.
- The source is never modified or deleted, and is opened read-only.

## 5. The Ctrl+V switch: what it does and does not do

What it does when it is on:

- In a folder in Explorer, pressing Ctrl+V copies the files on the clipboard with the app's engine: a queue, pause and resume, SHA-256 verification per file, and resume after a restart.
- It brings up the app window with the transfer state.
- After three consecutive failed attempts it turns itself off, Ctrl+V goes back to Windows, and it tells you once. You can turn it on again in Settings.

What it does not do:

- It does not intercept windows running as administrator; pasting there stays native.
- It does not act when the cursor is in the address bar, the search box or a rename field; pasting there stays native.
- It does not act on items with no real path, such as an item inside an archive, an item from a phone, or a virtual item; pasting there stays native.
- It does not touch Ctrl+X, Ctrl+Shift+V, drag and drop, or the right-click menu.
- It reads the clipboard only when Ctrl+V is pressed, and sends its contents nowhere.
- It does not work if the native helper was not built on your PC; Settings then says "Not available on this PC".

The switch: Settings, then "Let our Ctrl+V copy inside Explorer". The state line under it says one of three things: "Active inside Explorer", "Off: Ctrl+V is Windows copy again", or "Not available on this PC, and Ctrl+V works normally".

## 6. What has never run on Windows

1. The Electron shell: the frameless window and its buttons, the mini window, the notification-area icon and its menu, and the remembered size and position.
2. The whole Ctrl+V chain: the keyboard hook, reading the Explorer folder path, suppressing the key, and reinjecting the paste.
3. Registering the right-click entry in the registry.
4. The icon and the notification-area icon on a real desktop.
5. Code signing and auto-update: not in this build.

## 7. The one-minute check

1. Run `Transfer.exe`, and get past the Windows warning if it appears.
2. Copy a folder with some photos in it (Ctrl+C).
3. Open Windows Explorer, go into an empty folder, and press Ctrl+V.
4. Expected: a Transfer window with the file name and percentage, and the files appear in the folder.
5. If Windows pasted the usual way: open Settings and report what the Ctrl+V line says, and whether any message appeared.
6. Try a folder on the Desktop, and a folder on another drive if there is one, and report if the files were pasted twice.
