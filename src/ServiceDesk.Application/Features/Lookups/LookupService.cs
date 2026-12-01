using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;

namespace ServiceDesk.Application.Features.Lookups;

public interface ILookupService
{
    Task<IReadOnlyList<PriorityDto>> GetPrioritiesAsync(CancellationToken ct);
    Task<PriorityDto> UpdatePriorityAsync(Guid id, UpdatePriorityRequest request, CancellationToken ct);

    Task<IReadOnlyList<TicketStatusDto>> GetTicketStatusesAsync(CancellationToken ct);
    Task<TicketStatusDto> UpdateTicketStatusAsync(Guid id, UpdateTicketStatusRequest request, CancellationToken ct);

    Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(bool includeInactive, CancellationToken ct);
    Task<CategoryDto> CreateCategoryAsync(SaveCategoryRequest request, CancellationToken ct);
    Task<CategoryDto> UpdateCategoryAsync(Guid id, SaveCategoryRequest request, CancellationToken ct);

    Task<IReadOnlyList<UnitDto>> GetUnitsAsync(bool includeInactive, CancellationToken ct);
    Task<UnitDto> CreateUnitAsync(SaveUnitRequest request, CancellationToken ct);
    Task<UnitDto> UpdateUnitAsync(Guid id, SaveUnitRequest request, CancellationToken ct);

    Task<IReadOnlyList<OrganizationDto>> GetOrganizationsAsync(bool includeInactive, CancellationToken ct);
    Task<OrganizationDto> CreateOrganizationAsync(SaveOrganizationRequest request, CancellationToken ct);
    Task<OrganizationDto> UpdateOrganizationAsync(Guid id, SaveOrganizationRequest request, CancellationToken ct);

    Task<IReadOnlyList<EscalationReasonDto>> GetEscalationReasonsAsync(bool includeInactive, CancellationToken ct);
    Task<EscalationReasonDto> CreateEscalationReasonAsync(SaveEscalationReasonRequest request, CancellationToken ct);
    Task<EscalationReasonDto> UpdateEscalationReasonAsync(Guid id, SaveEscalationReasonRequest request, CancellationToken ct);

    Task<IReadOnlyList<RoleDto>> GetRolesAsync(CancellationToken ct);
    Task<IReadOnlyList<ShiftDto>> GetShiftsAsync(CancellationToken ct);

    Task<IReadOnlyList<SystemSettingDto>> GetSettingsAsync(CancellationToken ct);
    Task<SystemSettingDto> UpdateSettingAsync(string key, UpdateSystemSettingRequest request, CancellationToken ct);
}

public class LookupService(IAppDbContext db, ICurrentUser currentUser, TimeProvider clock) : ILookupService
{
    // ---------- Priorities (fixed P1..P4; only their targets are editable) ----------

    public async Task<IReadOnlyList<PriorityDto>> GetPrioritiesAsync(CancellationToken ct) =>
        await db.Priorities.AsNoTracking().OrderBy(p => p.Level).Select(p => ToDto(p)).ToListAsync(ct);

    public async Task<PriorityDto> UpdatePriorityAsync(Guid id, UpdatePriorityRequest r, CancellationToken ct)
    {
        var p = await db.Priorities.FindAsync([id], ct) ?? throw new NotFoundException("الأولوية", id);
        p.Name = r.Name.Trim();
        p.FirstResponseMinutes = r.FirstResponseMinutes;
        p.ResolutionMinutes = r.ResolutionMinutes;
        p.NotifyManager = r.NotifyManager;
        await db.SaveChangesAsync(ct);
        return ToDto(p);
    }

    // ---------- Ticket statuses (codes and behavior are fixed; labels are editable) ----------

    public async Task<IReadOnlyList<TicketStatusDto>> GetTicketStatusesAsync(CancellationToken ct) =>
        await db.TicketStatuses.AsNoTracking().OrderBy(s => s.SortOrder).Select(s => ToDto(s)).ToListAsync(ct);

    public async Task<TicketStatusDto> UpdateTicketStatusAsync(Guid id, UpdateTicketStatusRequest r, CancellationToken ct)
    {
        var s = await db.TicketStatuses.FindAsync([id], ct) ?? throw new NotFoundException("الحالة", id);
        s.Name = r.Name.Trim();
        s.RequesterLabel = r.RequesterLabel.Trim();
        s.SortOrder = r.SortOrder;
        await db.SaveChangesAsync(ct);
        return ToDto(s);
    }

