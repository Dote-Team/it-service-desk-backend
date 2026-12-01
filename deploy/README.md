# دليل نشر IT Service Desk API على سيرفر الشركة (Windows + IIS)

## المتطلبات على السيرفر
| المكوّن | ملاحظة |
|---|---|
| Windows Server 2019 أو أحدث | |
| IIS | مع ميزة **WebSocket Protocol** (لازمة لـ SignalR) |
| [ASP.NET Core 10 Hosting Bundle](https://dotnet.microsoft.com/download/dotnet/10.0) | **10.0.13 أو أحدث** (تحديث أكتوبر 2026 الأمني) |
| SQL Server 2019 أو أحدث | Express يكفي للبداية (حد 10 GB لكل قاعدة) |
| شهادة HTTPS | من جهة الشركة أو شهادة داخلية |

## 1) بناء حزمة النشر (على جهاز التطوير)
```powershell
powershell -ExecutionPolicy Bypass -File deploy\publish.ps1
```
ينتج:
- `deploy\out\api\` — ملفات التطبيق.
- `deploy\out\migrations.sql` — سكربت قاعدة البيانات. **آمن للتشغيل أكثر من مرة**: ينفّذ فقط الـ migrations الناقصة.

## 2) قاعدة البيانات
1. أنشئ القاعدة `ServiceDesk` (أو شغّل السكربت على قاعدة فارغة).
2. شغّل `migrations.sql` من SSMS أو:
   ```powershell
   sqlcmd -S .\SQLEXPRESS -E -d ServiceDesk -i migrations.sql
   ```
3. أنشئ حساب دخول للتطبيق بأقل صلاحيات (مثال باستخدام هوية الـ App Pool):
   ```sql
   CREATE LOGIN [IIS APPPOOL\ServiceDesk] FROM WINDOWS;
   USE ServiceDesk;
   CREATE USER [IIS APPPOOL\ServiceDesk] FOR LOGIN [IIS APPPOOL\ServiceDesk];
   ALTER ROLE db_datareader ADD MEMBER [IIS APPPOOL\ServiceDesk];
   ALTER ROLE db_datawriter ADD MEMBER [IIS APPPOOL\ServiceDesk];
   ALTER ROLE db_backupoperator ADD MEMBER [IIS APPPOOL\ServiceDesk];   -- للنسخ الاحتياطي الليلي
   -- سجل التدقيق للإضافة فقط: لا يستطيع التطبيق (ولا من يخترقه) تعديل السجل أو حذفه.
   DENY UPDATE, DELETE ON dbo.audit_logs TO [IIS APPPOOL\ServiceDesk];
   -- مؤقتاً لأول تشغيل فقط: Hangfire ينشئ جداوله (schema hangfire):
   ALTER ROLE db_ddladmin ADD MEMBER [IIS APPPOOL\ServiceDesk];
   ```
4. **بعد أول تشغيل ناجح (إلزامي):** اسحب صلاحية تعديل البنية وأوقف إنشاء الجداول:
   ```sql
   ALTER ROLE db_ddladmin DROP MEMBER [IIS APPPOOL\ServiceDesk];
   ```
   وأضف متغير البيئة `Jobs__PrepareSchema = false`. تُطبَّق الـ migrations اللاحقة بحساب مسؤول منفصل عبر `migrations.sql`، لا بحساب التطبيق.
5. حدّث SQL Server بآخر Cumulative Update أمني قبل الإطلاق.

## 3) المجلدات
أنشئ على السيرفر (المسارات قابلة للتغيير في `appsettings.Production.json`):

| المجلد | الصلاحية المطلوبة |
|---|---|
| `D:\ServiceDesk\attachments` | App Pool: قراءة/كتابة/حذف |
| `D:\ServiceDesk\logs` | App Pool: قراءة/كتابة |
| `D:\ServiceDesk\models\multilingual-e5-small` | App Pool: قراءة فقط — نموذج الميزات الذكية المحلي (انظر القسم 3-أ) |
| `D:\ServiceDesk\models\reranker-bge-m3` | App Pool: قراءة فقط — نموذج إعادة الترتيب (انظر القسم 3-أ) |
| `D:\ServiceDesk\backups` | **حساب خدمة SQL Server**: كتابة · App Pool: قراءة/حذف (لحذف النسخ القديمة) |

> المرفقات خارج مجلد الموقع عمداً: لا تُفتح إلا عبر الـ API بعد التحقق من الصلاحية.

### 3-أ) نموذج الميزات الذكية (يعمل داخل السيرفر — لا ترسل أي بيانات للخارج)
نزّله مرة واحدة (≈ 123 ميغابايت، رخصة MIT، يتحقق السكربت من بصمة SHA-256 لكل ملف):
```powershell
powershell -ExecutionPolicy Bypass -File tools\download-ai-model.ps1 -Destination D:\ServiceDesk\models\multilingual-e5-small
powershell -ExecutionPolicy Bypass -File tools\download-reranker.ps1 -Model large -Root D:\ServiceDesk\models
```
النموذج الثاني (`reranker-bge-m3`، ≈ 571 ميغابايت، رخصة Apache-2.0) يعيد ترتيب المقالات الأقرب لدقة أعلى، ومساره في `Ai:RerankerPath`.
النماذج غير موجودة في GitHub (حجمها أكبر من المسموح)، لذا يجب تنزيلها بهذين الأمرين على كل جهاز جديد.
إن لم يكن النموذج موجوداً يعمل النظام بالطريقة الإحصائية البديلة ويسجّل تحذيراً في السجل. بعد التثبيت تحسب المهمة الخلفية `ai-index` (كل 5 دقائق) متجهات التذاكر والمقالات القديمة تدريجياً.

## 4) IIS
1. انسخ `deploy\out\api\` إلى `D:\ServiceDesk\app`.
2. App Pool باسم `ServiceDesk`: **.NET CLR version = No Managed Code**، و **Start Mode = AlwaysRunning** (حتى لا تتوقف المهام الخلفية: SLA كل دقيقة، الإغلاق التلقائي، النسخ الاحتياطي).
3. الموقع: Physical path = `D:\ServiceDesk\app`، ربط HTTPS بالشهادة.
4. Advanced Settings للموقع: **Preload Enabled = True**.
5. Application Initialization مفعّلة في IIS (لنفس السبب).

## 5) الإعدادات السرّية (متغيرات بيئة — لا تُكتب في الملفات)
عرّفها على مستوى الـ App Pool (Configuration Editor → `system.applicationHost/applicationPools` → environmentVariables) أو متغيرات النظام:

| المتغير | مثال |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ConnectionStrings__Default` | `Server=.\SQLEXPRESS;Database=ServiceDesk;Trusted_Connection=True;TrustServerCertificate=True` — `TrustServerCertificate` مقبول فقط حين تكون القاعدة على نفس السيرفر؛ إن كانت على جهاز آخر فثبّت شهادة موثوقة لـ SQL Server واحذفه |
| `Jwt__SigningKey` | سلسلة عشوائية ≥ 32 حرفاً من مولّد تشفيري — توليدها: `$b = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b)` |
| `Seed__AdminPassword` | كلمة مرور قوية للمدير الأول (تُستخدم مرة واحدة فقط؛ التطبيق يرفض كلمة مرور التطوير) |
| `Jobs__PrepareSchema` | `false` بعد أول تشغيل (انظر القسم 2) |
| `Cors__AllowedOrigins__0` | عنوان الواجهة الأمامية، مثلاً `https://servicedesk.company.local` |

> التطبيق **يرفض التشغيل** في الإنتاج إذا كان مفتاح JWT هو مفتاح التطوير أو أقصر من 32 حرفاً، أو الاتصال بالقاعدة فارغاً، أو CORS يحتوي localhost.

## 6) بعد أول تشغيل
1. افحص: `https://<server>/health/ready` ← يجب أن يرجع `{"status":"Healthy",...}`.
2. سجّل الدخول بـ `admin` وكلمة المرور من `Seed__AdminPassword`، ثم **غيّرها فوراً** (`POST /api/auth/change-password`) واحذف المتغير.
3. من الإعدادات (`/api/admin/settings`): راجع أزمنة الأولويات P1–P4 (`/api/priorities`) والمستهدفات.
4. أنشئ الأقسام والجهات والمستخدمين وجدول الورديات.

## المراقبة والتشغيل
| ماذا | أين |
|---|---|
| حالة التطبيق | `/health/live` (العملية تعمل) · `/health/ready` (والقاعدة متاحة) |
| السجلات | `D:\ServiceDesk\logs\servicedesk-YYYYMMDD.log` (JSON، تُحفظ 30 يوماً) |
| المهام الخلفية | جدول `hangfire.Job` — لوحة Hangfire مفعّلة في بيئة التطوير فقط |
| النسخ الاحتياطي | يومياً 02:00 بتوقيت بغداد في `D:\ServiceDesk\backups`، يُحتفظ بـ 14 يوماً. **انسخ المجلد دورياً إلى جهاز آخر** — نسخة على نفس السيرفر لا تحمي من تعطل القرص |
| التحقق من النسخة | `RESTORE VERIFYONLY FROM DISK = 'D:\ServiceDesk\backups\ServiceDesk_....bak' WITH CHECKSUM` |

## التحديث لإصدار جديد
1. `deploy\publish.ps1` على جهاز التطوير.
2. على السيرفر: أوقف الـ App Pool ← خذ نسخة احتياطية يدوية ← شغّل `migrations.sql` الجديد ← استبدل ملفات `app` (احتفظ بـ `appsettings.Production.json` إن عدّلته) ← شغّل الـ App Pool ← افحص `/health/ready`.

## نسخة تجريبية للفرونت إند (Staging) على استضافة مشتركة مثل MonsterASP.NET
بيئة `Staging`: Swagger مفعّل، يُسمح لـ `localhost` (منافذ 3000/4200/5173) في CORS، النسخ الاحتياطي معطّل، الجداول تُنشأ تلقائياً عند أول تشغيل. **ليست للإنتاج.**
1. من لوحة الاستضافة: أنشئ موقعاً (.NET 10) وقاعدة MSSQL، وانسخ سلسلة الاتصال.
2. ابنِ الحزمة:
   ```powershell
   powershell -ExecutionPolicy Bypass -File deploy\publish-staging.ps1 -IncludeAiModel -ConnectionString "<سلسلة الاتصال من اللوحة>"
   ```
   تولّد مفتاح JWT وكلمة مرور المدير مرة واحدة في `deploy\out\staging\secrets.json` (لا تُرفع لـ Git) وتضعها في `web.config` الحزمة.
3. ارفع محتوى `deploy\out\staging\servicedesk-staging.zip` إلى جذر الموقع (File Manager ← رفع ثم فك الضغط، أو FTP).
4. افتح `https://<الموقع>/` ← Swagger. ادخل بـ `admin` وكلمة المرور من `secrets.json`.
5. لإضافة منفذ أو عنوان واجهة آخر: أضف في `web.config` متغير `Cors__AllowedOrigins__4` بالعنوان.

## الاسترجاع من نسخة احتياطية
```sql
ALTER DATABASE ServiceDesk SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
RESTORE DATABASE ServiceDesk FROM DISK = 'D:\ServiceDesk\backups\ServiceDesk_YYYYMMDD_HHMMSS.bak' WITH REPLACE, CHECKSUM;
ALTER DATABASE ServiceDesk SET MULTI_USER;
```
> المرفقات ملفات على القرص وليست داخل القاعدة: انسخ `D:\ServiceDesk\attachments` احتياطياً مع القاعدة.
