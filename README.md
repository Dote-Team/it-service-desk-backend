# IT Service Desk — Backend API

ASP.NET Core 10 Web API · SQL Server · ASP.NET Core Identity + JWT.

## Structure
```
src/ServiceDesk.Domain          Entities, enums, role & status constants
src/ServiceDesk.Application     Services (Auth, Users, Lookups), DTOs, FluentValidation validators
src/ServiceDesk.Infrastructure  EF Core (AppDbContext, configurations, migrations, seeder), JWT
src/ServiceDesk.Api             Controllers, exception → ProblemDetails, rate limiting, OpenAPI/Scalar
```

## Run (development)
Requires .NET SDK 10 and SQL Server (default: `.\SQLEXPRESS`, see `appsettings.Development.json`).

```bash
dotnet run --project src/ServiceDesk.Api
```
On start-up in Development the database `ServiceDesk` is migrated and seeded
(roles, statuses, priorities, shifts, settings, the three units, categories, templates)
and the protected super admin is created once: `admin` / `Admin@12345` (development only; elsewhere the password comes from `Seed__AdminPassword`).

- API docs (Scalar): http://localhost:5192/scalar/v1
- Health: `/health/live`, `/health/ready`
- Requests file: `src/ServiceDesk.Api/ServiceDesk.Api.http`

## Run in Visual Studio
Requires **Visual Studio 2026** (18.x) — the .NET 10 SDK (10.0.400) needs MSBuild 18; Visual Studio 2022 cannot build it.
1. Open `ServiceDesk.slnx`. Visual Studio reads `.vsconfig` and offers to install the missing workloads
   (ASP.NET and web development, Data storage and processing).
2. Set **ServiceDesk.Api** as the startup project, choose the `https` profile, press **F5**.
   The browser opens Swagger at https://localhost:7280/swagger.
3. The connection string is in `src/ServiceDesk.Api/appsettings.Development.json` → database `ServiceDesk` on `.\SQLEXPRESS`.

## Migrations
```bash
dotnet ef migrations add <Name> -p src/ServiceDesk.Infrastructure -s src/ServiceDesk.Api -o Persistence/Migrations
```

## Smart features (proposal slide 10) — "الذكاء يقترح ولا يقرر"
Everything runs on the company server: a local multilingual model (multilingual-e5-small, ONNX, MIT) installed with
`tools/download-ai-model.ps1` and configured by `Ai:ModelPath`. Without it the system uses a statistical fallback and logs a warning.

| Endpoint | Who | What |
|---|---|---|
| `GET /api/tickets/{id}/suggestions` | Staff | Suggested category and priority (incl. urgent wording → P1/P2), solutions that worked on similar tickets and approved articles (with their source), and the open original of a duplicate — each with confidence and reason |
| `POST /api/tickets/{id}/suggestions/{sid}/accept` · `/reject` | Ticket owner / assignee / overseer | The technician decides; accepting applies it with the normal rules (classify, merge) |
| `POST /api/kb/assistant` | Signed-in users | "اسأل قبل أن تفتح بلاغاً": answers by meaning from approved articles only, with the source ticket |
| `POST /api/kb/assistant/{sid}/resolved` · `/not-helpful` | The person who asked | "حُلّت المشكلة — لا حاجة للبلاغ"; a ticket opened afterwards is recorded too |
| `GET /api/kb?q=` · `POST /api/kb/suggest` | Signed-in users | Search by meaning first, then by words |

Every suggestion and its outcome is stored in `ai_suggestions` (the monthly report shows the acceptance rate); vectors live in `text_embeddings`
and the `ai-index` job (every 5 min) indexes older tickets and edited articles.

## Production configuration (environment variables / secrets — never in source)
| Key | Notes |
|---|---|
| `ConnectionStrings__Default` | SQL Server connection string |
| `Jwt__SigningKey` | ≥ 32 random characters |
| `Seed__AdminPassword` | Used once to create the first admin; change the password afterwards |
| `Cors__AllowedOrigins__0` | Frontend origin |
| `Database__MigrateOnStartup` | `false` by default outside Development; apply migrations as a deployment step |

## Auth model
- Sign-in is local for everyone: employees and external requesters use **username or email** + password.
  Company SSO (proposal slide 11) is out of scope by the project owner's decision (2026-10-18).