    // ---------- Categories ----------

    public async Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(bool includeInactive, CancellationToken ct) =>
        await db.Categories.AsNoTracking()
            .Where(c => includeInactive || c.IsActive)
            .OrderBy(c => c.ParentId).ThenBy(c => c.Name)
            .Select(c => ToDto(c)).ToListAsync(ct);

    public async Task<CategoryDto> CreateCategoryAsync(SaveCategoryRequest r, CancellationToken ct)
    {
        var c = new Category();
        await ApplyAsync(c, r, ct);
        db.Categories.Add(c);
        await db.SaveChangesAsync(ct);
        return ToDto(c);
    }

    public async Task<CategoryDto> UpdateCategoryAsync(Guid id, SaveCategoryRequest r, CancellationToken ct)
    {
        var c = await db.Categories.FindAsync([id], ct) ?? throw new NotFoundException("الفئة", id);
        if (await IsAncestorOrSelfAsync((p, t) => db.Categories.Where(x => x.Id == p).Select(x => x.ParentId).FirstOrDefaultAsync(t), r.ParentId, id, ct))
            throw RequestValidationException.For("parentId", "لا يمكن أن تكون الفئة أباً لنفسها أو لإحدى أمهاتها.");
        await ApplyAsync(c, r, ct);
        await db.SaveChangesAsync(ct);
        return ToDto(c);
    }

    private async Task ApplyAsync(Category c, SaveCategoryRequest r, CancellationToken ct)
    {
        if (r.ParentId is not null && !await db.Categories.AnyAsync(x => x.Id == r.ParentId, ct))
            throw RequestValidationException.For("parentId", "الفئة الأم غير موجودة.");
        if (r.DefaultPriorityId is not null && !await db.Priorities.AnyAsync(x => x.Id == r.DefaultPriorityId, ct))
            throw RequestValidationException.For("defaultPriorityId", "الأولوية غير موجودة.");
        if (r.DefaultUnitId is not null && !await db.Units.AnyAsync(x => x.Id == r.DefaultUnitId, ct))
            throw RequestValidationException.For("defaultUnitId", "الوحدة غير موجودة.");
        var name = r.Name.Trim();
        if (await db.Categories.AnyAsync(x => x.Id != c.Id && x.ParentId == r.ParentId && x.Name == name, ct))
            throw RequestValidationException.For("name", $"توجد فئة باسم «{name}» تحت نفس الفئة الأم.");

        c.Name = r.Name.Trim();
        c.ParentId = r.ParentId;
        c.DefaultPriorityId = r.DefaultPriorityId;
        c.DefaultUnitId = r.DefaultUnitId;
        c.IsActive = r.IsActive;
    }

    // ---------- Units ----------

    public async Task<IReadOnlyList<UnitDto>> GetUnitsAsync(bool includeInactive, CancellationToken ct) =>
        await db.Units.AsNoTracking()
            .Where(d => includeInactive || d.IsActive)
            .OrderBy(d => d.Name).Select(d => ToDto(d)).ToListAsync(ct);

    public async Task<UnitDto> CreateUnitAsync(SaveUnitRequest r, CancellationToken ct)
    {
        var d = new Unit();
        await ApplyAsync(d, r, ct);
        db.Units.Add(d);
        await db.SaveChangesAsync(ct);
        return ToDto(d);
    }

    public async Task<UnitDto> UpdateUnitAsync(Guid id, SaveUnitRequest r, CancellationToken ct)
    {
        var d = await db.Units.FindAsync([id], ct) ?? throw new NotFoundException("الوحدة", id);
        if (await IsAncestorOrSelfAsync((p, t) => db.Units.Where(x => x.Id == p).Select(x => x.ParentId).FirstOrDefaultAsync(t), r.ParentId, id, ct))
            throw RequestValidationException.For("parentId", "لا يمكن أن تكون الوحدة أباً لنفسها أو لأحد آبائها.");
        // The intake unit receives every new ticket: switching it off would silently stop routing and pickup checks.
        if (!r.IsActive && d.IsActive
            && await db.SystemSettings.AnyAsync(s => s.Key == SettingKeys.IntakeUnitId && s.Value == id.ToString(), ct))
            throw new BusinessRuleException("هذه وحدة استقبال البلاغات؛ غيّر وحدة الاستقبال من الإعدادات قبل إيقافها.", "intake_unit");
        await ApplyAsync(d, r, ct);
        await db.SaveChangesAsync(ct);
        return ToDto(d);
    }

