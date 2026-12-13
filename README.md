# PharmacyGuard

A Windows app (Arabic interface) that helps pharmacists check a prescription before dispensing it.

![A sample prescription with warnings for a duplicate ingredient, a penicillin allergy and pregnancy](docs/screenshots/check.png)

Shown with a made-up sample patient.

It warns about:
- the same active ingredient under two brand names, and two drugs from the same class
- more than the usual maximum daily dose
- allergies and cross-allergies
- conditions such as pregnancy, asthma, kidney or liver disease
- drug interactions named in the official leaflets

Medicines can be typed by brand or generic name, in English, Arabic or Persian. Data comes from free public sources: RxNorm, openFDA, DailyMed, Health Canada, the French BDPM database and Wikipedia. Patient files stay on the pharmacy's own computer.

**Built with:** VB.NET, Windows Forms, .NET 10

**Run it:** install the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows, open a terminal in this folder and run `dotnet run`.

> This app supports the pharmacist's and doctor's judgement and does not replace it. Review the maximum doses in `Data/max_doses.json` against your local references.

The full guide in Arabic follows.

---

# PharmacyGuard – فحص الوصفة الطبية قبل الصرف (VB.NET)

## التشغيل
```powershell
dotnet run
```
أو افتح `PharmacyGuard.vbproj` في Visual Studio واضغط F5. يحتاج .NET 10 (Windows).

## طريقة الاستعمال
1. أدخل بيانات المريض: العمر، الوزن، الأمراض، الحساسية (من مجموعات أو أدوية محددة)، ثم **حفظ المريض**. يمكن فتح ملفه لاحقاً من **بحث**.
2. اكتب اسم الدواء كما هو في الوصفة (تجاري أو علمي)، والجرعة بالملغ وعدد المرات يومياً (اختياري)، ثم **إضافة** أو Enter.
3. اضغط **تحليل الوصفة**.

## ماذا يفحص البرنامج
| الفحص | المصدر |
|---|---|
| نفس المادة الفعالة تحت اسمين تجاريين (مثل Panadol + Adol) | RxNorm + القاموس المحلي |
| ازدواجية علاجية: مادتان مختلفتان من نفس الفئة (مثل Brufen + Cataflam) | تصنيف ATC من RxClass |
| تجاوز الجرعة اليومية القصوى، مجموعة من كل الأدوية التي تحتوي نفس المادة | `Data/max_doses.json` |
| الحساسية من مجموعة أو من دواء محدد، والحساسية المتصالبة (بنسلين ↔ سيفالوسبورين) | ATC + `Data/allergy_groups.json` |
| موانع الاستعمال مع أمراض المريض (حمل، ربو، كلى، كبد، قرحة...) | MED-RT + نشرات openFDA |
| تداخلات دوائية مذكورة في النشرة الرسمية | نشرات openFDA |

## مصادر البيانات (مجانية، بدون مفتاح API)
- **RxNorm / RxClass** – المكتبة الوطنية الأمريكية للطب: https://lhncbc.nlm.nih.gov/RxNav/APIs/
- **openFDA Drug Label و NDC**: https://open.fda.gov/apis/drug/
- **DailyMed**: https://dailymed.nlm.nih.gov/dailymed/app-support-web-services.cfm
- **Health Canada – Drug Product Database**: كل الأدوية في كندا، مع التركيز والشكل الدوائي. https://health-products.canada.ca/api/documentation/dpd-documentation-en.html
- **قاعدة بيانات الأدوية الفرنسية العامة (BDPM)**: كل الأدوية في فرنسا، وهي ماركات منتشرة في لبنان وسوريا والمغرب العربي والخليج (Doliprane، Spasfon، Fervex، Smecta...). المصدر: base-donnees-publique.medicaments.gouv.fr، وتُحدَّث شهرياً. يحمّل البرنامج ملفين (حوالي 6 ميغابايت) مرة كل شهر إلى `%LOCALAPPDATA%\PharmacyGuard\bdpm`، ويحوّل أسماء المواد من الفرنسية إلى الإنجليزية (ibuprofène ← ibuprofen).
- **ويكيبيديا / ويكي بيانات**: بالعربية والإنجليزية والفارسية.

تُحفظ الإجابات في `%LOCALAPPDATA%\PharmacyGuard\cache` لمدة 30 يوماً، فالأدوية التي فُحصت سابقاً تعمل بدون إنترنت.