- Login with **username or email** + password → access token (15 min) + refresh token (7 days).
- Refresh tokens are stored hashed and **rotated**; replaying an old one revokes the whole session family.
- Lockout after 5 failed attempts (15 min); per-IP rate limit on auth endpoints.
- External requesters self-register as `Pending` and can sign in only after someone with `Registrations.Approve` approves them
  (approver, date and rejection reason are stored).
- Error responses are ProblemDetails with Arabic `title` and a machine-readable `code`.

## Users, roles and permissions (customizable RBAC)
Every user has one **role**. Staff belong to one **unit** (`units`: التقني، الكور، الفني; required for the unit roles);
a beneficiary (`NormalUser`) belongs to an **organization** (جهة) instead, never to a unit. There is no account type any more.

| Role | Arabic | Rank | Data scope | Permissions |
|---|---|---|---|---|
| `SuperAdmin` | مدير النظام | 100 | All | Every permission; customizes the unit roles and their users. The first account is protected (`users.is_protected`) and can't be restricted; a full system admin may add more system admins, with the same permissions or fewer (per-user **Deny** only). |
| `GeneralManager` | المدير العام | 90 | All | **Fixed**: view-only on every page and report (`*.View`, live dashboard, PDF). **One account, created by the system** on start (`Seed:GeneralManagerUserName`, default `gm`; password `Seed__GeneralManagerPassword`, `Gm@12345` in Development). The role can't be given or removed from the users screen (`role_not_assignable`). |
| `CenterManager` | مدير المركز | 50 | Center | **Fixed**: the whole center except users, roles and permissions. |
| `UnitManager` | مسؤول الوحدة | 20 | Unit | **Customizable** by the system admin (per role and per user). |
| `TechnicalUser` | المستخدم التقني | 10 | Unit | **Customizable**; works the tickets of their unit. |
| `NormalUser` | مستفيد | 0 | Own | **Fixed**: open a ticket and follow their own tickets only. |

- **Fixed** roles (`SystemRoles.Fixed`) take their permissions from `RoleCatalog` on every start; they can't be edited
  (`fixed_role`) and their holders get no per-user grants, denials or scope. The unit roles and any role the system admin
  adds are customizable.
- **Unit scope**: the unit's tickets (routed to it, its people's, escalated to it) plus new tickets nobody has routed or
  taken yet, so no ticket waits unseen.

- **Permissions** (`permissions`, codes in `Domain/Constants/Permissions.cs`) are checked by the API on every endpoint
  (`[HasPermission]`) and in the services. Who holds them is data: `role_permissions` (role defaults, seeded once per role)
  and `user_permissions` (per-user `Grant` / `Deny`; Deny wins). `users.data_scope_override` widens or narrows a user's scope.
- Permissions are read from the database on each request (cached per user, cleared on every change), never from the token:
  a change applies on the user's next request.
- Anti-escalation: nobody edits their own role/status/permissions; managers only act on lower ranks inside their scope;
  a permission can only be granted or withdrawn by someone holding it; sensitive ones (`Roles.*`, `Permissions.Manage`,
  `Users.AssignRoles`, `Users.ManagePermissions`, `Settings.Manage`) only by the super admin. All changes go to `audit_logs`.
- **Shift supervisor** is an assignment (`shift_supervisors`, with history), not a role: it allows approving that shift's
  handovers and calling its standby, nothing else.
- Admin API: `/api/admin/roles`, `/api/admin/permissions` (`/matrix`), `/api/admin/users/{id}/permissions`,
  `PUT /api/shifts/schedule/supervisor`, `GET /api/shifts/supervisors/history`. `/api/auth/me` returns `access`
  (role, scope, permissions, `portalOnly`) for the UI. Front-end notes: `docs/RBAC-Frontend-Changes.md`.
- Migration `RbacPermissions` converts the old eight roles (see its summary); users whose access had to be decided are listed in
  `audit_logs` (`entity = 'RoleMigration'`). End-to-end checks: `tools/rbac_test.py` (test database only).

## Background jobs (Hangfire)
Stored in the same database (schema `hangfire`). Dashboard: http://localhost:5192/hangfire (Development, local requests only).

| Job | Schedule | What it does |
|---|---|---|
| `sla-monitor` | every minute | Proactive warning at `Sla.WarningPercent` of the window, breach flags, automatic escalation to managers, Tier 1 attempt-time alert. Each event fires once per ticket. Paused tickets are skipped. |
| `auto-close` | every 15 min | Closes tickets left in "awaiting confirmation" longer than `Tickets.AutoCloseAfterDays`. |

