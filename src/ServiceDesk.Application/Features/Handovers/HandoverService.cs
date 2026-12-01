using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Shifts;
using ServiceDesk.Application.Features.Tickets;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;
using ServiceDesk.Domain.Services;

namespace ServiceDesk.Application.Features.Handovers;

// ---------------- DTOs ----------------

public record HandoverStats(int Received, int Resolved, int HandedOver);

public record HandoverDraftItem(TicketRef Ticket, PriorityRef Priority, string Status, string SuggestedNote);

/// <summary>Pre-filled handover for the current user's shift: every open ticket they own or execute.</summary>
public record HandoverDraft(
    string FromShift,
    string? ToShift,
    DateOnly HandoverDate,
    HandoverStats Stats,
    IReadOnlyList<HandoverDraftItem> Items,
    IReadOnlyList<ShiftMemberDto> Receivers,
    Guid? ExistingHandoverId);

public record HandoverItemInput(Guid TicketId, string Note);

public record SubmitHandoverRequest(Guid ToUserId, IReadOnlyList<HandoverItemInput> Items, string? Summary = null);

public record HandoverItemDto(TicketRef Ticket, PriorityRef Priority, string Status, string Note);

public record HandoverDto(
    Guid Id,
    string FromShift,
    string ToShift,
    DateOnly HandoverDate,
    UserRef FromUser,
    UserRef? ToUser,
    UserRef? Supervisor,
    HandoverStatus Status,
    string? Summary,
    DateTime CreatedAt,
    DateTime? SubmittedAt,
    DateTime? ReceivedAt,
    DateTime? ApprovedAt,
    IReadOnlyList<HandoverItemDto> Items);

/// <summary>End-of-shift report, frozen as JSON when the supervisor approves the handover.</summary>
public record ShiftReport(
    Guid HandoverId,
    string Shift,
    DateOnly Date,
    string Technician,
    string Receiver,
    string Supervisor,
    HandoverStats Stats,
    int EscalationsDuringShift,
    int SlaBreachesDuringShift,
    string? Summary,
    IReadOnlyList<HandoverItemDto> OpenTickets,
    DateTime ApprovedAt);

public class HandoverQuery
{
    public DateOnly? Date { get; set; }
    public HandoverStatus? Status { get; set; }
    /// <summary>Handovers I gave or must receive.</summary>
    public bool Mine { get; set; }
}

public class SubmitHandoverRequestValidator : AbstractValidator<SubmitHandoverRequest>
{
    public SubmitHandoverRequestValidator()
    {
        RuleFor(x => x.ToUserId).NotEmpty().WithMessage("اختر المستلم من الوردية التالية.");
        RuleFor(x => x.Items).NotNull();
        RuleForEach(x => x.Items).NotNull().WithMessage("عنصر فارغ في قائمة التذاكر.");
        RuleForEach(x => x.Items).ChildRules(i =>
        {
            i.RuleFor(x => x.Note).NotEmpty().WithMessage("اكتب ملاحظة للمستلم لكل تذكرة.").MaximumLength(1000);
        });
        RuleFor(x => x.Items).Must(i => i.Where(x => x is not null).Select(x => x.TicketId).Distinct().Count() == i.Count(x => x is not null))
            .When(x => x.Items is not null)
            .WithMessage("التذكرة مكررة في التسليم.");
        RuleFor(x => x.Summary).MaximumLength(4000);
    }
}

// ---------------- Service ----------------

public interface IHandoverService
{
    Task<HandoverDraft> GetDraftAsync(CancellationToken ct);
    Task<HandoverDto> SubmitAsync(SubmitHandoverRequest request, CancellationToken ct);
    Task<HandoverDto> ReceiveAsync(Guid id, CancellationToken ct);
    Task<HandoverDto> ApproveAsync(Guid id, CancellationToken ct);
    Task<HandoverDto> GetAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<HandoverDto>> ListAsync(HandoverQuery query, CancellationToken ct);
    Task<ShiftReport> GetReportAsync(Guid id, CancellationToken ct);
}

