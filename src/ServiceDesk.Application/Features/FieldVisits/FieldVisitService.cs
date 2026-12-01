using FluentValidation;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Tickets;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;
using ServiceDesk.Domain.Services;
using S = ServiceDesk.Domain.Constants.TicketStatusCodes;

namespace ServiceDesk.Application.Features.FieldVisits;

// ---------------- DTOs ----------------

public record ScheduleFieldVisitRequest(Guid TechnicianId, DateTime ScheduledAt, string? Location = null, string? Note = null);

public record RescheduleFieldVisitRequest(DateTime ScheduledAt, string? Reason = null);

/// <summary>Documents the visit. With Resolved=true the ticket moves to "awaiting confirmation".</summary>
public record CompleteFieldVisitRequest(string Report, bool Resolved = false, string? ResolutionSummary = null);

public record CancelFieldVisitRequest(string Reason);

public class FieldVisitQuery
{
    public FieldVisitStatus? Status { get; set; }
    public Guid? TechnicianId { get; set; }
    /// <summary>Only visits assigned to the current user.</summary>
    public bool Mine { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
}

public record FieldVisitDto(
    Guid Id,
    TicketRef Ticket,
    PriorityRef Priority,
    UserRef Technician,
    FieldVisitStatus Status,
    DateTime ScheduledAt,
    string? Location,
    DateTime? StartedAt,
    DateTime? CompletedAt,
    string? Report,
    bool IsDocumented,
    DateTime CreatedAt);

/// <summary>What the requester sees: "موعد الزيارة اليوم 11:30، والحالة: في الطريق".</summary>
public record RequesterVisitInfo(FieldVisitStatus Status, DateTime ScheduledAt, string? Location);

public class ScheduleFieldVisitRequestValidator : AbstractValidator<ScheduleFieldVisitRequest>
{
    public ScheduleFieldVisitRequestValidator(TimeProvider clock)
    {
        RuleFor(x => x.TechnicianId).NotEmpty().WithMessage("اختر الفني الميداني.");
        RuleFor(x => x.ScheduledAt).Must(d => d >= clock.GetUtcNow().UtcDateTime.AddMinutes(-5))
            .WithMessage("موعد الزيارة لا يمكن أن يكون في الماضي.");
        RuleFor(x => x.Location).MaximumLength(200);
        RuleFor(x => x.Note).MaximumLength(1000);
    }
}

public class RescheduleFieldVisitRequestValidator : AbstractValidator<RescheduleFieldVisitRequest>
{
    public RescheduleFieldVisitRequestValidator(TimeProvider clock)
    {
        RuleFor(x => x.ScheduledAt).Must(d => d >= clock.GetUtcNow().UtcDateTime.AddMinutes(-5))
            .WithMessage("موعد الزيارة لا يمكن أن يكون في الماضي.");
        RuleFor(x => x.Reason).MaximumLength(1000);
    }
}

public class CompleteFieldVisitRequestValidator : AbstractValidator<CompleteFieldVisitRequest>
{
    public CompleteFieldVisitRequestValidator()
    {
        RuleFor(x => x.Report).NotEmpty().WithMessage("اكتب تقرير الزيارة.").MaximumLength(4000);
        RuleFor(x => x.ResolutionSummary).NotEmpty().When(x => x.Resolved)
            .WithMessage("اكتب الحل المطبّق ليظهر للمستفيد.").MaximumLength(2000);
    }
}

public class CancelFieldVisitRequestValidator : AbstractValidator<CancelFieldVisitRequest>
{
    public CancelFieldVisitRequestValidator() =>
        RuleFor(x => x.Reason).NotEmpty().WithMessage("اذكر سبب الإلغاء.").MaximumLength(1000);
}

// ---------------- Service ----------------

public interface IFieldVisitService
{
    Task<FieldVisitDto> ScheduleAsync(Guid ticketId, ScheduleFieldVisitRequest request, CancellationToken ct);
    Task<FieldVisitDto> RescheduleAsync(Guid visitId, RescheduleFieldVisitRequest request, CancellationToken ct);
    Task<FieldVisitDto> MarkOnTheWayAsync(Guid visitId, CancellationToken ct);
    Task<FieldVisitDto> StartAsync(Guid visitId, CancellationToken ct);
    Task<FieldVisitDto> CompleteAsync(Guid visitId, CompleteFieldVisitRequest request, CancellationToken ct);
    Task<FieldVisitDto> CancelAsync(Guid visitId, CancelFieldVisitRequest request, CancellationToken ct);
    Task<IReadOnlyList<FieldVisitDto>> GetAsync(FieldVisitQuery query, CancellationToken ct);
    Task<FieldVisitDto> GetByIdAsync(Guid visitId, CancellationToken ct);
    Task<IReadOnlyList<FieldVisitDto>> GetForTicketAsync(Guid ticketId, CancellationToken ct);
}

/// <summary>
/// Field visit lifecycle: Scheduled → OnTheWay → InProgress → Completed (or Cancelled).
/// Every visit belongs to its ticket; the requester follows its status from the portal.
/// </summary>
public class FieldVisitService(
    IAppDbContext db,
    ICurrentUser me,
    INotifier notifier,
    ISettingsProvider settings,
    IDataScope scope,
    TicketWorkbench w) : IFieldVisitService
{
    private static readonly FieldVisitStatus[] Active = [FieldVisitStatus.Scheduled, FieldVisitStatus.OnTheWay, FieldVisitStatus.InProgress];

    public async Task<FieldVisitDto> ScheduleAsync(Guid ticketId, ScheduleFieldVisitRequest r, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var ticket = await w.LoadAsync(ticketId, ct);
        TicketWorkbench.EnsureOpen(ticket);
        w.EnsureCanWork(ticket);

        var technician = await db.UsersHolding(Permissions.FieldVisits.Perform).FirstOrDefaultAsync(u => u.Id == r.TechnicianId, ct)
            ?? throw RequestValidationException.For("technicianId", "الفني الميداني غير موجود أو غير مفعّل.");
        if (await db.FieldVisits.AnyAsync(v => v.TicketId == ticketId && Active.Contains(v.Status), ct))
            throw new ConflictException("توجد زيارة قائمة لهذه التذكرة؛ عدّل موعدها أو ألغها أولاً.", "visit_exists");

        var fieldStatus = await w.StatusAsync(S.FieldVisit, ct);
        if (ticket.Status.Id != fieldStatus.Id) TicketWorkbench.EnsureTransition(ticket, fieldStatus);

        var visit = new FieldVisit
        {
            Ticket = ticket,
            TechnicianId = technician.Id,
            ScheduledAt = r.ScheduledAt,
            Status = FieldVisitStatus.Scheduled,
            Location = Clean(r.Location) ?? ticket.Location,
            CreatedAt = w.Now,
        };
        db.FieldVisits.Add(visit);

        // Execution moves to the field technician; ownership does not.
        ticket.AssigneeId = technician.Id;
        TicketSla.MarkResponded(ticket, w.Now);

        var when = await w.FormatLocalAsync(r.ScheduledAt, settings, ct);
        var reason = Clean(r.Note) is { } note ? $" السبب: {note}" : "";
        w.ChangeStatusWithUpdate(ticket, fieldStatus, TicketUpdateType.FieldVisit,
            $"حُوّل التنفيذ إلى الفني الميداني — موعد الزيارة {when}.{reason}", visible: true, userId);

        notifier.Notify(technician.Id, NotificationType.FieldVisit,
            $"زيارة ميدانية جديدة: التذكرة #{ticket.TicketNumber} ({ticket.Priority.Code}): {ticket.Title} — {visit.Location} — {when}"
            + (reason.Length == 0 ? "" : $" — {NotificationText.Quote(r.Note)}"), ticket.Id);
        notifier.Notify(ticket.RequesterId, NotificationType.FieldVisit,
            $"بلاغك #{ticket.TicketNumber}: زيارة ميدانية مجدولة {when}" + (visit.Location is null ? "." : $" في {visit.Location}."), ticket.Id);

        await db.SaveChangesAsync(ct);
        return await GetByIdAsync(visit.Id, ct);
    }

    public async Task<FieldVisitDto> RescheduleAsync(Guid visitId, RescheduleFieldVisitRequest r, CancellationToken ct)
    {
        var (visit, ticket) = await LoadForActionAsync(visitId, ct);
        EnsureIn(visit, FieldVisitStatus.Scheduled, FieldVisitStatus.OnTheWay);

        visit.ScheduledAt = r.ScheduledAt;
        visit.Status = FieldVisitStatus.Scheduled;
        var when = await w.FormatLocalAsync(r.ScheduledAt, settings, ct);
        var reason = Clean(r.Reason) is { } x ? $" السبب: {x}" : "";
        w.AddUpdate(ticket, TicketUpdateType.FieldVisit, $"تغيّر موعد الزيارة الميدانية إلى {when}.{reason}", visible: true, me.RequireUserId());
        notifier.Notify(new[] { ticket.RequesterId, visit.TechnicianId }, NotificationType.FieldVisit,
            $"تغيّر موعد الزيارة للتذكرة #{ticket.TicketNumber} إلى {when}.{reason}", ticket.Id);

        await db.SaveChangesAsync(ct);
        return await GetByIdAsync(visit.Id, ct);
    }

    public async Task<FieldVisitDto> MarkOnTheWayAsync(Guid visitId, CancellationToken ct)
    {
        var (visit, ticket) = await LoadForActionAsync(visitId, ct);
        EnsureIn(visit, FieldVisitStatus.Scheduled);

        visit.Status = FieldVisitStatus.OnTheWay;
        var when = await w.FormatLocalAsync(visit.ScheduledAt, settings, ct);
        w.AddUpdate(ticket, TicketUpdateType.FieldVisit, $"الفني الميداني في الطريق إلى موقعك — موعد الزيارة {when}.",
            visible: true, me.RequireUserId());
        notifier.Notify(ticket.RequesterId, NotificationType.FieldVisit,
            $"الفني الميداني في الطريق إليك (التذكرة #{ticket.TicketNumber}) — موعد الزيارة {when}.", ticket.Id);

        await db.SaveChangesAsync(ct);
        return await GetByIdAsync(visit.Id, ct);
    }

    public async Task<FieldVisitDto> StartAsync(Guid visitId, CancellationToken ct)
    {
        var (visit, ticket) = await LoadForActionAsync(visitId, ct);
        EnsureIn(visit, FieldVisitStatus.Scheduled, FieldVisitStatus.OnTheWay);

        visit.Status = FieldVisitStatus.InProgress;
        visit.StartedAt = w.Now;
        w.AddUpdate(ticket, TicketUpdateType.FieldVisit, "وصل الفني الميداني وبدأ الفحص في الموقع.", visible: true, me.RequireUserId());
        notifier.Notify(ticket.RequesterId, NotificationType.FieldVisit,
            $"وصل الفني الميداني وبدأ فحص بلاغك #{ticket.TicketNumber} في الموقع.", ticket.Id);
        if (ticket.OwnerId is { } owner)
            notifier.Notify(owner, NotificationType.FieldVisit, $"بدأت الزيارة الميدانية للتذكرة #{ticket.TicketNumber} في الموقع.", ticket.Id);

        await db.SaveChangesAsync(ct);
        return await GetByIdAsync(visit.Id, ct);
    }

    public async Task<FieldVisitDto> CompleteAsync(Guid visitId, CompleteFieldVisitRequest r, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var (visit, ticket) = await LoadForActionAsync(visitId, ct);
        EnsureIn(visit, Active);

        var now = w.Now;
        visit.Status = FieldVisitStatus.Completed;
        visit.StartedAt ??= now;
        visit.CompletedAt = now;
        visit.Report = r.Report.Trim();

        // The technical report stays internal ("وُثّقت"); the requester gets a short line.
        w.AddUpdate(ticket, TicketUpdateType.FieldVisit, $"تقرير الزيارة الميدانية: {visit.Report}", visible: false, userId);

        if (r.Resolved)
        {
            var awaiting = await w.StatusAsync(S.AwaitingConfirmation, ct);
            TicketWorkbench.EnsureTransition(ticket, awaiting);
            TicketSla.MarkResolved(ticket, now);
            ticket.ResolutionSummary = r.ResolutionSummary!.Trim();
            w.ChangeStatusWithUpdate(ticket, awaiting, TicketUpdateType.Resolution, ticket.ResolutionSummary, visible: true, userId);
            notifier.Notify(ticket.RequesterId, NotificationType.AwaitingConfirmation,
                $"تم حل بلاغك #{ticket.TicketNumber} بعد الزيارة الميدانية: {NotificationText.Quote(ticket.ResolutionSummary)}. هل حُلّت مشكلتك؟",
                ticket.Id);
        }
        else
        {
            await HandBackToOwnerAsync(ticket, visit, "نُفّذت الزيارة الميدانية، وتستمر المعالجة.", ct);
            notifier.Notify(ticket.RequesterId, NotificationType.FieldVisit,
                $"انتهت الزيارة الميدانية لبلاغك #{ticket.TicketNumber}، وتستمر المعالجة. سنوافيك بالتحديثات.", ticket.Id);
        }

        if (ticket.OwnerId is { } ownerId && ownerId != userId)
            notifier.Notify(ownerId, NotificationType.FieldVisit,
                $"وُثّقت الزيارة الميدانية للتذكرة #{ticket.TicketNumber}" + (r.Resolved ? " وحُلّت" : " ولم تُحل بعد")
                + $" — التقرير: {NotificationText.Quote(visit.Report)}", ticket.Id);

        await db.SaveChangesAsync(ct);
        return await GetByIdAsync(visit.Id, ct);
    }

    public async Task<FieldVisitDto> CancelAsync(Guid visitId, CancelFieldVisitRequest r, CancellationToken ct)
    {
        var (visit, ticket) = await LoadForActionAsync(visitId, ct, requireOpenTicket: false);
        EnsureIn(visit, Active);

        visit.Status = FieldVisitStatus.Cancelled;
        // A closed ticket is history: the visit is cancelled, the ticket is left as it was.
        if (!ticket.Status.IsClosed)
            await HandBackToOwnerAsync(ticket, visit, $"أُلغيت الزيارة الميدانية. السبب: {r.Reason.Trim()}", ct);
        notifier.Notify(new[] { ticket.RequesterId, visit.TechnicianId }, NotificationType.FieldVisit,
            $"أُلغيت الزيارة الميدانية للتذكرة #{ticket.TicketNumber}. السبب: {NotificationText.Quote(r.Reason)}", ticket.Id);

        await db.SaveChangesAsync(ct);
        return await GetByIdAsync(visit.Id, ct);
    }

    public async Task<IReadOnlyList<FieldVisitDto>> GetAsync(FieldVisitQuery q, CancellationToken ct)
    {
        var query = Visible();
        if (q.Status is not null) query = query.Where(v => v.Status == q.Status);
        if (q.TechnicianId is not null) query = query.Where(v => v.TechnicianId == q.TechnicianId);
        if (q.Mine) { var userId = me.RequireUserId(); query = query.Where(v => v.TechnicianId == userId); }
        if (q.From is not null) query = query.Where(v => v.ScheduledAt >= q.From);
        if (q.To is not null) query = query.Where(v => v.ScheduledAt < q.To);

        // On the way first, then upcoming by time, then done (most recent first).
        return await query
            .OrderBy(v => v.Status == FieldVisitStatus.OnTheWay ? 0 : v.Status == FieldVisitStatus.InProgress ? 1
                : v.Status == FieldVisitStatus.Scheduled ? 2 : 3)
            .ThenBy(v => v.Status == FieldVisitStatus.Completed || v.Status == FieldVisitStatus.Cancelled ? DateTime.MaxValue : v.ScheduledAt)
            .ThenByDescending(v => v.CompletedAt)
            .Take(500)
            .Select(Projection)
            .ToListAsync(ct);
    }

    public async Task<FieldVisitDto> GetByIdAsync(Guid visitId, CancellationToken ct) =>
        await Visible().Where(v => v.Id == visitId).Select(Projection).FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException("الزيارة", visitId);

    public async Task<IReadOnlyList<FieldVisitDto>> GetForTicketAsync(Guid ticketId, CancellationToken ct) =>
        await db.FieldVisits.AsNoTracking().Where(v => v.TicketId == ticketId)
            .OrderBy(v => v.CreatedAt).Select(Projection).ToListAsync(ct);

    // ---------------- Helpers ----------------

    /// <summary>Visits on tickets within the caller's data scope, plus the caller's own visits as technician.</summary>
    private IQueryable<FieldVisit> Visible()
    {
        var userId = me.RequireUserId();
        var tickets = scope.Tickets(db.Tickets.AsNoTracking()).Select(t => t.Id);
        return db.FieldVisits.AsNoTracking().Where(v => v.TechnicianId == userId || tickets.Contains(v.TicketId));
    }

    private static readonly System.Linq.Expressions.Expression<Func<FieldVisit, FieldVisitDto>> Projection = v => new FieldVisitDto(
        v.Id,
        new TicketRef(v.Ticket.Id, v.Ticket.TicketNumber, v.Ticket.Title),
        new PriorityRef(v.Ticket.Priority.Id, v.Ticket.Priority.Code, v.Ticket.Priority.Name, v.Ticket.Priority.Level),
        new UserRef(v.Technician.Id, v.Technician.FullName, null),
        v.Status, v.ScheduledAt, v.Location, v.StartedAt, v.CompletedAt, v.Report,
        v.Report != null, v.CreatedAt);

    /// <summary>The assigned field technician, the ticket's workers, or an overseer — on an open ticket unless cancelling.</summary>
    private async Task<(FieldVisit Visit, Ticket Ticket)> LoadForActionAsync(Guid visitId, CancellationToken ct,
        bool requireOpenTicket = true)
    {
        var visit = await db.FieldVisits.FirstOrDefaultAsync(v => v.Id == visitId, ct)
            ?? throw new NotFoundException("الزيارة", visitId);
        var ticket = await w.LoadUnscopedAsync(visit.TicketId, ct);
        if (visit.TechnicianId != me.RequireUserId())
        {
            // Anyone else: the ticket must be within their scope, and they must work it or manage field visits.
            await w.EnsureInScopeAsync(ticket.Id, ct);
            if (!w.CanWork(ticket) && !me.Has(Permissions.FieldVisits.Manage))
                throw new ForbiddenException("هذا الإجراء للفني الميداني المكلّف أو مالك التذكرة أو المشرف.", "not_visit_worker");
        }
        if (requireOpenTicket) TicketWorkbench.EnsureOpen(ticket);
        return (visit, ticket);
    }

    private async Task HandBackToOwnerAsync(Ticket ticket, FieldVisit visit, string message, CancellationToken ct)
    {
        // Only while the visit's technician still holds the execution: if the ticket moved on (transferred to a team or
        // someone else) since the visit was booked, whoever has it now keeps it.
        if (ticket.AssigneeId == visit.TechnicianId) ticket.AssigneeId = ticket.OwnerId;
        var inProgress = await w.StatusAsync(S.InProgress, ct);
        var target = ticket.Status.Code == S.FieldVisit ? inProgress : ticket.Status;
        w.ChangeStatusWithUpdate(ticket, target, TicketUpdateType.FieldVisit, message, visible: true, me.RequireUserId());
    }

    private static void EnsureIn(FieldVisit visit, params FieldVisitStatus[] allowed)
    {
        if (!allowed.Contains(visit.Status))
            throw new ConflictException("لا يمكن تنفيذ هذا الإجراء في حالة الزيارة الحالية.", "invalid_visit_state");
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