    private async Task ApplyAsync(Unit d, SaveUnitRequest r, CancellationToken ct)
    {
        if (r.ParentId is not null && !await db.Units.AnyAsync(x => x.Id == r.ParentId, ct))
            throw RequestValidationException.For("parentId", "الوحدة الأب غير موجودة.");
        var name = r.Name.Trim();
        if (await db.Units.AnyAsync(x => x.Id != d.Id && x.ParentId == r.ParentId && x.Name == name, ct))
            throw RequestValidationException.For("name", $"توجد وحدة باسم «{name}» تحت نفس الوحدة الأب.");
        d.Name = r.Name.Trim();
        d.ParentId = r.ParentId;
        d.IsSpecialist = r.IsSpecialist;
        d.Location = r.Location?.Trim();
        d.IsActive = r.IsActive;
    }

    /// <summary>True when <paramref name="id"/> is <paramref name="parentId"/> or one of its ancestors (the change would make a cycle).</summary>
    private static async Task<bool> IsAncestorOrSelfAsync(Func<Guid, CancellationToken, Task<Guid?>> parentOf, Guid? parentId, Guid id, CancellationToken ct)
    {
        for (var depth = 0; parentId is { } current && depth < 64; depth++)
        {
            if (current == id) return true;
            parentId = await parentOf(current, ct);
        }
        return false;
    }

    // ---------- Organizations ----------

    public async Task<IReadOnlyList<OrganizationDto>> GetOrganizationsAsync(bool includeInactive, CancellationToken ct) =>
        await db.Organizations.AsNoTracking()
            .Where(o => includeInactive || o.IsActive)
            .OrderBy(o => o.Name).Select(o => ToDto(o)).ToListAsync(ct);

    public async Task<OrganizationDto> CreateOrganizationAsync(SaveOrganizationRequest r, CancellationToken ct)
    {
        var o = new Organization { Name = r.Name.Trim(), ContactPhone = r.ContactPhone?.Trim(), IsActive = r.IsActive };
        db.Organizations.Add(o);
        await db.SaveChangesAsync(ct);
        return ToDto(o);
    }

    public async Task<OrganizationDto> UpdateOrganizationAsync(Guid id, SaveOrganizationRequest r, CancellationToken ct)
    {
        var o = await db.Organizations.FindAsync([id], ct) ?? throw new NotFoundException("الجهة", id);
        o.Name = r.Name.Trim();
        o.ContactPhone = r.ContactPhone?.Trim();
        o.IsActive = r.IsActive;
        await db.SaveChangesAsync(ct);
        return ToDto(o);
    }

    // ---------- Escalation reasons ----------

    public async Task<IReadOnlyList<EscalationReasonDto>> GetEscalationReasonsAsync(bool includeInactive, CancellationToken ct) =>
        await db.EscalationReasons.AsNoTracking()
            .Where(x => includeInactive || x.IsActive)
            .OrderBy(x => x.Name).Select(x => new EscalationReasonDto(x.Id, x.Name, x.IsActive)).ToListAsync(ct);

    public async Task<EscalationReasonDto> CreateEscalationReasonAsync(SaveEscalationReasonRequest r, CancellationToken ct)
    {
        var x = new EscalationReason { Name = r.Name.Trim(), IsActive = r.IsActive };
        db.EscalationReasons.Add(x);
        await db.SaveChangesAsync(ct);
        return new EscalationReasonDto(x.Id, x.Name, x.IsActive);
    }

    public async Task<EscalationReasonDto> UpdateEscalationReasonAsync(Guid id, SaveEscalationReasonRequest r, CancellationToken ct)
    {
        var x = await db.EscalationReasons.FindAsync([id], ct) ?? throw new NotFoundException("سبب التصعيد", id);
        x.Name = r.Name.Trim();
        x.IsActive = r.IsActive;
        await db.SaveChangesAsync(ct);
        return new EscalationReasonDto(x.Id, x.Name, x.IsActive);
    }

