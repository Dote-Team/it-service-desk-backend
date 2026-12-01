using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;
using ServiceDesk.Domain.Services;

namespace ServiceDesk.Application.Features.Tickets;

/// <summary>
/// Shared building blocks for every service that changes a ticket (tickets, escalations, field visits):
/// loading, permission checks, status transitions with SLA pause/resume, and the update trail.
/// </summary>
public class TicketWorkbench(IAppDbContext db, ICurrentUser me, INotifier notifier, IDataScope scope, IHiddenAccounts hidden,
    TimeProvider clock)
{
    /// <summary>Size of ticket_updates.body. Composed texts (template + values) are cut to fit instead of failing the save;
    /// the full data stays on its own record (escalation, field visit report...).</summary>
    public const int MaxBodyLength = 4000;

    public DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>May act on any ticket within their data scope (permission Tickets.Oversee).</summary>
    public bool IsOverseer => me.Has(Permissions.Tickets.Oversee);

    /// <summary>A ticket for a support-team action: outside the caller's data scope it doesn't exist for them.</summary>
    public async Task<Ticket> LoadAsync(Guid id, CancellationToken ct)
    {
        var ticket = await LoadUnscopedAsync(id, ct);
        if (!await scope.CanSeeTicketAsync(id, ct)) throw new NotFoundException("التذكرة", id);
        return ticket;
    }

    /// <summary>Not found (404) when the ticket is outside the caller's data scope.</summary>
    public async Task EnsureInScopeAsync(Guid ticketId, CancellationToken ct)
    {
        if (!await scope.CanSeeTicketAsync(ticketId, ct)) throw new NotFoundException("التذكرة", ticketId);
    }

    /// <summary>Callers check access themselves (requester's own ticket, the technician of a visit).</summary>
    public async Task<Ticket> LoadUnscopedAsync(Guid id, CancellationToken ct) =>
        await db.Tickets.Include(t => t.Status).Include(t => t.Priority).Include(t => t.Category)
            .FirstOrDefaultAsync(t => t.Id == id, ct)
        ?? throw new NotFoundException("التذكرة", id);

    /// <summary>Owner, current assignee, or an overseer (Tickets.Oversee; the ticket was already checked against the scope).</summary>
    public bool CanWork(Ticket ticket)
    {
        var userId = me.RequireUserId();
        return ticket.OwnerId == userId || ticket.AssigneeId == userId || IsOverseer;
    }

    /// <summary>Display title of the user's role ("أخصائي الأنظمة") — what requesters see instead of names.</summary>
    public async Task<string> RoleTitleAsync(Guid userId, CancellationToken ct) =>
        userId == await hidden.IdAsync(ct) ? HiddenAccounts.Label :
        await db.UserRoles.Where(ur => ur.UserId == userId).OrderBy(ur => ur.RoleId)
            .Select(ur => ur.Role.DisplayName).FirstOrDefaultAsync(ct) ?? "فريق الدعم";

    /// <summary>Full name for staff-facing messages (requesters see role titles instead, see RoleTitleAsync).
    /// The general manager's reads «الإدارة».</summary>
    public Task<string> UserNameAsync(Guid userId, CancellationToken ct) => hidden.PublicNameAsync(userId, ct);

    /// <summary>See <see cref="IHiddenAccounts.MaskAsync"/>.</summary>
    public Task<Guid> MaskAsync(CancellationToken ct) => hidden.MaskAsync(ct);

    /// <summary>A ticket that ends (closed, cancelled, merged) takes its pending field visits with it.</summary>
    public async Task CancelActiveVisitsAsync(Ticket ticket, CancellationToken ct)
    {
        var active = await db.FieldVisits.Where(v => v.TicketId == ticket.Id && (v.Status == FieldVisitStatus.Scheduled
            || v.Status == FieldVisitStatus.OnTheWay || v.Status == FieldVisitStatus.InProgress)).ToListAsync(ct);
        foreach (var visit in active)
        {
            visit.Status = FieldVisitStatus.Cancelled;
            notifier.Notify(visit.TechnicianId, NotificationType.FieldVisit,
                $"أُلغيت الزيارة الميدانية للتذكرة #{ticket.TicketNumber} لانتهاء التذكرة.", ticket.Id);
        }
    }

    public void EnsureCanWork(Ticket ticket)
    {
        if (!CanWork(ticket))
            throw new ForbiddenException("هذا الإجراء لمالك التذكرة أو المكلّف بتنفيذها أو المشرف.", "not_ticket_worker");
    }

    public static void EnsureOpen(Ticket ticket)
    {
        if (ticket.Status.IsClosed)
            throw new ConflictException("التذكرة مغلقة.", "ticket_closed");
    }

    public static void EnsureTransition(Ticket ticket, TicketStatus to)
    {
        if (!TicketWorkflow.CanTransition(ticket.Status.Code, to.Code))
            throw new BusinessRuleException($"لا يمكن الانتقال من «{ticket.Status.Name}» إلى «{to.Name}».", "invalid_transition");
    }

    /// <summary>Applies SLA pause/resume for a status change (does not touch ticket.Status).</summary>
    public void Transition(Ticket ticket, TicketStatus to)
    {
        if (to.PausesSla) TicketSla.Pause(ticket, Now);
        else TicketSla.Resume(ticket, Now);
    }

    public void ChangeStatusWithUpdate(Ticket ticket, TicketStatus to, TicketUpdateType type, string? body,
        bool visible, Guid? authorId, Guid? templateId = null)
    {
        var from = ticket.Status;
        if (from.Id != to.Id) Transition(ticket, to);
        // Leaving "awaiting confirmation" for anything but closing reopens the work, whatever the path (rejection,
        // status change, re-assignment): the resolution is cleared so the SLA clock, auto-close and reports see it open.
        if (from.Code == TicketStatusCodes.AwaitingConfirmation && from.Id != to.Id && !to.IsClosed)
        {
            ticket.ReopenCount++;
            ticket.ResolvedAt = null;
            ticket.ResolutionSummary = null;
        }
        AddUpdate(ticket, type, body, visible, authorId,
            oldStatus: from.Id != to.Id ? from : null, newStatus: from.Id != to.Id ? to : null, templateId: templateId);
        ticket.Status = to;
        ticket.StatusId = to.Id;
    }

    public TicketUpdate AddUpdate(Ticket ticket, TicketUpdateType type, string? body, bool visible, Guid? authorId,
        TicketStatus? oldStatus = null, TicketStatus? newStatus = null,
        Priority? oldPriority = null, Priority? newPriority = null, Guid? templateId = null)
    {
        var update = new TicketUpdate
        {
            Ticket = ticket,
            UpdateType = type,
            Body = body is { Length: > MaxBodyLength } ? body[..(MaxBodyLength - 1)] + "…" : body,
            VisibleToRequester = visible,
            AuthorId = authorId,
            OldStatus = oldStatus,
            NewStatus = newStatus,
            OldPriority = oldPriority,
            NewPriority = newPriority,
            TemplateId = templateId,
            CreatedAt = Now,
        };
        db.TicketUpdates.Add(update);
        ticket.LastActivityAt = Now;
        return update;
    }

    public void NotifyWorkers(Ticket ticket, string message)
    {
        var ids = new[] { ticket.OwnerId, ticket.AssigneeId }.OfType<Guid>();
        notifier.Notify(ids, NotificationType.TicketUpdated, message, ticket.Id);
    }

    /// <summary>The ticket's owner and assignee; when nobody holds it yet, the team of the unit it waits in (so a word
    /// from the requester on an untaken ticket never goes unseen).</summary>
    public async Task NotifyWorkersOrTeamAsync(Ticket ticket, string message, CancellationToken ct)
    {
        var ids = new[] { ticket.OwnerId, ticket.AssigneeId }.OfType<Guid>().ToList();
        if (ids.Count == 0 && ticket.AssignedUnitId is { } unitId) ids = await UnitAgentIdsAsync(unitId, ct);
        notifier.Notify(ids, NotificationType.TicketUpdated, message, ticket.Id);
    }

    public Task<List<Guid>> UnitAgentIdsAsync(Guid unitId, CancellationToken ct) =>
        db.SupportStaff().Where(u => u.UnitId == unitId).Select(u => u.Id).ToListAsync(ct);

    public async Task<TicketStatus> StatusAsync(string code, CancellationToken ct) =>
        await db.TicketStatuses.FirstOrDefaultAsync(s => s.Code == code, ct)
        ?? throw new InvalidOperationException($"Ticket status '{code}' is not seeded.");

    public async Task<Template?> FindTemplateAsync(Guid? templateId, CancellationToken ct)
    {
        if (templateId is null) return null;
        return await db.Templates.FirstOrDefaultAsync(t => t.Id == templateId && t.IsActive, ct)
               ?? throw RequestValidationException.For("templateId", "القالب غير موجود.");
    }

    public Task EnsureTemplateAsync(Guid? templateId, CancellationToken ct) => FindTemplateAsync(templateId, ct);

    /// <summary>Formats a UTC time in the center's time zone (System.TimeZone setting) for messages.</summary>
    public async Task<string> FormatLocalAsync(DateTime utc, ISettingsProvider settings, CancellationToken ct)
    {
        var zoneId = await settings.GetStringAsync(SettingKeys.TimeZone, "Asia/Baghdad", ct);
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(zoneId, out var z) ? z : TimeZoneInfo.Utc;
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
        var today = TimeZoneInfo.ConvertTimeFromUtc(Now, zone).Date;
        var day = local.Date == today ? "اليوم" : local.Date == today.AddDays(1) ? "غداً" : local.ToString("yyyy/MM/dd");
        return $"{day} {local:HH:mm}";
    }
}
