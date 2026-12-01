using FluentValidation;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Lookups;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;
using ServiceDesk.Domain.Services;

namespace ServiceDesk.Application.Features.Shifts;

// ---------------- DTOs ----------------

public record ShiftMemberDto(Guid UserId, string FullName, string? RoleTitle, bool IsStandby);

/// <summary>One shift occurrence. Times are UTC; <see cref="WorkDate"/> is the local date the shift starts.</summary>
/// <param name="Supervisor">The shift supervisor (an assignment, not a role); null when none is set.</param>
public record ShiftSlotDto(
    ShiftDto Shift,
    DateOnly WorkDate,
    DateTime StartsAt,
    DateTime EndsAt,
    IReadOnlyList<ShiftMemberDto> Members,
    ShiftMemberDto? Supervisor = null);

/// <summary>Sets (UserId) or clears (null) the supervisor of one shift occurrence.</summary>
public record SetShiftSupervisorRequest(DateOnly WorkDate, Guid ShiftId, Guid? UserId);

/// <summary>One supervisor assignment (current when EndedAt is null).</summary>
public record ShiftSupervisorHistoryItem(
    Guid Id, string ShiftName, DateOnly WorkDate, UserRefLite Supervisor,
    UserRefLite? AssignedBy, DateTime AssignedAt, UserRefLite? EndedBy, DateTime? EndedAt);

public record UserRefLite(Guid Id, string FullName);

public record CurrentShiftDto(ShiftSlotDto Current, ShiftSlotDto? Next, int StandbyCallMinutes);

/// <summary>"الورديات — المركز لا يُخلى أبداً": the day's shifts with handover state.</summary>
public record ShiftDayItem(ShiftSlotDto Slot, bool IsCurrent, bool IsPast, HandoverState Handover);

public record HandoverState(int Submitted, int Received, int Approved);

public record ShiftMemberInput(Guid UserId, bool IsStandby = false);

/// <summary>Replaces the members of one shift slot.</summary>
public record SetShiftMembersRequest(DateOnly WorkDate, Guid ShiftId, IReadOnlyList<ShiftMemberInput> Members);

public record CallStandbyRequest(string Reason);

/// <summary>Work dates the schedule accepts; keeps date arithmetic (overnight shifts, ±1 day) far from DateOnly's limits.</summary>
public static class WorkDates
{
    public static readonly DateOnly Min = new(2000, 1, 1);
    public static readonly DateOnly Max = new(2100, 12, 31);
    public const string Message = "التاريخ يجب أن يكون بين 2000-01-01 و 2100-12-31.";

    public static bool IsValid(DateOnly date) => date >= Min && date <= Max;

    public static void Ensure(DateOnly date, string field)
    {
        if (!IsValid(date)) throw RequestValidationException.For(field, Message);
    }
}

public class SetShiftMembersRequestValidator : AbstractValidator<SetShiftMembersRequest>
{
    public SetShiftMembersRequestValidator()
    {
        RuleFor(x => x.WorkDate).Must(WorkDates.IsValid).WithMessage(WorkDates.Message);
        RuleFor(x => x.ShiftId).NotEmpty();
        RuleFor(x => x.Members).NotNull();
        RuleForEach(x => x.Members).NotNull().WithMessage("عنصر فارغ في قائمة الأعضاء.");
        RuleFor(x => x.Members).Must(m => m.Where(x => x is not null).Select(x => x.UserId).Distinct().Count() == m.Count(x => x is not null))
            .When(x => x.Members is not null)
            .WithMessage("لا يمكن تكرار الفني في نفس الوردية.");
    }
}

public class SetShiftSupervisorRequestValidator : AbstractValidator<SetShiftSupervisorRequest>
{
    public SetShiftSupervisorRequestValidator()
    {
        RuleFor(x => x.WorkDate).Must(WorkDates.IsValid).WithMessage(WorkDates.Message);
        RuleFor(x => x.ShiftId).NotEmpty();
    }
}

public class CallStandbyRequestValidator : AbstractValidator<CallStandbyRequest>
{
    public CallStandbyRequestValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
}

// ---------------- Service ----------------

