# تغييرات الصلاحيات — ملاحظات لفريق الواجهة

نظام الأدوار الثابتة القديم أُلغي. الواجهة تعتمد الآن على **الصلاحيات** القادمة من الـ API، لا على اسم الدور.
الـ API يتحقق من كل صلاحية بنفسه، فإخفاء الأزرار للراحة فقط.

## 1. ما يعرفه الواجهة عن المستخدم

`POST /api/auth/login` و`/refresh` و`GET /api/auth/me` تُرجع داخل `user` حقلاً جديداً `access`:

```json
"access": {
  "role": "CenterManager",
  "roleName": "مدير المركز",
  "rank": 50,
  "isSuperAdmin": false,
  "dataScope": "Center",
  "permissions": ["Tickets.View", "Tickets.Work", "Users.View", "..."],
  "portalOnly": false
}
```

- `portalOnly = true` ← اعرض بوابة المستفيد فقط (فتح بلاغ، بلاغاتي، التفاصيل، الردود).
- غير ذلك ← اعرض كل شاشة يملك المستخدم صلاحيتها (الجدول أدناه).
- الحسابات المعلّقة أو المرفوضة لا تستطيع الدخول أصلاً (`account_pending` / `account_rejected`).
- عند تغيير صلاحيات المستخدم قد يرجع طلب بـ 401 ← جدّد التوكن بـ `/refresh` ثم أعد جلب `/auth/me`.
- `roles[].code` في الملف الشخصي: `SuperAdmin`، `GeneralManager`، `CenterManager`، `UnitManager`، `TechnicalUser`، `NormalUser` (أو أي دور يضيفه مدير النظام). لا تعتمد على هذه الأسماء لإظهار الشاشات.

## 2. الشاشة ← الصلاحية

| الشاشة / الزر | الصلاحية |
|---|---|
| لوحة البلاغات وتفاصيلها | `Tickets.View` |
| فتح بلاغ عن متصل | `Tickets.CreateOnBehalf` |
| استلام، رد، حالة، تصنيف، حل، مرفقات، اقتراحات | `Tickets.Work` |
| تحويل التنفيذ / التصعيد / مكرر | `Tickets.Assign` / `Tickets.Escalate` / `Tickets.MarkDuplicate` |
| إلغاء بلاغ / رفع الأولوية | `Tickets.Cancel` / `Tickets.ChangePriority` |
| بوابة المستفيد | `MyTickets.Create`، `MyTickets.View` |
| الزيارات الميدانية | `FieldVisits.View`، `.Schedule`، `.Perform`، `.Manage` |
| الورديات / جدولها / مشرفها / الاحتياط | `Shifts.View` / `Shifts.ManageSchedule` / `Shifts.AssignSupervisor` / `Shifts.CallStandby` (أو مشرف الوردية الحالية) |
| تسليم الوردية | `Handovers.View`، `.Submit`، `.Receive`، `.Approve` (أو مشرف تلك الوردية) |
| قاعدة المعرفة: قراءة / كتابة / اعتماد | `Kb.View` / `Kb.Author` / `Kb.Approve` |
| القوالب (تعديل) | `Templates.Manage` |
| التقييمات / اللوحة الحية / التقارير / PDF | `Ratings.View` / `Reports.Dashboard` / `Reports.View` / `Reports.Export` |
| سجل التدقيق | `AuditLogs.View` |
| المستخدمون | `Users.View`، `.Create`، `.Edit`، `.Disable`، `.ResetPassword`، `.Unlock` |
| اختيار دور غير «مستخدم» عند الإنشاء | `Users.AssignRoles` |
| صلاحيات المستخدم المخصصة | `Users.ManagePermissions` |
| اعتماد المستفيدين | `Registrations.View`، `Registrations.Approve` |
| الأدوار | `Roles.View`، `.Create`، `.Edit`، `.Delete` |
| الصلاحيات ومصفوفتها | `Permissions.View`، `Permissions.Manage` |
| البيانات المرجعية | `Units.Manage`، `Organizations.Manage`، `Categories.Manage`، `Priorities.Manage`، `TicketStatuses.Manage`، `EscalationReasons.Manage` |
| إعدادات النظام | `Settings.Manage` |

## 3. Endpoints جديدة

| Endpoint | الغرض |
|---|---|
| `GET /api/admin/roles` · `GET/PUT/DELETE /api/admin/roles/{id}` · `POST /api/admin/roles` | إدارة الأدوار (الرمز، الاسم، الرتبة، نطاق البيانات الافتراضي) |
| `PUT /api/admin/roles/{id}/permissions` `{ "permissions": ["Tickets.View", ...] }` | توزيع صلاحيات الدور (يستبدل القائمة) |
| `GET /api/admin/permissions` | الكتالوج مجمّعاً حسب القسم |
| `GET /api/admin/permissions/matrix` | مصفوفة الأدوار × الصلاحيات (للـ Checkboxes) |
| `PUT /api/admin/permissions/{code}` | الاسم والوصف والتفعيل |
| `GET /api/admin/users/{id}/permissions` | مقارنة صلاحيات المستخدم بدوره: `inRole`، `override` (Grant/Deny)، `effective`، ونطاق البيانات |
| `PUT /api/admin/users/{id}/permissions` `{ "overrides": [{ "code", "effect", "reason" }], "dataScopeOverride": null }` | تخصيص صلاحيات مستخدم (يستبدل الاستثناءات) |
| `PUT /api/shifts/schedule/supervisor` `{ "workDate", "shiftId", "userId" }` | تعيين / تغيير / إلغاء (`userId: null`) مشرف وردية |
| `GET /api/shifts/supervisors/history?from=&to=` | سجل المشرفين |