/// <summary>
/// "لا يغادر الفني قبل أن يستلم خليفته تذاكره المفتوحة":
/// the technician submits a written note for EVERY open ticket → the successor receives (ownership moves)
/// → the supervisor approves and the end-of-shift report is generated.
/// </summary>
public class HandoverService(
    IAppDbContext db,
    ICurrentUser me,
    IShiftService shifts,
    INotifier notifier,
    TicketWorkbench w) : IHandoverService
{
    public async Task<HandoverDraft> GetDraftAsync(CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var (current, next) = await RequireShiftAsync(ct);

        var tickets = await MyOpenTicketsAsync(userId, ct);
        var lastNotes = await LastNotesAsync(tickets.Select(t => t.Id).ToList(), ct);
        var items = tickets.Select(t => new HandoverDraftItem(
            new TicketRef(t.Id, t.TicketNumber, t.Title),
            new PriorityRef(t.Priority.Id, t.Priority.Code, t.Priority.Name, t.Priority.Level),
            t.Status.Name,
            lastNotes.GetValueOrDefault(t.Id) ?? t.Status.Name)).ToList();

        var receivers = next is null ? [] : await MembersAsync(next, ct);
        var existing = await db.ShiftHandovers.AsNoTracking()
            .Where(h => h.FromUserId == userId && h.HandoverDate == current.WorkDate && h.FromShiftId == current.Shift.Id)
            .Select(h => (Guid?)h.Id).FirstOrDefaultAsync(ct);

        return new HandoverDraft(current.Shift.Name, next?.Shift.Name, current.WorkDate,
            await StatsAsync(userId, current, items.Count, ct), items, receivers, existing);
    }

    public async Task<HandoverDto> SubmitAsync(SubmitHandoverRequest r, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var (current, next) = await RequireShiftAsync(ct);
        if (next is null) throw new BusinessRuleException("لا توجد وردية تالية لتسليمها.", "no_next_shift");

        if (await db.ShiftHandovers.AnyAsync(h => h.FromUserId == userId && h.HandoverDate == current.WorkDate
                                                  && h.FromShiftId == current.Shift.Id, ct))
            throw new ConflictException("سلّمت هذه الوردية مسبقاً.", "already_submitted");

        if (r.ToUserId == userId) throw RequestValidationException.For("toUserId", "لا يمكنك التسليم لنفسك.");
        var receivers = await MembersAsync(next, ct);
        // If the next shift is scheduled, the receiver must be on it; otherwise any active agent may receive.
        var receiverOk = receivers.Count > 0
            ? receivers.Any(m => m.UserId == r.ToUserId)
            : await db.SupportStaff().AnyAsync(u => u.Id == r.ToUserId, ct);
        if (!receiverOk)
            throw RequestValidationException.For("toUserId", $"المستلم ليس ضمن الوردية {next.Shift.Name}.");

        // Every open ticket must be handed over with a written note — nothing is left behind.
        var open = await MyOpenTicketsAsync(userId, ct);
        var missing = open.Where(t => r.Items.All(i => i.TicketId != t.Id)).Select(t => "#" + t.TicketNumber).ToList();
        if (missing.Count > 0)
            throw new BusinessRuleException($"تذاكر مفتوحة لم تُسلَّم: {string.Join("، ", missing)}", "handover_incomplete");
        var extra = r.Items.Where(i => open.All(t => t.Id != i.TicketId)).Select(i => i.TicketId).ToList();
        if (extra.Count > 0)
            throw RequestValidationException.For("items", "بعض التذاكر ليست من تذاكرك المفتوحة.");

        var handover = new ShiftHandover
        {
            FromShiftId = current.Shift.Id,
            ToShiftId = next.Shift.Id,
            HandoverDate = current.WorkDate,
            FromUserId = userId,
            ToUserId = r.ToUserId,
            Status = HandoverStatus.Submitted,
            Summary = string.IsNullOrWhiteSpace(r.Summary) ? null : r.Summary.Trim(),
            SubmittedAt = w.Now,
            Items = r.Items.Select(i => new HandoverItem { TicketId = i.TicketId, Note = i.Note.Trim() }).ToList(),
        };
        db.ShiftHandovers.Add(handover);

        var fromName = await w.UserNameAsync(userId, ct);
        notifier.Notify(r.ToUserId, NotificationType.HandoverPending,
            $"تسليم وردية من {fromName}: {handover.Items.Count} تذكرة مفتوحة بانتظار استلامك.");
        await db.SaveChangesAsync(ct);
        return await GetAsync(handover.Id, ct);
    }

    public async Task<HandoverDto> ReceiveAsync(Guid id, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var handover = await db.ShiftHandovers.Include(h => h.Items)
            .FirstOrDefaultAsync(h => h.Id == id, ct) ?? throw new NotFoundException("التسليم", id);
        if (handover.ToUserId != userId)
            throw new ForbiddenException("الاستلام للمستلم المحدد فقط.", "not_receiver");
        if (handover.Status != HandoverStatus.Submitted)
            throw new ConflictException("تم استلام هذا التسليم مسبقاً.", "already_received");

        var now = w.Now;
        handover.Status = HandoverStatus.Received;
        handover.ReceivedAt = now;

        // The successor takes over whatever the outgoing technician held on each ticket: the listed ones, and any he
        // took after submitting ("nothing is left behind").
        var from = handover.FromUserId;
        var ticketIds = handover.Items.Select(i => i.TicketId).ToList();
        var tickets = await db.Tickets.Include(t => t.Status)
            .Where(t => ticketIds.Contains(t.Id) || (!t.Status.IsClosed && (t.OwnerId == from || t.AssigneeId == from)))
            .ToListAsync(ct);
        foreach (var t in tickets.Where(t => !t.Status.IsClosed))
        {
            if (t.OwnerId == from) t.OwnerId = userId;
            if (t.AssigneeId == from) t.AssigneeId = userId;
            var note = handover.Items.FirstOrDefault(i => i.TicketId == t.Id)?.Note;
            w.AddUpdate(t, TicketUpdateType.Assignment, note is null
                ? "سُلّمت للوردية التالية (استُلمت بعد تقديم التسليم، بلا ملاحظة)."
                : $"سُلّمت للوردية التالية. ملاحظة التسليم: {note}", visible: false, userId);
        }

        notifier.Notify(await ApproverIdsAsync(handover, ct), NotificationType.HandoverPending,
            $"تسليم وردية بانتظار اعتمادك ({handover.Items.Count} تذكرة).");
        notifier.Notify(handover.FromUserId, NotificationType.HandoverPending, "استلم خليفتك تذاكرك المفتوحة.");
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<HandoverDto> ApproveAsync(Guid id, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        // A unit manager approves the handovers of their unit (or of a shift they supervise), not another unit's.
        var handover = await Visible(db.ShiftHandovers).FirstOrDefaultAsync(h => h.Id == id, ct)
            ?? throw new NotFoundException("التسليم", id);
        if (handover.FromUserId == userId)
            throw new ForbiddenException("لا يمكنك اعتماد تسليمك.", "self_approval");
        // The supervisor of that shift, or whoever holds the permission to approve any handover.
        if (!me.Has(Permissions.Handovers.Approve)
            && !await shifts.IsSupervisorAsync(userId, handover.FromShiftId, handover.HandoverDate, ct))
            throw new ForbiddenException("اعتماد التسليم لمشرف الوردية أو لمن يملك صلاحية الاعتماد.", "not_shift_supervisor");
        if (handover.Status != HandoverStatus.Received)
            throw new ConflictException(handover.Status == HandoverStatus.Approved
                ? "التسليم معتمد مسبقاً."
                : "لا يُعتمد التسليم قبل أن يستلمه الخليفة.", "not_received");

        handover.Status = HandoverStatus.Approved;
        handover.SupervisorId = userId;
        handover.ApprovedAt = w.Now;
        // Freeze the end-of-shift report in the same save: an approval never exists without its report.
        handover.Report = JsonSerializer.Serialize(await BuildReportAsync(handover, ct));
        notifier.Notify(handover.FromUserId, NotificationType.HandoverPending, "اعتمد المشرف تسليم ورديتك.");
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<HandoverDto> GetAsync(Guid id, CancellationToken ct) =>
        (await QueryDtos(Visible(db.ShiftHandovers.Where(h => h.Id == id)), ct)).FirstOrDefault()
        ?? throw new NotFoundException("التسليم", id);

    /// <summary>
    /// Handovers the caller may see: everything for a center-wide scope; otherwise those of their unit's people, the ones
    /// they hand over, receive or approved, and those of the shifts they supervise.
    /// </summary>
    private IQueryable<ShiftHandover> Visible(IQueryable<ShiftHandover> q)
    {
        if (me.Access is not { } a) return q.Where(_ => false);
        if (a.IsSuperAdmin || a.Scope is DataScope.All or DataScope.Center) return q;
        var userId = a.UserId;
        var unit = a.UnitId;
        return q.Where(h => h.FromUserId == userId || h.ToUserId == userId || h.SupervisorId == userId
            || db.ShiftSupervisors.Any(s => s.UserId == userId && s.ShiftId == h.FromShiftId && s.WorkDate == h.HandoverDate)
            || (unit != null && (h.FromUser.UnitId == unit || (h.ToUser != null && h.ToUser.UnitId == unit))));
    }

    public async Task<IReadOnlyList<HandoverDto>> ListAsync(HandoverQuery q, CancellationToken ct)
    {
        var query = Visible(db.ShiftHandovers.AsQueryable());
        if (q.Date is not null) query = query.Where(h => h.HandoverDate == q.Date);
        if (q.Status is not null) query = query.Where(h => h.Status == q.Status);
        if (q.Mine)
        {
            var userId = me.RequireUserId();
            query = query.Where(h => h.FromUserId == userId || h.ToUserId == userId);
        }
        return await QueryDtos(query.OrderByDescending(h => h.HandoverDate).ThenByDescending(h => h.SubmittedAt ?? h.CreatedAt).Take(200), ct);
    }

    public async Task<ShiftReport> GetReportAsync(Guid id, CancellationToken ct)
    {
        var json = await Visible(db.ShiftHandovers.AsNoTracking().Where(h => h.Id == id)).Select(h => new { h.Report })
            .FirstOrDefaultAsync(ct) ?? throw new NotFoundException("التسليم", id);
        if (json.Report is null)
            throw new ConflictException("يُنشأ تقرير نهاية الوردية بعد اعتماد المشرف.", "report_not_ready");
        return JsonSerializer.Deserialize<ShiftReport>(json.Report)!;
    }

    // ---------------- Helpers ----------------

    private async Task<(ShiftWindow Current, ShiftWindow? Next)> RequireShiftAsync(CancellationToken ct) =>
        await shifts.ResolveAsync(w.Now, ct)
        ?? throw new BusinessRuleException("لا توجد وردية تغطي الوقت الحالي.", "no_current_shift");

    private Task<List<Ticket>> MyOpenTicketsAsync(Guid userId, CancellationToken ct) =>
        db.Tickets.Include(t => t.Priority).Include(t => t.Status)
            .Where(t => !t.Status.IsClosed && (t.OwnerId == userId || t.AssigneeId == userId))
            .OrderBy(t => t.Priority.Level).ThenBy(t => t.ResolutionDueAt)
            .ToListAsync(ct);

    /// <summary>Latest update text per ticket, used to pre-fill the note for the successor.</summary>
    private async Task<Dictionary<Guid, string>> LastNotesAsync(List<Guid> ticketIds, CancellationToken ct)
    {
        var rows = await db.TicketUpdates.AsNoTracking()
            .Where(u => ticketIds.Contains(u.TicketId) && u.Body != null)
            .GroupBy(u => u.TicketId)
            .Select(g => g.OrderByDescending(u => u.CreatedAt).ThenByDescending(u => u.Id).Select(u => new { u.TicketId, u.Body }).First())
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.TicketId, r => r.Body!.Length > 300 ? r.Body[..300] : r.Body);
    }

    private async Task<List<ShiftMemberDto>> MembersAsync(ShiftWindow window, CancellationToken ct) =>
        await db.ShiftAssignments.AsNoTracking()
            .Where(a => a.WorkDate == window.WorkDate && a.ShiftId == window.Shift.Id && a.User.Status == UserStatus.Active)
            .OrderBy(a => a.IsStandby).ThenBy(a => a.User.FullName)
            .Select(a => new ShiftMemberDto(a.UserId, a.User.FullName,
                a.User.UserRoles.OrderBy(ur => ur.RoleId).Select(ur => ur.Role.DisplayName).FirstOrDefault(), a.IsStandby))
            .ToListAsync(ct);

    /// <summary>Per-technician figures for the shift: picked up / opened, resolved, still open.</summary>
    private async Task<HandoverStats> StatsAsync(Guid userId, ShiftWindow window, int open, CancellationToken ct)
    {
        var (start, end) = await UtcRangeAsync(window, ct);
        var received = await db.TicketUpdates
            .Where(u => u.AuthorId == userId && u.CreatedAt >= start && u.CreatedAt < end
                        && (u.UpdateType == TicketUpdateType.Assignment || u.UpdateType == TicketUpdateType.System))
            .Select(u => u.TicketId).Distinct().CountAsync(ct);
        var resolved = await db.Tickets
            .Where(t => (t.OwnerId == userId || t.AssigneeId == userId)
                        && ((t.ResolvedAt >= start && t.ResolvedAt < end) || (t.ClosedAt >= start && t.ClosedAt < end)))
            .CountAsync(ct);
        return new HandoverStats(received, resolved, open);
    }

    private async Task<(DateTime Start, DateTime End)> UtcRangeAsync(ShiftWindow window, CancellationToken ct)
    {
        var zone = await shifts.TimeZoneAsync(ct);
        return (TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(window.LocalStart, DateTimeKind.Unspecified), zone),
                TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(window.LocalEnd, DateTimeKind.Unspecified), zone));
    }

    private async Task<ShiftReport> BuildReportAsync(ShiftHandover h, CancellationToken ct)
    {
        var dto = await GetAsync(h.Id, ct);
        var shift = await db.Shifts.AsNoTracking().FirstAsync(s => s.Id == h.FromShiftId, ct);
        var window = ShiftCalendar.Window(shift, h.HandoverDate);
        var (start, end) = await UtcRangeAsync(window, ct);

        var stats = await StatsAsync(h.FromUserId, window, dto.Items.Count, ct);
        var itemIds = dto.Items.Select(i => i.Ticket.Id).ToList();
        var escalations = await db.Escalations.CountAsync(e => e.FromUserId == h.FromUserId && e.CreatedAt >= start && e.CreatedAt < end, ct);
        var breaches = await db.SlaEvents.CountAsync(e => e.OccurredAt >= start && e.OccurredAt < end
            && (e.EventType == SlaEventType.ResponseBreached || e.EventType == SlaEventType.ResolutionBreached)
            && (e.Ticket.OwnerId == h.FromUserId || itemIds.Contains(e.TicketId)), ct);

        // Built before the approval is saved: the supervisor comes from the entity, not the stored row.
        var supervisor = h.SupervisorId is { } sid ? await w.UserNameAsync(sid, ct) : dto.Supervisor?.FullName ?? "—";
        return new ShiftReport(h.Id, dto.FromShift, h.HandoverDate, dto.FromUser.FullName, dto.ToUser?.FullName ?? "—",
            supervisor, stats, escalations, breaches, h.Summary, dto.Items, h.ApprovedAt!.Value);
    }

    /// <summary>The shift's supervisor when one is set; otherwise whoever may approve any handover.</summary>
    private async Task<List<Guid>> ApproverIdsAsync(ShiftHandover h, CancellationToken ct)
    {
        var supervisors = await db.ShiftSupervisors
            .Where(s => s.ShiftId == h.FromShiftId && s.WorkDate == h.HandoverDate && s.EndedAt == null
                        && s.User.Status == UserStatus.Active)
            .Select(s => s.UserId).ToListAsync(ct);
        return supervisors.Count > 0
            ? supervisors
            : await db.IdsHoldingAsync(Permissions.Handovers.Approve, ct, includeSuperAdmin: false);
    }

    private async Task<List<HandoverDto>> QueryDtos(IQueryable<ShiftHandover> query, CancellationToken ct)
    {
        var mask = await w.MaskAsync(ct);
        return await query.AsNoTracking().Select(h => new HandoverDto(
            h.Id, h.FromShift.Name, h.ToShift.Name, h.HandoverDate,
            new UserRef(h.FromUser.Id, h.FromUser.Id == mask ? HiddenAccounts.Label : h.FromUser.FullName, null),
            h.ToUser == null ? null : new UserRef(h.ToUser.Id, h.ToUser.Id == mask ? HiddenAccounts.Label : h.ToUser.FullName, null),
            h.Supervisor == null ? null : new UserRef(h.Supervisor.Id, h.Supervisor.Id == mask ? HiddenAccounts.Label : h.Supervisor.FullName, null),
            h.Status, h.Summary, h.CreatedAt, h.SubmittedAt, h.ReceivedAt, h.ApprovedAt,
            h.Items.OrderBy(i => i.Ticket.Priority.Level).Select(i => new HandoverItemDto(
                new TicketRef(i.Ticket.Id, i.Ticket.TicketNumber, i.Ticket.Title),
                new PriorityRef(i.Ticket.Priority.Id, i.Ticket.Priority.Code, i.Ticket.Priority.Name, i.Ticket.Priority.Level),
                i.Ticket.Status.Name, i.Note)).ToList()))
            .ToListAsync(ct);
    }
}