public interface IShiftService
{
    Task<CurrentShiftDto> GetCurrentAsync(CancellationToken ct);
    Task<IReadOnlyList<ShiftDayItem>> GetDayAsync(DateOnly? workDate, CancellationToken ct);
    Task<IReadOnlyList<ShiftSlotDto>> GetScheduleAsync(DateOnly? from, DateOnly? to, CancellationToken ct);
    Task<ShiftSlotDto> SetMembersAsync(SetShiftMembersRequest request, CancellationToken ct);
    Task<int> CallStandbyAsync(CallStandbyRequest request, CancellationToken ct);

    Task<ShiftSlotDto> SetSupervisorAsync(SetShiftSupervisorRequest request, CancellationToken ct);
    Task<IReadOnlyList<ShiftSupervisorHistoryItem>> GetSupervisorHistoryAsync(DateOnly? from, DateOnly? to, CancellationToken ct);

    /// <summary>Supervisor(s) of the shift running at <paramref name="utcNow"/>.</summary>
    Task<IReadOnlyList<Guid>> CurrentSupervisorIdsAsync(DateTime utcNow, CancellationToken ct);

    /// <summary>Whether the user currently supervises that shift occurrence.</summary>
    Task<bool> IsSupervisorAsync(Guid userId, Guid shiftId, DateOnly workDate, CancellationToken ct);

    /// <summary>Users working the shift running at <paramref name="utcNow"/> (standby excluded unless asked).</summary>
    Task<IReadOnlyList<Guid>> OnDutyUserIdsAsync(DateTime utcNow, bool includeStandby, CancellationToken ct);

    /// <summary>The shift occurrence running at a UTC moment, plus the one after it.</summary>
    Task<(ShiftWindow Current, ShiftWindow? Next)?> ResolveAsync(DateTime utcNow, CancellationToken ct);

    Task<TimeZoneInfo> TimeZoneAsync(CancellationToken ct);
}