- كل خانة وردية (`ShiftSlotDto`) فيها حقل جديد `supervisor`.
- `GET /api/admin/users` يقبل `unitId` ويرجع `roleName` و`unitId` و`isProtected` (الحساب المحمي لا يُعدَّل ولا يُوقَف).
- `GET /api/roles` يرجع `rank` و`isSystem` و`isFixed`.

## 4. رسائل الرفض (`code`) التي تستحق رسالة واضحة

`permission_required`، `self_change`، `protected_account`، `rank_too_high`، `assign_roles_required`، `super_admin_unique`،
`super_admin_fixed`، `sensitive_permission`، `permission_not_held`، `scope_too_wide`، `outside_department`،
`not_shift_supervisor`، `system_role`، `role_in_use`، `fixed_role`.

## 5. ما تغيّر في السلوك

- **نطاق البيانات:** مسؤول الوحدة ومستخدمها يريان بلاغات وحدتهم والبلاغات الجديدة التي لم تُوجَّه لوحدة بعد. مسؤول الوحدة يرى مستخدمي وحدته فقط. أي بلاغ خارج النطاق يرجع 404.
- **SignalR:** مجموعة `staff` (حدث `ticketChanged` لكل البلاغات) صارت لمن نطاقه المركز أو أوسع فقط. الآخرون يصلهم الحدث لبلاغاتهم فقط (كمالك أو منفّذ أو مستفيد).
- **المشرف** لم يعد دوراً: يُعيَّن لكل وردية من شاشة الورديات.

## 6. إعادة هيكلة الأدوار والوحدات (2026-11-25)

| الدور | الرمز | الصلاحيات |
|---|---|---|
| مدير النظام | `SuperAdmin` | كل الصلاحيات، ويخصّص صلاحيات أدوار الوحدات ومستخدميها. مدير النظام الكامل يضيف مدراء نظام آخرين بنفس صلاحياته أو أقل (بالمنع فقط) |
| المدير العام | `GeneralManager` | **ثابتة**: مشاهدة كل الصفحات والتقارير دون أي تعديل. **حساب واحد فقط** |
| مدير المركز | `CenterManager` | **ثابتة**: كل شيء عدا المستخدمين والأدوار والصلاحيات |
| مسؤول الوحدة | `UnitManager` | **قابلة للتخصيص** يمنحها مدير النظام |
| المستخدم التقني | `TechnicalUser` | **قابلة للتخصيص**؛ يعالج بلاغات وحدته |
| مستفيد | `NormalUser` | **ثابتة**: يقدّم البلاغ ويتابع بلاغاته فقط (لا قاعدة معرفة) |

- **القسم أُلغي وحلّت محله الوحدة** في القاعدة والـ API: `GET/POST/PUT /api/units`، والحقول `unitId` و`unit`
  و`unitName` و`assignedUnit` و`requesterUnit` و`toUnitId` و`defaultUnitId` بدل نظائرها `department*`. الوحدات: الكور، الفني، التقني.
- **نوع الحساب (`userType`) أُلغي** من كل الطلبات والردود.
- **الانتساب:** المستفيد (`NormalUser`) يتبع **جهة** (`organizationId` إلزامي و`unitId` فارغ)، وكل الأدوار الأخرى تتبع **وحدة**
  (`unitId` إلزامي لمسؤول الوحدة والمستخدم التقني) ولا جهة لها. المخالفة ترجع 400 على الحقل المعني. التسجيل الذاتي والجهات باقيان.
- الأدوار الثابتة: `PUT /api/admin/roles/{id}/permissions` و`PUT /api/admin/users/{id}/permissions` يرجعان 403 بالرمز `fixed_role`.
  `RoleSummary.isFixed` و`UserPermissions.isFixed` يخبران الواجهة لتعرضها للقراءة فقط.
- نطاق البيانات `Department` صار `Unit`، والصلاحية `Departments.Manage` صارت `Units.Manage`.

