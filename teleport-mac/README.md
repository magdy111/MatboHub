# تيليبورت (Teleport) — نسخة الماك

مدير نقل ونسخ ملفات على نفس الجهاز، نيتف Swift/SwiftUI، من غير أي اعتماد خارجي.
الشكل مأخوذ حرفيًا من السامبل اللي اتوافق عليه (٧ صور، ٢٢ ديسمبر ٢٠٢٦).

## البناء

من غير Xcode — محتاج Command Line Tools فيها Swift 5.9 أو أحدث:

```bash
chmod +x build.sh scripts/screenshots.sh
./build.sh
```

الناتج:
- `dist/Teleport.app`
- `dist/Teleport-0.1.0.zip`

لبناء يونيفرسال (arm64 + x86_64) زي ماكينات جيت هاب:

```bash
UNIVERSAL=1 ./build.sh
```

## صور حقيقية من التطبيق

```bash
./scripts/screenshots.sh
```

بيفتح التطبيق ببيانات تجريبية (`--demo`) ويصوّر نوافذه بنفسه (`--screenshot`) في `dist/screens/`، وبعدها يقفل.
الصور دي من التشغيل الحقيقي، مش رندر.

## اللي موجود في أول بيلد

- نافذة واحدة ٤٢٠×٥٨٠، زجاج النظام، شريط عنوان مخفي، اتجاه عربي RTL افتراضي وإنجليزي من القائمة.
- محرك نقل حقيقي: نسخ على chunks ٤ ميجا، استكمال من مكان القطع (journal في Application Support)، ملف فاشل مايوقفش باقي الطابور، إيقاف مؤقت/استئناف/إلغاء.
- رسم السرعة (بدل شريط التقدم) + النسبة + باقي الوقت + عدد الملفات.
- قائمة ملفات بأيقونات النظام، حالة كل ملف، وشريط تقدم للملف الشغّال.
- سحب وإفلات الملفات والمجلدات على النافذة، واختيار وجهة.
- الشريط المصغّر العائم فوق كل النوافذ + قائمة شريط القوائم.
- لوج كامل لكل خطوة في `~/Documents/Instinct Logs/Teleport.log`.

## اللي لسه مش موجود

- صفحة إعدادات كاملة (اللغة والوجهة الأخيرة بس دلوقتي).
- امتداد Finder (عشان يبقى هو الأساسي في النسخ واللصق زي ويندوز).
- إشعار الإتمام، وأيقونة التراي المرسومة (دلوقتي SF Symbol).
- الترجمة العربية للاسم في شريط القوائم (SF Symbol مؤقتًا).

## الخطوط

IBM Plex Sans Arabic وQuicksand، مرخّصة OFL، بتتحمّل من `Resources/Fonts` وقت التشغيل.
لو الخط مش موجود بيرجع لخط النظام تلقائيًا.

## ملاحظة للـ CI

`ci/teleport-mac.yml` جاهز كـworkflow لماكينات ماك على جيت هاب: انقله لـ `.github/workflows/`،
بيبني يونيفرسال ويرفع الـzip وصور الشاشة كـartifact.

---

# Teleport — Mac edition

A same-machine file copy/move manager. Native Swift/SwiftUI, no external dependencies.
The UI follows the approved sample exactly (7 screens, 22 Dec 2026).

## Build

No Xcode needed — requires Command Line Tools with Swift 5.9+:

```bash
chmod +x build.sh scripts/screenshots.sh
./build.sh
```

Output: `dist/Teleport.app` and `dist/Teleport-0.1.0.zip`.

Universal build (arm64 + x86_64):

```bash
UNIVERSAL=1 ./build.sh
```

## Real screenshots

```bash
./scripts/screenshots.sh
```

Launches the app with demo data (`--demo`) and captures its own windows (`--screenshot`) into `dist/screens/`.

## In this first build

- One 420×580 window, system glass, hidden title bar, Arabic RTL by default, English from the menu.
- Real transfer engine: 4 MB chunks, resume from a journal in Application Support, one failed file never stops the queue, pause/resume/cancel.
- Speed graph (instead of a progress line), percentage, remaining time, file count.
- File list with system icons, per-file state, active-file progress bar.
- Drag and drop files/folders, destination picker.
- Floating mini bar and a menu bar popover.
- Full step-by-step log at `~/Documents/Instinct Logs/Teleport.log`.

## Not in yet

- Full settings page (only language and last destination for now).
- Finder extension (to replace the native copy/paste the way the Windows build does).
- Completion notification, drawn menu bar icon (SF Symbol for now).