public class ShiftService(
    IAppDbContext db,
    ICurrentUser me,
    ISettingsProvider settings,
    INotifier notifier,
    IHiddenAccounts hidden,
    TimeProvider clock) : IShiftService
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<CurrentShiftDto> GetCurrentAsync(CancellationToken ct)
    {
        var zone = await TimeZoneAsync(ct);
        var resolved = await ResolveAsync(Now, ct)
            ?? throw new BusinessRuleException("لا توجد وردية تغطي الوقت الحالي. راجع أوقات الورديات.", "no_current_shift");

        var windows = new List<ShiftWindow> { resolved.Current };
        if (resolved.Next is not null) windows.Add(resolved.Next);
        var slots = await SlotsAsync(windows, zone, ct);
        return new CurrentShiftDto(slots[0], slots.ElementAtOrDefault(1),
            await settings.GetIntAsync(SettingKeys.StandbyCallMinutes, 30, ct));
    }

    public async Task<IReadOnlyList<ShiftDayItem>> GetDayAsync(DateOnly? workDate, CancellationToken ct)
    {
        if (workDate is { } requested) WorkDates.Ensure(requested, "date");
        var zone = await TimeZoneAsync(ct);
        var current = (await ResolveAsync(Now, ct))?.Current;
        var date = workDate ?? current?.WorkDate ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(Now, zone));
        var windows = ShiftCalendar.Day(await ShiftsAsync(ct), date);
        var slots = await SlotsAsync(windows, zone, ct);

        var handovers = await db.ShiftHandovers.AsNoTracking()
            .Where(h => h.HandoverDate == date)
            .GroupBy(h => new { h.FromShiftId, h.Status })
            .Select(g => new { g.Key.FromShiftId, g.Key.Status, Count = g.Count() })
            .ToListAsync(ct);

        var nowLocal = TimeZoneInfo.ConvertTimeFromUtc(Now, zone);
        return windows.Select((w, i) => new ShiftDayItem(
            slots[i],
            current is not null && current.Shift.Id == w.Shift.Id && current.WorkDate == w.WorkDate,
            w.LocalEnd <= nowLocal,
            new HandoverState(
                handovers.Where(h => h.FromShiftId == w.Shift.Id && h.Status == HandoverStatus.Submitted).Sum(h => h.Count),
                handovers.Where(h => h.FromShiftId == w.Shift.Id && h.Status == HandoverStatus.Received).Sum(h => h.Count),
                handovers.Where(h => h.FromShiftId == w.Shift.Id && h.Status == HandoverStatus.Approved).Sum(h => h.Count))))
            .ToList();
    }

    public async Task<IReadOnlyList<ShiftSlotDto>> GetScheduleAsync(DateOnly? fromDate, DateOnly? toDate, CancellationToken ct)
    {
        if (fromDate is not { } from) throw RequestValidationException.For("from", "حدد بداية الفترة.");
        if (toDate is not { } to) throw RequestValidationException.For("to", "حدد نهاية الفترة.");
        WorkDates.Ensure(from, "from");
        WorkDates.Ensure(to, "to");
        if (to < from || to.DayNumber - from.DayNumber > 62)
            throw RequestValidationException.For("to", "المدة يجب أن تكون بين يوم و 62 يوماً.");
        var zone = await TimeZoneAsync(ct);
        var shifts = await ShiftsAsync(ct);
        var windows = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1)
            .SelectMany(d => ShiftCalendar.Day(shifts, from.AddDays(d))).ToList();
        return await SlotsAsync(windows, zone, ct);
    }

    public async Task<ShiftSlotDto> SetMembersAsync(SetShiftMembersRequest r, CancellationToken ct)
    {
        var shift = await db.Shifts.FirstOrDefaultAsync(s => s.Id == r.ShiftId, ct)
            ?? throw RequestValidationException.For("shiftId", "الوردية غير موجودة.");

        var ids = r.Members.Select(m => m.UserId).ToList();
        var valid = await db.SupportStaff().Where(u => ids.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct);
        var invalid = ids.Except(valid).ToList();
        if (invalid.Count > 0)
            throw RequestValidationException.For("members", $"مستخدمون غير صالحين للوردية: {string.Join(", ", invalid)}");

        var existing = await db.ShiftAssignments.Where(a => a.WorkDate == r.WorkDate && a.ShiftId == r.ShiftId).ToListAsync(ct);
        var day = $"{shift.Name} بتاريخ {r.WorkDate:yyyy-MM-dd} ({shift.StartTime:HH:mm}–{shift.EndTime:HH:mm})";
        foreach (var a in existing.Where(a => !ids.Contains(a.UserId)))
        {
            db.ShiftAssignments.Remove(a);
            notifier.Notify(a.UserId, NotificationType.ShiftAssigned, $"أُزلت من الوردية {day}.");
        }
        foreach (var m in r.Members)
        {
            var row = existing.FirstOrDefault(a => a.UserId == m.UserId);
            var role = m.IsStandby ? "احتياطياً" : "مناوباً";
            if (row is null)
            {
                db.ShiftAssignments.Add(new ShiftAssignment { ShiftId = shift.Id, UserId = m.UserId, WorkDate = r.WorkDate, IsStandby = m.IsStandby });
                notifier.Notify(m.UserId, NotificationType.ShiftAssigned, $"أُضفت إلى الوردية {day} {role}.");
            }
            else if (row.IsStandby != m.IsStandby)
            {
                row.IsStandby = m.IsStandby;
                notifier.Notify(m.UserId, NotificationType.ShiftAssigned, $"أصبحت {role} في الوردية {day}.");
            }
        }
        await db.SaveChangesAsync(ct);

        var zone = await TimeZoneAsync(ct);
        return (await SlotsAsync([ShiftCalendar.Window(shift, r.WorkDate)], zone, ct))[0];
    }

    public async Task<int> CallStandbyAsync(CallStandbyRequest r, CancellationToken ct)
    {
        var resolved = await ResolveAsync(Now, ct)
            ?? throw new BusinessRuleException("لا توجد وردية حالية.", "no_current_shift");
        // The permission, or being the supervisor of the shift on duty (that power ends with the shift).
        if (!me.Has(Permissions.Shifts.CallStandby)
            && !await IsSupervisorAsync(me.RequireUserId(), resolved.Current.Shift.Id, resolved.Current.WorkDate, ct))
            throw new ForbiddenException("استدعاء الاحتياط لمشرف الوردية الحالية أو لمن يملك الصلاحية.", "not_shift_supervisor");
        var standby = await db.ShiftAssignments
            .Where(a => a.WorkDate == resolved.Current.WorkDate && a.ShiftId == resolved.Current.Shift.Id && a.IsStandby)
            .Select(a => a.UserId).ToListAsync(ct);
        if (standby.Count == 0)
            throw new BusinessRuleException("لا يوجد احتياطي معلن لهذه الوردية.", "no_standby");

        var minutes = await settings.GetIntAsync(SettingKeys.StandbyCallMinutes, 30, ct);
        var caller = await hidden.PublicNameAsync(me.RequireUserId(), ct);
        notifier.Notify(standby, NotificationType.StandbyCall,
            $"استدعاء احتياطي الوردية {resolved.Current.Shift.Name}: يرجى الحضور خلال {minutes} دقيقة. السبب: {r.Reason.Trim()} — {caller}");
        await db.SaveChangesAsync(ct);
        return standby.Count;
    }

    public async Task<ShiftSlotDto> SetSupervisorAsync(SetShiftSupervisorRequest r, CancellationToken ct)
    {
        var actorId = me.RequireUserId();
        var shift = await db.Shifts.FirstOrDefaultAsync(s => s.Id == r.ShiftId, ct)
            ?? throw RequestValidationException.For("shiftId", "الوردية غير موجودة.");

        if (r.UserId is { } userId)
        {
            // Any active member of the support team (not an external beneficiary); supervising gives no permission beyond this shift.
            var eligible = await db.SupportStaff().AnyAsync(u => u.Id == userId && u.OrganizationId == null, ct);
            if (!eligible)
                throw RequestValidationException.For("userId", "المشرف يجب أن يكون موظفاً مفعّلاً من فريق الدعم.");
        }

        var current = await db.ShiftSupervisors
            .FirstOrDefaultAsync(s => s.ShiftId == r.ShiftId && s.WorkDate == r.WorkDate && s.EndedAt == null, ct);
        if (current?.UserId == r.UserId) return await SlotAsync(shift, r.WorkDate, ct); // nothing changes

        var previousId = current?.UserId;
        if (current is not null)
        {
            current.EndedAt = Now;
            current.EndedById = actorId;
            await db.SaveChangesAsync(ct); // end it first: the filtered unique index allows one current supervisor
        }
        if (r.UserId is { } newId)
        {
            db.ShiftSupervisors.Add(new ShiftSupervisor
            {
                ShiftId = r.ShiftId, WorkDate = r.WorkDate, UserId = newId, AssignedById = actorId, AssignedAt = Now,
            });
            notifier.Notify(newId, NotificationType.ShiftAssigned,
                $"عُيّنت مشرفاً على الوردية {shift.Name} بتاريخ {r.WorkDate:yyyy-MM-dd}.");
        }
        if (previousId is { } oldId)
            notifier.Notify(oldId, NotificationType.ShiftAssigned,
                $"انتهى إشرافك على الوردية {shift.Name} بتاريخ {r.WorkDate:yyyy-MM-dd}.");
        await db.SaveChangesAsync(ct);
        return await SlotAsync(shift, r.WorkDate, ct);
    }

    public async Task<IReadOnlyList<ShiftSupervisorHistoryItem>> GetSupervisorHistoryAsync(DateOnly? fromDate, DateOnly? toDate, CancellationToken ct)
    {
        if (fromDate is not { } from) throw RequestValidationException.For("from", "حدد بداية الفترة.");
        var to = toDate ?? from;
        WorkDates.Ensure(from, "from");
        WorkDates.Ensure(to, "to");
        if (to < from || to.DayNumber - from.DayNumber > 62)
            throw RequestValidationException.For("to", "المدة يجب أن تكون بين يوم و 62 يوماً.");
        var mask = await hidden.MaskAsync(ct);
        return await db.ShiftSupervisors.AsNoTracking()
            .Where(s => s.WorkDate >= from && s.WorkDate <= to)
            .OrderBy(s => s.WorkDate).ThenBy(s => s.Shift.SortOrder).ThenBy(s => s.AssignedAt)
            .Select(s => new ShiftSupervisorHistoryItem(
                s.Id, s.Shift.Name, s.WorkDate, new UserRefLite(s.User.Id, s.User.FullName),
                s.AssignedBy == null ? null : new UserRefLite(s.AssignedBy.Id, s.AssignedBy.Id == mask ? HiddenAccounts.Label : s.AssignedBy.FullName), s.AssignedAt,
                s.EndedBy == null ? null : new UserRefLite(s.EndedBy.Id, s.EndedBy.Id == mask ? HiddenAccounts.Label : s.EndedBy.FullName), s.EndedAt))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Guid>> CurrentSupervisorIdsAsync(DateTime utcNow, CancellationToken ct)
    {
        var resolved = await ResolveAsync(utcNow, ct);
        if (resolved is null) return [];
        var current = resolved.Value.Current;
        return await db.ShiftSupervisors
            .Where(s => s.ShiftId == current.Shift.Id && s.WorkDate == current.WorkDate && s.EndedAt == null
                        && s.User.Status == UserStatus.Active)
            .Select(s => s.UserId).ToListAsync(ct);
    }

    public Task<bool> IsSupervisorAsync(Guid userId, Guid shiftId, DateOnly workDate, CancellationToken ct) =>
        db.ShiftSupervisors.AnyAsync(s => s.UserId == userId && s.ShiftId == shiftId && s.WorkDate == workDate
                                          && s.EndedAt == null, ct);

    private async Task<ShiftSlotDto> SlotAsync(Shift shift, DateOnly workDate, CancellationToken ct) =>
        (await SlotsAsync([ShiftCalendar.Window(shift, workDate)], await TimeZoneAsync(ct), ct))[0];

    public async Task<IReadOnlyList<Guid>> OnDutyUserIdsAsync(DateTime utcNow, bool includeStandby, CancellationToken ct)
    {
        var resolved = await ResolveAsync(utcNow, ct);
        if (resolved is null) return [];
        var current = resolved.Value.Current;
        return await db.ShiftAssignments
            .Where(a => a.WorkDate == current.WorkDate && a.ShiftId == current.Shift.Id && (includeStandby || !a.IsStandby)
                        && a.User.Status == UserStatus.Active)
            .Select(a => a.UserId).ToListAsync(ct);
    }

    public async Task<(ShiftWindow Current, ShiftWindow? Next)?> ResolveAsync(DateTime utcNow, CancellationToken ct)
    {
        var zone = await TimeZoneAsync(ct);
        var shifts = await ShiftsAsync(ct);
        var current = ShiftCalendar.Resolve(shifts, TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone));
        return current is null ? null : (current, ShiftCalendar.Next(shifts, current));
    }

    public async Task<TimeZoneInfo> TimeZoneAsync(CancellationToken ct)
    {
        var id = await settings.GetStringAsync(SettingKeys.TimeZone, "Asia/Baghdad", ct);
        return TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : TimeZoneInfo.Utc;
    }

    private async Task<List<Shift>> ShiftsAsync(CancellationToken ct) =>
        await db.Shifts.AsNoTracking().OrderBy(s => s.SortOrder).ToListAsync(ct);

    private async Task<List<ShiftSlotDto>> SlotsAsync(IReadOnlyList<ShiftWindow> windows, TimeZoneInfo zone, CancellationToken ct)
    {
        var dates = windows.Select(w => w.WorkDate).Distinct().ToList();
        var assignments = await db.ShiftAssignments.AsNoTracking()
            .Where(a => dates.Contains(a.WorkDate))
            .Select(a => new
            {
                a.WorkDate, a.ShiftId, a.UserId, a.IsStandby, a.User.FullName,
                RoleTitle = a.User.UserRoles.OrderBy(ur => ur.RoleId).Select(ur => ur.Role.DisplayName).FirstOrDefault(),
            })
            .ToListAsync(ct);
        var supervisors = await db.ShiftSupervisors.AsNoTracking()
            .Where(s => dates.Contains(s.WorkDate) && s.EndedAt == null)
            .Select(s => new
            {
                s.WorkDate, s.ShiftId, s.UserId, s.User.FullName,
                RoleTitle = s.User.UserRoles.OrderBy(ur => ur.RoleId).Select(ur => ur.Role.DisplayName).FirstOrDefault(),
            })
            .ToListAsync(ct);

        return windows.Select(w => new ShiftSlotDto(
            new ShiftDto(w.Shift.Id, w.Shift.Name, w.Shift.StartTime, w.Shift.EndTime, w.Shift.SortOrder),
            w.WorkDate,
            TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(w.LocalStart, DateTimeKind.Unspecified), zone),
            TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(w.LocalEnd, DateTimeKind.Unspecified), zone),
            assignments.Where(a => a.WorkDate == w.WorkDate && a.ShiftId == w.Shift.Id)
                .OrderBy(a => a.IsStandby).ThenBy(a => a.FullName)
                .Select(a => new ShiftMemberDto(a.UserId, a.FullName, a.RoleTitle, a.IsStandby)).ToList(),
            supervisors.Where(s => s.WorkDate == w.WorkDate && s.ShiftId == w.Shift.Id)
                .Select(s => new ShiftMemberDto(s.UserId, s.FullName, s.RoleTitle, false)).FirstOrDefault()))
            .ToList();
    }
}