- `GET /api/roles` يرجع أيضاً `userCount` و`isSingle`. «المدير العام» حساب واحد ينشئه النظام عند التشغيل (`gm`): لا تعرضه في قائمة الأدوار إلا عند فتح حسابه نفسه. منحه أو تغييره من شاشة المستخدمين يرجع 403 `role_not_assignable`.
- مدير النظام الإضافي يُقيَّد بـ `PUT /api/admin/users/{id}/permissions` بقيم `Deny` فقط (`Grant` ترجع 400). مدير النظام المقيَّد يظهر `access.isSuperAdmin = false` ولا يستطيع إضافة مدير نظام أو تقييد غيره (`super_admin_required`). الحساب الأساسي المحمي لا يُقيَّد.
- **تفعيل وإيقاف الحسابات:** `POST /api/admin/users/{id}/enable` و`POST /api/admin/users/{id}/disable` (الصلاحية `Users.Disable` «تفعيل وإيقاف الحسابات»).
  الإيقاف يجعل الحالة `Suspended` وينهي جلسات المستخدم فوراً. لا يُوقف المستخدم نفسه ولا مدير النظام الأساسي، وطلبات التسجيل (`Pending`/`Rejected`) تُعالج من شاشة الاعتماد (409 `registration_account`).
- **حساب المدير العام مخفي** عن كل مستخدم آخر، بمن فيهم مدير النظام: لا يظهر في `GET /api/admin/users` ولا في قوائم `/api/directory/*`، وطلبه بالمعرّف يرجع 404. لا يراه إلا المدير العام نفسه.

## 7. المشاكل الشائعة (2026-11-25)

- `GET /api/common-issues?search=&group=` (أي مستخدم مسجّل): المشاكل الشائعة المفعّلة مجمّعة بـ `group`، مع بحث عربي/إنجليزي. الحل (`solution`) والتحقق (`verification`) يرجعان لفريق الدعم فقط، وللمستفيد `null`.
- `POST /api/common-issues` و`PUT /api/common-issues/{id}` بالصلاحية الجديدة `CommonIssues.Manage` «إدارة المشاكل الشائعة» (مدير النظام، ومدير المركز ضمن صلاحياته الثابتة).
- فتح البلاغ (`POST /api/me/tickets` و`POST /api/tickets`) يقبل `commonIssueId`: يأخذ البلاغ عنوان المشكلة وتصنيفها إن لم يُرسلا. `GET /api/tickets/{id}` يرجع `commonIssue` بالحل والتحقق للفني.
- مُدخلة مسبقاً: 14 مشكلة سويتش (المجموعة «السويتش»، التصنيف «الشبكة والإنترنت»).

## 8. تبسيط نموذج البلاغ (2026-11-25)

- حُذفت من البلاغ نهائياً (القاعدة والـ API والشاشات): `affectedItem` (النظام أو الجهاز)، `errorCode` (رمز الخطأ)، `isRecurring` (هل تتكرر)، `whatChanged` (ما الذي تغيّر قبلها).
- طلبا فتح البلاغ (`POST /api/me/tickets`، `POST /api/tickets`) لم يعودا يقبلان `title` ولا `categoryId`: العنوان يُؤخذ من المشكلة الشائعة أو يُشتق من الوصف، والتصنيف من المشكلة الشائعة أو يحدده الفني عند التصنيف.
- الحقول الباقية: `description`، `location`، `contactPhone`، `firstSeenAt`، `commonIssueId` (و`requesterId`، `priorityId`، `channel` لفتحه نيابة عن متصل).

## 9. وحدة الاستقبال، مستوى المشكلة، مخالفات الاستلام (2026-11-25)

- **كل بلاغ جديد يصل وحدة التقني أولاً** (الإعداد `Tickets.IntakeUnitId`)، ومنها يوجّهه أعضاؤها إلى الكور أو الفني بـ `POST /api/tickets/{id}/assign` مع `unitId`.
- **مستوى المشكلة (الأولوية) يحدده النموذج الذكي تلقائياً** بعد فتح البلاغ ويُسجَّل في سجل التذكرة. تغييره بـ `classify` يحتاج `Tickets.ChangePriority` «تغيير مستوى المشكلة» (لمسؤول الوحدة)، وإلا 403 `priority_requires_unit_manager`. تغيير التصنيف وحده متاح للفني.
- **مخالفات الاستلام:** عند وصول بلاغ جديد يُسجَّل كل عضو في وردية التقني لا يمسك أي تذكرة مفتوحة (إذا كان في الوردية 3 أو أكثر، `Violations.MinShiftMembers`). إذا لم يستلم أحد البلاغ خلال 15 دقيقة (`Violations.PickupMinutes`) تُسجَّل مخالفة باسم كل منهم ويُبلَّغ مسؤول الوحدة. `GET /api/violations` و`GET /api/violations/summary` بالصلاحية `Violations.View`؛ مسؤول الوحدة يرى وحدته فقط.

## 10. الجهة في التسجيل الذاتي (2026-12-22)

- `POST /api/auth/register` يقبل `organizationName` (نص يكتبه المتقدم بيده، حتى 150 حرفاً) بدل اختيار الجهة. `organizationId` ما زال مقبولاً من التطبيقات القديمة، وأحدهما إلزامي.
- `GET /api/admin/registrations` يرجع أيضاً `organizationId` و`requestedOrganization` (الاسم كما كُتب، إلى حين الاعتماد).
- `POST /api/admin/registrations/{id}/approve` يقبل `{ "organizationId": "..." }`: جهة مفعّلة، وهي إلزامية إذا كتب المتقدم اسم الجهة بيده، وإلا 400 على الحقل `organizationId`.