    // ---------- Read-only ----------

    public async Task<IReadOnlyList<RoleDto>> GetRolesAsync(CancellationToken ct) =>
        // The general manager's role is shown to nobody.
        await db.Roles.AsNoTracking().Where(r => r.Name != SystemRoles.GeneralManager)
            .OrderByDescending(r => r.Rank).ThenBy(r => r.Name)
            .Select(r => new RoleDto(r.Id, r.Name!, r.DisplayName, r.TierLevel, r.Rank, r.IsSystem, r.UserRoles.Count())).ToListAsync(ct);

    public async Task<IReadOnlyList<ShiftDto>> GetShiftsAsync(CancellationToken ct) =>
        await db.Shifts.AsNoTracking().OrderBy(s => s.SortOrder)
            .Select(s => new ShiftDto(s.Id, s.Name, s.StartTime, s.EndTime, s.SortOrder)).ToListAsync(ct);

    // ---------- Settings ----------

    public async Task<IReadOnlyList<SystemSettingDto>> GetSettingsAsync(CancellationToken ct) =>
        await db.SystemSettings.AsNoTracking().OrderBy(s => s.Key)
            .Select(s => new SystemSettingDto(s.Key, s.Value, s.Description, s.UpdatedAt)).ToListAsync(ct);

    public async Task<SystemSettingDto> UpdateSettingAsync(string key, UpdateSystemSettingRequest r, CancellationToken ct)
    {
        var s = await db.SystemSettings.FindAsync([key], ct) ?? throw new NotFoundException("الإعداد", key);
        var value = r.Value.Trim();
        if (key == SettingKeys.IntakeUnitId)
        {
            // The unit every new ticket lands in: an active unit's id.
            if (!Guid.TryParse(value, out var unitId) || !await db.Units.AnyAsync(u => u.Id == unitId && u.IsActive, ct))
                throw RequestValidationException.For("value", "اختر وحدة فعّالة لاستقبال البلاغات.");
        }
        else ValidateSetting(key, value);
        s.Value = value;
        s.UpdatedById = currentUser.UserId;
        s.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return new SystemSettingDto(s.Key, s.Value, s.Description, s.UpdatedAt);
    }

    private static void ValidateSetting(string key, string value)
    {
        if (key == SettingKeys.TimeZone)
        {
            if (!TimeZoneInfo.TryFindSystemTimeZoneById(value, out _))
                throw RequestValidationException.For("value", "المنطقة الزمنية غير معروفة.");
            return;
        }

        // All other settings are positive integers.
        if (!int.TryParse(value, out var n) || n <= 0)
            throw RequestValidationException.For("value", "القيمة يجب أن تكون رقماً صحيحاً أكبر من صفر.");
        if (key == SettingKeys.SlaWarningPercent && n >= 100)
            throw RequestValidationException.For("value", "نسبة التنبيه يجب أن تكون أقل من 100.");
        if (key is SettingKeys.PortalShareTarget or SettingKeys.ComplianceTarget or SettingKeys.FcrTarget && n > 100)
            throw RequestValidationException.For("value", "النسبة المستهدفة لا تتجاوز 100.");
        if (key == SettingKeys.SatisfactionTarget && n > 5)
            throw RequestValidationException.For("value", "مستهدف الرضا من 1 إلى 5.");
    }

    private static PriorityDto ToDto(Priority p) =>
        new(p.Id, p.Code, p.Name, p.Level, p.FirstResponseMinutes, p.ResolutionMinutes, p.NotifyManager);
    private static TicketStatusDto ToDto(TicketStatus s) =>
        new(s.Id, s.Code, s.Name, s.RequesterLabel, s.SortOrder, s.PausesSla, s.IsClosed);
    private static CategoryDto ToDto(Category c) =>
        new(c.Id, c.Name, c.ParentId, c.DefaultPriorityId, c.DefaultUnitId, c.IsActive);
    private static UnitDto ToDto(Unit d) =>
        new(d.Id, d.Name, d.ParentId, d.IsSpecialist, d.Location, d.IsActive);
    private static OrganizationDto ToDto(Organization o) =>
        new(o.Id, o.Name, o.ContactPhone, o.IsActive);
}