## كيف يبحث البرنامج عن الدواء (بالترتيب)
1. **أدوية الصيدلية**: الأدوية التي أضفتموها من صفحة إدارة الأدوية (بالاسم الإنجليزي أو العربي).
2. **القائمة المدمجة**: حوالي 130 اسماً تجارياً شائعاً في المنطقة، موجودة في `Data/brands_local.json`.
3. **الأدوية الإيرانية**: أغلب الأدوية الإيرانية اسمها "المادة الفعالة + اسم الشركة" (Amoxicillin Daana، Methyldopa Darou Pakhsh، ایبوپروفن داروپخش). يعرف البرنامج حوالي 100 شركة إيرانية (بالإنجليزية والفارسية) في `Data/iran_companies.json`. يحذف اسم الشركة، ويبحث عن المادة الفعالة، ويكتب في المصدر "منتج إيراني".
4. **RxNorm**: يبحث عن الاسم كما هو.
5. **openFDA**: الأسماء التجارية على النشرات الأمريكية (مثل Mucinex DM).
6. **openFDA NDC**: دليل كل المنتجات الأمريكية، مع تركيز كل مادة.
7. **فرنسا BDPM**، ثم **Health Canada**.
8. **RxNorm التقريبي**: تطابق تقريبي وتصحيح الأخطاء الإملائية (amoxcilin ← amoxicillin). يأتي بعد المصادر الرسمية لكي لا يخمّن خطأً (Smecta ليس urea).
9. **DailyMed**: أسماء المنتجات مع مكوناتها.
10. **ويكيبيديا / ويكي بيانات**: الأسماء التجارية العالمية، والأسماء **العربية والفارسية** (إيبوبروفين، آموکسی سیلین، استامینوفن ← المادة الفعالة). يبحث في ويكيبيديا العربية والفارسية. النتيجة تظهر دائماً كـ"تحقق"، لأن ويكيبيديا قد تخلط بين المنتجات.
11. البحث بالكلمة الأولى فقط (Nexium Mups ← Nexium)، ويظهر في التقرير كتطابق تقريبي.

**ملاحظة عن إيران:** سجل الأدوية الرسمي في إيران (irc.fda.gov.ir و ttac.ir) لا يعمل إلا من داخل إيران، ولا يوجد له API عام. لذلك يعتمد البرنامج على اسم الشركة والاسم العلمي. الماركات الإيرانية ذات الاسم الخاص (مثل Gelofen ← ibuprofen) تُضاف إلى القائمة المدمجة أو من صفحة إدارة الأدوية.

الأسماء الدولية تُحوَّل تلقائياً إلى الاسم المستعمل في قواعد البيانات (paracetamol ← acetaminophen، salbutamol ← albuterol)، فيُكتشف التكرار مهما كانت التسمية.

إذا لم يجد البرنامج الدواء، يسأل: **هل تريد إضافته الآن؟**

## صفحة إدارة الأدوية 💊
- إضافة دواء: الاسم التجاري، والاسم بالعربي، والشكل الدوائي، والمواد الفعالة **بالإنجليزية** مع التركيز (mg)، وملاحظات، وصورة.
- زر **جلب المواد الفعالة من الإنترنت** يبحث في كل المصادر، ثم يعرض قائمة بالمنتجات التي وجدها مع المكونات والتركيز والشكل الدوائي. اختر المنتج المطابق لعلبتك، فتُملأ المكونات والتركيز تلقائياً.
- إذا لم يجد شيئاً، يعرض فتح بحث Google. يوجد أيضاً زرّا Google و Drugs.com.
- الأدوية المدمجة تظهر بعلامة (مدمج). عند تعديلها تُحفظ نسخة خاصة بالصيدلية.
- البيانات في `%LOCALAPPDATA%\PharmacyGuard\medicines.json`، والصور في مجلد `images`.

## الصور
اختر دواءً من جدول الوصفة فتظهر صورته بجانب الجدول: صورة الصيدلية إن وُجدت، ثم صور العلبة والنشرة من **DailyMed** (منتجات أمريكية، وقد تختلف عن العلبة المحلية). استخدم ◀ ▶ للتنقل، و**انقر على الصورة لفتحها بملء الشاشة**. في وضع ملء الشاشة: الأسهم للتنقل، وعجلة الفأرة أو + − للتكبير، والنقر على الصورة للتبديل بين ملء الشاشة والحجم الحقيقي، و Esc للإغلاق.

## تفاصيل الدواء 📄
زر **تفاصيل الدواء** أو النقر مرتين على سطر في الوصفة يفتح نافذة فيها:
- نبذة من ويكيبيديا، بالعربية إن وُجدت.
- الفئة الدوائية.
- من النشرة الرسمية: الاستعمال، والجرعة، وموانع الاستعمال، والتحذيرات، والآثار الجانبية، والتداخلات.
- الصور، وأزرار بحث في ويكيبيديا و Google و Drugs.com و DailyMed.

## ملفات البيانات
- `patients.json` – ملفات المرضى (على هذا الجهاز فقط).
- `Data/*.json` – قوائم الأمراض ومجموعات الحساسية والجرعات القصوى وأسماء الفئات. **راجع الجرعات القصوى حسب مراجعك المحلية.**

## تنبيه
البرنامج أداة مساعدة، ولا يغني عن حكم الصيدلي والطبيب. نصوص النشرات بالإنجليزية كما وردت من FDA.

## للمطور
- `PharmacyGuard.exe --selftest out.txt` يشغّل وصفة تجريبية ويكتب النتيجة في ملف.
- `PharmacyGuard.exe --snapshot window.png [meds|details|viewer]` يحفظ صورة للنافذة.
