# Transfer 1.0.5

## English

- The job card draws speed against progress instead of a plain bar, so a copy that is moving slowly and a copy that has stopped look different at a glance.
- A finished job no longer offers to change its destination, so a completed transfer cannot be pointed somewhere else after the fact.
- Adding files while a job runs appends them to that job.
- The tests wait for the state they are about instead of a fixed sleep, so they pass on a fast disk as well as a slow one.

## العربية

- بطاقة المهمة ترسم السرعة مقابل التقدّم بدل شريط عادي، فيظهر الفرق بنظرة بين نسخ يسير ببطء ونسخ توقّف.
- المهمة المنتهية لم تعد تعرض تغيير وجهتها، فلا يمكن تحويل نسخ مكتمل إلى مكان آخر بعد انتهائه.
- إضافة ملفات أثناء عمل مهمة تُلحقها بالمهمة نفسها.
- الاختبارات تنتظر الحالة التي تخصّها بدل مهلة ثابتة، فتنجح على قرص سريع كما على بطيء.
