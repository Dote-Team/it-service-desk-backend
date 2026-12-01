using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;
using ServiceDesk.Domain.Services;

namespace ServiceDesk.Infrastructure.Persistence;

public class SeedOptions
{
    public const string Section = "Seed";

    /// <summary>The super admin created on first start (only when none exists). The password comes from configuration or
    /// a secret store (Seed__AdminPassword), is used once, and should be changed after the first sign-in.</summary>
    public string AdminUserName { get; set; } = "admin";
    public string AdminEmail { get; set; } = "admin@servicedesk.local";
    public string? AdminPassword { get; set; }

    /// <summary>The general manager (one account, created by the system, never from the users screen). Created on start
    /// while none exists; the password (Seed__GeneralManagerPassword) is used once and changed afterwards.</summary>
    public string GeneralManagerUserName { get; set; } = "gm";
    public string GeneralManagerEmail { get; set; } = "gm@servicedesk.local";
    public string? GeneralManagerPassword { get; set; }

    /// <summary>Demo units / organizations matching the design (development only).</summary>
    public bool SampleData { get; set; }
}

/// <summary>
/// Idempotent seeding of reference data. Rows are matched by their stable code/name,
/// so admins can later edit labels and SLA targets without the seeder overwriting them.
/// </summary>
public class DbSeeder(
    AppDbContext db,
    RoleManager<AppRole> roleManager,
    UserManager<AppUser> userManager,
    IOptions<SeedOptions> options,
    ILogger<DbSeeder> logger)
{
    private readonly SeedOptions _options = options.Value;

    public async Task SeedAsync(CancellationToken ct = default)
    {
        await SeedPermissionsAsync(ct);
        await SeedRolesAsync(ct);
        await SeedTicketStatusesAsync(ct);
        await SeedPrioritiesAsync(ct);
        await SeedShiftsAsync(ct);
        await SeedSettingsAsync(ct);
        await SeedNamedAsync(db.EscalationReasons, EscalationReasons, n => new EscalationReason { Name = n }, ct);
        await SeedNamedAsync(db.Units, CenterUnits.Names, n => new Unit { Name = n, IsSpecialist = true }, ct);
        await SeedIntakeUnitAsync(ct);
        await SeedCategoriesAsync(ct);
        await SeedCommonIssuesAsync(ct);
        await SeedTemplatesAsync(ct);
        if (_options.SampleData) await SeedSampleDataAsync(ct);
        await SeedSuperAdminAsync();
        await SeedGeneralManagerAsync();
        if (_options.SampleData) await SeedKbArticlesAsync(ct);
        // Also where the sample articles were seeded before levels existed (matched by title; set levels stay).
        await FillTypicalLevelsAsync(db.KbArticles, KbSampleArticles.TypicalLevels, a => a.Title, (a, p) => a.PriorityId = p,
            a => a.PriorityId == null, ct);
    }

    /// <summary>
    /// The permission catalog follows the code: new codes are added, and the code-owned fields (module, order,
    /// sensitivity) are kept in step. Labels are only filled while they are still placeholders, so an
    /// administrator's renaming stays.
    /// </summary>
    private async Task SeedPermissionsAsync(CancellationToken ct)
    {
        var existing = await db.Permissions.ToDictionaryAsync(p => p.Code, ct);
        var order = 0;
        foreach (var def in PermissionCatalog.All)
        {
            order += 10;
            if (!existing.TryGetValue(def.Code, out var p))
            {
                db.Permissions.Add(new Permission
                {
                    Code = def.Code, Module = def.Module, Name = def.Name, Description = def.Description,
                    IsSensitive = def.Sensitive, SortOrder = order, IsActive = true,
                });
                continue;
            }
            if (p.Module != def.Module) p.Module = def.Module;
            if (p.SortOrder != order) p.SortOrder = order;
            if (p.IsSensitive != def.Sensitive) p.IsSensitive = def.Sensitive;
            if (p.Name == p.Code) { p.Name = def.Name; p.Description = def.Description; }
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Creates the roles of <see cref="RoleCatalog"/>. Customizable roles get their default permissions ONCE
    /// (roles.permissions_seeded_at): restarting never re-adds a permission the system admin removed. Fixed roles
    /// (<see cref="SystemRoles.Fixed"/>) are set to exactly their definition on every start, and their holders keep no
    /// per-user grants, denials or scope overrides.
    /// </summary>
    private async Task SeedRolesAsync(CancellationToken ct)
    {
        var permissionIds = await db.Permissions.ToDictionaryAsync(p => p.Code, p => p.Id, ct);
        foreach (var def in RoleCatalog.All)
        {
            var role = await roleManager.FindByNameAsync(def.Code);
            if (role is null)
            {
                role = new AppRole { Name = def.Code };
                ApplyDefinition(role, def);
                var result = await roleManager.CreateAsync(role);
                if (!result.Succeeded) throw new InvalidOperationException($"Failed to create role {def.Code}");
            }
            else if (role.PermissionsSeededAt is null)
            {
                ApplyDefinition(role, def); // first start after the migration: the renamed role takes its new definition
            }

            // The hierarchy anchors never move.
            if (def.IsSystem && (!role.IsSystem || role.Rank != def.Rank))
            {
                role.IsSystem = true;
                role.Rank = def.Rank;
            }

            if (SystemRoles.IsFixed(def.Code))
            {
                ApplyDefinition(role, def);
                var wanted = def.DefaultPermissions.Distinct().Select(c => permissionIds[c]).ToHashSet();
                var current = await db.RolePermissions.Where(rp => rp.RoleId == role.Id).ToListAsync(ct);
                db.RolePermissions.RemoveRange(current.Where(rp => !wanted.Contains(rp.PermissionId)));
                foreach (var id in wanted.Where(id => current.All(rp => rp.PermissionId != id)))
                    db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = id, GrantedAt = DateTime.UtcNow });
                role.PermissionsSeededAt ??= DateTime.UtcNow;

                var holders = db.UserRoles.Where(ur => ur.RoleId == role.Id).Select(ur => ur.UserId);
                db.UserPermissions.RemoveRange(await db.UserPermissions.Where(up => holders.Contains(up.UserId)).ToListAsync(ct));
                foreach (var u in await db.Users.Where(u => holders.Contains(u.Id) && u.DataScopeOverride != null).ToListAsync(ct))
                    u.DataScopeOverride = null;
            }
            else if (role.PermissionsSeededAt is null)
            {
                var held = await db.RolePermissions.Where(rp => rp.RoleId == role.Id).Select(rp => rp.PermissionId).ToListAsync(ct);
                foreach (var code in def.DefaultPermissions.Distinct())
                {
                    var id = permissionIds[code];
                    if (!held.Contains(id))
                        db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = id, GrantedAt = DateTime.UtcNow });
                }
                role.PermissionsSeededAt = DateTime.UtcNow;
            }
            await db.SaveChangesAsync(ct);
        }
    }

    private static void ApplyDefinition(AppRole role, RoleDefinition def)
    {
        role.DisplayName = def.DisplayName;
        role.Description = def.Description;
        role.Rank = def.Rank;
        role.DefaultDataScope = def.Scope;
        role.IsSystem = def.IsSystem;
    }

    private async Task SeedTicketStatusesAsync(CancellationToken ct)
    {
        TicketStatus[] statuses =
        [
            new() { Code = TicketStatusCodes.New, Name = "بانتظار أول رد", RequesterLabel = "استُلمت", SortOrder = 1 },
            new() { Code = TicketStatusCodes.InProgress, Name = "جارٍ الحل", RequesterLabel = "قيد المعالجة", SortOrder = 2 },
            new() { Code = TicketStatusCodes.Transferred, Name = "محوّلة", RequesterLabel = "حُوّلت إلى المختص", SortOrder = 3 },
            new() { Code = TicketStatusCodes.FieldVisit, Name = "زيارة ميدانية", RequesterLabel = "حُوّلت إلى الميداني", SortOrder = 4 },
            new() { Code = TicketStatusCodes.PendingRequester, Name = "بانتظار رد المستفيد", RequesterLabel = "بانتظار ردك", SortOrder = 5, PausesSla = true },
            new() { Code = TicketStatusCodes.AwaitingConfirmation, Name = "بانتظار تأكيد المستفيد", RequesterLabel = "بانتظار تأكيدك", SortOrder = 6, PausesSla = true },
            new() { Code = TicketStatusCodes.Closed, Name = "مغلقة", RequesterLabel = "مغلقة", SortOrder = 7, IsClosed = true },
            new() { Code = TicketStatusCodes.Cancelled, Name = "ملغاة", RequesterLabel = "ملغاة", SortOrder = 8, IsClosed = true },
        ];
        var existing = await db.TicketStatuses.Select(s => s.Code).ToListAsync(ct);
        db.TicketStatuses.AddRange(statuses.Where(s => !existing.Contains(s.Code)));
        await db.SaveChangesAsync(ct);
    }

    private async Task SeedPrioritiesAsync(CancellationToken ct)
    {
        // Owner's decision: every level is resolved within 15 minutes (fixed), and answered within the same 15 minutes.
        // The level still orders the board and decides who is alerted (P1 tells the manager). Admins can edit them via
        // PUT /api/priorities/{id}.
        Priority[] priorities =
        [
            new() { Code = "P1", Name = "حرج", Level = 1, FirstResponseMinutes = 15, ResolutionMinutes = 15, NotifyManager = true },
            new() { Code = "P2", Name = "عالٍ", Level = 2, FirstResponseMinutes = 15, ResolutionMinutes = 15 },
            new() { Code = "P3", Name = "متوسط", Level = 3, FirstResponseMinutes = 15, ResolutionMinutes = 15 },
            new() { Code = "P4", Name = "منخفض", Level = 4, FirstResponseMinutes = 15, ResolutionMinutes = 15 },
        ];
        var existing = await db.Priorities.Select(p => p.Code).ToListAsync(ct);
        db.Priorities.AddRange(priorities.Where(p => !existing.Contains(p.Code)));
        await db.SaveChangesAsync(ct);
    }

    private async Task SeedShiftsAsync(CancellationToken ct)
    {
        Shift[] shifts =
        [
            new() { Name = "الصباحية", StartTime = new(7, 0), EndTime = new(15, 0), SortOrder = 1 },
            new() { Name = "المسائية", StartTime = new(15, 0), EndTime = new(23, 0), SortOrder = 2 },
            new() { Name = "الليلية", StartTime = new(23, 0), EndTime = new(7, 0), SortOrder = 3 },
        ];
        var existing = await db.Shifts.Select(s => s.Name).ToListAsync(ct);
        db.Shifts.AddRange(shifts.Where(s => !existing.Contains(s.Name)));
        await db.SaveChangesAsync(ct);
    }

    private async Task SeedSettingsAsync(CancellationToken ct)
    {
        SystemSetting[] settings =
        [
            new() { Key = SettingKeys.Tier1MaxMinutes, Value = "15", Description = "أقصى زمن لمحاولة الحل قبل التصعيد (دقائق)" },
            new() { Key = SettingKeys.SlaWarningPercent, Value = "75", Description = "نسبة الزمن المستهلك التي يُرسل عندها تنبيه استباقي" },
            new() { Key = SettingKeys.AutoCloseAfterDays, Value = "3", Description = "إغلاق التذكرة تلقائياً إذا لم يؤكد المستفيد خلال هذه المدة (أيام)" },
            new() { Key = SettingKeys.StaleAfterMinutes, Value = "120", Description = "التذكرة المفتوحة بلا تحديث بعد هذه المدة تُعدّ متروكة (دقائق)" },
            new() { Key = SettingKeys.StandbyCallMinutes, Value = "30", Description = "زمن استدعاء احتياطي الوردية (دقائق)" },
            new() { Key = SettingKeys.TimeZone, Value = "Asia/Baghdad", Description = "المنطقة الزمنية للورديات والتقارير" },
            new() { Key = SettingKeys.IntakeUnitId, Value = "", Description = "الوحدة التي يصلها كل بلاغ جديد أولاً (التقني) ومنها يُوجَّه لباقي الوحدات" },
            new() { Key = SettingKeys.PickupViolationMinutes, Value = "15", Description = "مهلة استلام التذكرة الجديدة قبل تسجيل مخالفة على المتاحين في الوردية (دقائق)" },
            new() { Key = SettingKeys.PickupViolationMinShift, Value = "3", Description = "تُطبّق مخالفة الاستلام إذا كان في وردية الوحدة هذا العدد أو أكثر" },
            new() { Key = SettingKeys.ActivityRetentionDays, Value = "365", Description = "مدة الاحتفاظ بسجل النشاط بالأيام" },
            new() { Key = SettingKeys.PortalShareTarget, Value = "100", Description = "المستهدف: البلاغات المسجّلة عبر النظام (يسجّلها المستفيد بنفسه من البوابة) (%)" },
            new() { Key = SettingKeys.ComplianceTarget, Value = "90", Description = "المستهدف: الالتزام بأزمنة الرد والحل (%)" },
            new() { Key = SettingKeys.FcrTarget, Value = "60", Description = "المستهدف: الحل من أول تعامل FCR (%)" },
            new() { Key = SettingKeys.SatisfactionTarget, Value = "4", Description = "المستهدف: متوسط رضا المستفيدين (من 5)" },
        ];
        var existing = await db.SystemSettings.Select(s => s.Key).ToListAsync(ct);
        db.SystemSettings.AddRange(settings.Where(s => !existing.Contains(s.Key)));
        await db.SaveChangesAsync(ct);
    }

    private static readonly string[] EscalationReasons =
    [
        "صلاحيات ناقصة",
        "يحتاج فحصاً في الموقع",
        "يحتاج فريقاً مختصاً",
        "عطل في نظام أو خادم",
        "تجاوز زمن المحاولة",
    ];

    private async Task SeedCategoriesAsync(CancellationToken ct)
    {
        // Matches the knowledge-base categories in the design.
        string[] names =
        [
            "الشبكة والإنترنت", "الحسابات وكلمات المرور", "الطباعة",
            "الأجهزة", "الأنظمة الداخلية", "البريد الإلكتروني",
        ];
        await SeedNamedAsync(db.Categories, names, n => new Category { Name = n }, ct);
    }

    /// <summary>Points Tickets.IntakeUnitId at التقني while it is empty (an administrator may later point it elsewhere).</summary>
    private async Task SeedIntakeUnitAsync(CancellationToken ct)
    {
        var setting = await db.SystemSettings.FirstOrDefaultAsync(s => s.Key == SettingKeys.IntakeUnitId, ct);
        if (setting is null || !string.IsNullOrWhiteSpace(setting.Value)) return;
        var unit = await db.Units.Where(u => u.Name == CenterUnits.Intake && u.IsActive).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
        if (unit is null) return;
        setting.Value = unit.Value.ToString();
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The common issues (matched by title: an administrator's later edits stay; deleted titles come back as new).</summary>
    private async Task SeedCommonIssuesAsync(CancellationToken ct)
    {
        var existing = await db.CommonIssues.Select(i => i.Title).ToListAsync(ct);
        var categories = (await db.Categories.OrderByDescending(c => c.IsActive).ThenBy(c => c.Id)
                .Select(c => new { c.Name, c.Id }).ToListAsync(ct))
            .GroupBy(c => c.Name).ToDictionary(g => g.Key, g => g.First().Id);
        var order = 0;
        foreach (var s in CommonIssueSeeds.All)
        {
            order += 10;
            if (existing.Contains(s.Title)) continue;
            var issue = new CommonIssue
            {
                Title = s.Title, Solution = s.Solution, Verification = s.Verification, Group = s.Group,
                CategoryId = categories.TryGetValue(s.Category, out var cid) ? cid : null,
                SortOrder = order, IsActive = true, CreatedAt = DateTime.UtcNow,
            };
            issue.SearchText = ServiceDesk.Application.Features.Lookups.CommonIssueService.SearchTextOf(issue);
            db.CommonIssues.Add(issue);
        }
        await db.SaveChangesAsync(ct);
        await FillTypicalLevelsAsync(db.CommonIssues, CommonIssueSeeds.TypicalLevels, i => i.Title, (i, p) => i.PriorityId = p,
            i => i.PriorityId == null, ct);
    }

    /// <summary>"المستوى المعتاد" of the seeded problems, by title, only where none is set (an admin's choice stays).</summary>
    private async Task FillTypicalLevelsAsync<T>(DbSet<T> set, IReadOnlyDictionary<string, string> levels, Func<T, string> title,
        Action<T, Guid> assign, System.Linq.Expressions.Expression<Func<T, bool>> unset, CancellationToken ct) where T : class
    {
        var priorities = await db.Priorities.ToDictionaryAsync(p => p.Code, p => p.Id, ct);
        var changed = false;
        foreach (var item in await set.Where(unset).ToListAsync(ct))
        {
            if (levels.TryGetValue(title(item), out var code) && priorities.TryGetValue(code, out var id))
            {
                assign(item, id);
                changed = true;
            }
        }
        if (changed) await db.SaveChangesAsync(ct);
    }

    private async Task SeedTemplatesAsync(CancellationToken ct)
    {
        Template[] templates =
        [
            new()
            {
                Type = TemplateType.ProblemDescription, Name = "وصف المشكلة",
                Body = "مَن: {requester}\nأين: {location}\nماذا: {description}\nمتى: {first_seen}",
            },
            new()
            {
                Type = TemplateType.Escalation, Name = "قالب التصعيد",
                Body = "السبب: {reason}\nإلى مَن: {to}\nالوقت المستغرق: {minutes} د\nما جُرّب: {steps_tried}",
            },
            new()
            {
                Type = TemplateType.Closure, Name = "قالب الإغلاق",
                Body = "تم حل المشكلة.\nالحل المطبّق: {resolution}\nيرجى تأكيد الحل من صفحة متابعة البلاغ.",
            },
        ];
        var existing = await db.Templates.Select(t => t.Name).ToListAsync(ct);
        db.Templates.AddRange(templates.Where(t => !existing.Contains(t.Name)));
        await db.SaveChangesAsync(ct);
    }

    private async Task SeedSampleDataAsync(CancellationToken ct)
    {
        await SeedNamedAsync(db.Organizations,
            ["جهة خارجية تجريبية"],
            n => new Organization { Name = n }, ct);
    }

    /// <summary>Published demo articles by the first admin; the "ai-index" job adds their vectors.</summary>
    private async Task SeedKbArticlesAsync(CancellationToken ct)
    {
        var admin = (await userManager.GetUsersInRoleAsync(SystemRoles.SuperAdmin)).OrderBy(u => u.CreatedAt).FirstOrDefault();
        if (admin is null) return;
        // Names aren't unique (admins may create two with one name): take the active one, then the oldest.
        var categories = (await db.Categories.OrderByDescending(c => c.IsActive).ThenBy(c => c.Id)
                .Select(c => new { c.Name, c.Id }).ToListAsync(ct))
            .GroupBy(c => c.Name).ToDictionary(g => g.Key, g => g.First().Id);
        var existing = await db.KbArticles.Select(a => a.Title).ToListAsync(ct);
        var now = DateTime.UtcNow;
        foreach (var a in KbSampleArticles.All.Where(a => !existing.Contains(a.Title)))
        {
            var body = a.Body.Trim();
            db.KbArticles.Add(new KbArticle
            {
                Title = a.Title,
                Body = body,
                CategoryId = categories.TryGetValue(a.Category, out var categoryId) ? categoryId : null,
                AuthorId = admin.Id,
                Status = KbArticleStatus.Published,
                ApprovedById = admin.Id,
                ApprovedAt = now,
                ViewCount = a.Views,
                HelpfulCount = a.Helpful,
                NotHelpfulCount = a.NotHelpful,
                SearchText = ArabicText.Normalize(a.Title + "\n" + body),
            });
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The one general manager account: created while nobody holds the role (the API can't give it).</summary>
    private async Task SeedGeneralManagerAsync()
    {
        if ((await userManager.GetUsersInRoleAsync(SystemRoles.GeneralManager)).Count > 0) return;
        if (string.IsNullOrWhiteSpace(_options.GeneralManagerPassword))
        {
            logger.LogWarning("No general manager exists and Seed:GeneralManagerPassword is not set; skipping its creation.");
            return;
        }
        if (await userManager.FindByNameAsync(_options.GeneralManagerUserName) is not null)
        {
            logger.LogWarning("User name '{UserName}' is taken; the general manager was not created.", _options.GeneralManagerUserName);
            return;
        }

        var gm = new AppUser
        {
            UserName = _options.GeneralManagerUserName,
            Email = _options.GeneralManagerEmail,
            EmailConfirmed = true,
            FullName = "المدير العام",
            Status = UserStatus.Active,
            CreatedAt = DateTime.UtcNow,
        };
        var result = await userManager.CreateAsync(gm, _options.GeneralManagerPassword);
        if (!result.Succeeded)
            throw new InvalidOperationException("Failed to create the general manager: " + string.Join("; ", result.Errors.Select(e => e.Description)));
        await userManager.AddToRoleAsync(gm, SystemRoles.GeneralManager);
        logger.LogInformation("Created the general manager '{UserName}'.", gm.UserName);
    }

    /// <summary>
    /// One protected super admin, created on first start and never duplicated: if a super admin already exists the
    /// seeder only makes sure exactly one of them is the protected primary account (the configured user name, else the
    /// oldest). The API itself can't give anyone the super admin role.
    /// </summary>
    private async Task SeedSuperAdminAsync()
    {
        var admins = await userManager.GetUsersInRoleAsync(SystemRoles.SuperAdmin);
        if (admins.Count > 0)
        {
            if (admins.Any(a => a.IsProtected)) return;
            var primary = admins.FirstOrDefault(a => string.Equals(a.UserName, _options.AdminUserName, StringComparison.OrdinalIgnoreCase))
                          ?? admins.OrderBy(a => a.CreatedAt).First();
            primary.IsProtected = true;
            var updated = await userManager.UpdateAsync(primary);
            if (!updated.Succeeded) throw new InvalidOperationException("Failed to protect the super admin account.");
            logger.LogInformation("Marked '{UserName}' as the protected super admin.", primary.UserName);
            return;
        }

        if (string.IsNullOrWhiteSpace(_options.AdminPassword))
        {
            logger.LogWarning("No super admin exists and Seed:AdminPassword is not set; skipping its creation.");
            return;
        }
        if (await db.Users.AnyAsync(u => u.IsProtected))
        {
            logger.LogWarning("A protected account exists without the super admin role; not creating another one.");
            return;
        }

        var admin = new AppUser
        {
            UserName = _options.AdminUserName,
            Email = _options.AdminEmail,
            EmailConfirmed = true,
            FullName = "مدير النظام",
            Status = UserStatus.Active,
            IsProtected = true,
            CreatedAt = DateTime.UtcNow,
        };
        var result = await userManager.CreateAsync(admin, _options.AdminPassword);
        if (!result.Succeeded)
            throw new InvalidOperationException("Failed to create the super admin: " + string.Join("; ", result.Errors.Select(e => e.Description)));
        await userManager.AddToRoleAsync(admin, SystemRoles.SuperAdmin);
        logger.LogInformation("Created the super admin '{UserName}'.", admin.UserName);
    }

    private async Task SeedNamedAsync<T>(DbSet<T> set, IEnumerable<string> names, Func<string, T> create, CancellationToken ct)
        where T : class
    {
        var existing = await set.Select(e => EF.Property<string>(e, "Name")).ToListAsync(ct);
        set.AddRange(names.Where(n => !existing.Contains(n)).Select(create));
        await db.SaveChangesAsync(ct);
    }
}