Set `Jobs:Enabled=false` to run the API without the job server.

## Real-time (SignalR)
Hub: `/hubs/live` — pass the access token as `?access_token=...`.

| Event | Sent to | Payload |
|---|---|---|
| `notification` | the recipient | `{ id, type, message, ticketId, ticketNumber, isRead, createdAt }` |
| `ticketChanged` | all support staff + the ticket's requester | `{ ticketId, ticketNumber, statusCode }` → re-fetch the ticket / board |

Events are published only after the database transaction commits.

## Dashboard, reports & audit
| Endpoint | Who | What |
|---|---|---|
| `GET /api/dashboard/live?kpiDays=90` | Supervisor, Quality, Manager, Admin | Counters, KPIs vs targets, "needs you now", top issues + KB recommendation (cached 10 s; refresh on SignalR `ticketChanged`) |
| `GET /api/reports/kpis?from=&to=` | same | KPIs, totals, portal/phone split, per priority, per technician, AI accuracy, recommendations (default: current month) |
| `GET /api/reports/monthly.pdf?year=&month=` | same | Arabic right-to-left PDF of the monthly report |
| `GET /api/admin/audit-logs` | Manager, Admin | Who changed what (old/new values, IP). Secrets are never logged |

KPI definitions (one implementation shared by dashboard, report and PDF):
- **Portal share** — tickets created in the period that requesters submitted themselves (target `Kpi.PortalSharePercentTarget`, 70%).
- **SLA compliance** — tickets resolved in the period with neither response nor resolution late (90%).
- **FCR** — resolved by Tier 1 with no escalation, transfer, field visit or reopen (60%).
- **Satisfaction** — average rating given in the period (4 / 5).
- **Stale** — open tickets now without an owner past the Tier 1 window, or idle past `Tickets.StaleAfterMinutes` (target 0).

PDF fonts: QuestPDF needs font files registered explicitly. Defaults to Windows Tahoma (`Reports:FontFiles`);
on Linux set it to an Arabic font such as Noto Naskh Arabic. QuestPDF's Community license is free for organizations
under USD 1M annual revenue, non-profits and individuals; otherwise a commercial license is required.

## Smart features (proposal slide 10) — "الذكاء يقترح ولا يقرر"
Everything runs on the company server: a local multilingual model (multilingual-e5-small, ONNX, MIT) installed with
`tools/download-ai-model.ps1` and configured by `Ai:ModelPath`. Without it the system uses a statistical fallback and logs a warning.

| Endpoint | Who | What |
|---|---|---|
| `GET /api/tickets/{id}/suggestions` | Staff | Suggested category and priority (incl. urgent wording → P1/P2), solutions that worked on similar tickets and approved articles (with their source), and the open original of a duplicate — each with confidence and reason |
| `POST /api/tickets/{id}/suggestions/{sid}/accept` · `/reject` | Ticket owner / assignee / overseer | The technician decides; accepting applies it with the normal rules (classify, merge) |
| `POST /api/kb/assistant` | Signed-in users | "اسأل قبل أن تفتح بلاغاً": answers by meaning from approved articles only, with the source ticket |
| `POST /api/kb/assistant/{sid}/resolved` · `/not-helpful` | The person who asked | "حُلّت المشكلة — لا حاجة للبلاغ"; a ticket opened afterwards is recorded too |
| `GET /api/kb?q=` · `POST /api/kb/suggest` | Signed-in users | Search by meaning first, then by words |

Every suggestion and its outcome is stored in `ai_suggestions` (the monthly report shows the acceptance rate); vectors live in `text_embeddings`
and the `ai-index` job (every 5 min) indexes older tickets and edited articles.

## Production
See **[deploy/README.md](deploy/README.md)** (IIS, SQL permissions, secrets, backups, updates, restore).
- `deploy/publish.ps1` — publishes the API,
  generates the idempotent `migrations.sql`. The output folder must be `deploy\out` or a folder inside it.
- The app refuses to start outside Development with the development JWT key, an empty connection string,
  sample data enabled, or localhost in CORS.
- Security headers on every response, no `Server` banner, global per-user rate limit (`RateLimiting:GlobalPermitPerMinute`, 600).
- Daily maintenance job (expired refresh tokens > 30 days, read notifications > 90 days) and optional nightly
  `BACKUP DATABASE` job (`Backup:*`) — SQL Server Express has no SQL Agent.
