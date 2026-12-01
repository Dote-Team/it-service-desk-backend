using FluentValidation;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Auth;
using ServiceDesk.Application.Features.Templates;
using ServiceDesk.Application.Features.Tickets;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;
using ServiceDesk.Domain.Services;
using S = ServiceDesk.Domain.Constants.TicketStatusCodes;

namespace ServiceDesk.Application.Features.Escalations;

/// <summary>
/// "قالب التصعيد": reason, to whom, time spent, what was tried.
/// Target is a technician (e.g. the supervisor or center manager) or a specialist team (its members pick it up with "take").
/// Single support level: from_tier/to_tier stay 1 (kept for the ERD).
/// </summary>
public record EscalateTicketRequest(
    Guid ReasonId,
    string StepsTried,
    Guid? ToUserId = null,
    Guid? ToUnitId = null,
    string? ReasonNote = null,
    Guid? TemplateId = null);

public record EscalationDto(
    Guid Id,
    UserRef FromUser,
    byte FromTier,
    byte ToTier,
    UserRef? ToUser,
    NamedRef? ToUnit,
    string? Reason,
    string? ReasonNote,
    string? StepsTried,
    int MinutesSpent,
    DateTime CreatedAt,
    DateTime? AcceptedAt);

public class EscalateTicketRequestValidator : AbstractValidator<EscalateTicketRequest>
{
    public EscalateTicketRequestValidator()
    {
        RuleFor(x => x.ReasonId).NotEmpty().WithMessage("اختر سبب التصعيد.");
        RuleFor(x => x.StepsTried).NotEmpty().WithMessage("اذكر ما جُرّب قبل التصعيد.").MaximumLength(2000);
        RuleFor(x => x).Must(x => x.ToUserId is not null || x.ToUnitId is not null)
            .WithName("toUserId").WithMessage("حدد الفني أو الفريق المختص.");
        RuleFor(x => x.ReasonNote).MaximumLength(1000);
    }
}

public interface IEscalationService
{
    Task<EscalationDto> EscalateAsync(Guid ticketId, EscalateTicketRequest request, CancellationToken ct);
    Task<IReadOnlyList<EscalationDto>> GetForTicketAsync(Guid ticketId, CancellationToken ct);
}

public class EscalationService(
    IAppDbContext db,
    ICurrentUser me,
    INotifier notifier,
    TicketWorkbench w) : IEscalationService
{
    /// <summary>
    /// The background AI analysis may write the new ticket's level at the same moment: like the other ticket commands,
    /// a write that hits a newer version reruns on fresh data (its checks run again).
    /// </summary>
    public async Task<EscalationDto> EscalateAsync(Guid ticketId, EscalateTicketRequest r, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await EscalateOnceAsync(ticketId, r, ct);
            }
            catch (DbUpdateConcurrencyException) when (attempt < 5)
            {
                db.DiscardChanges();
                await Task.Delay(Random.Shared.Next(20, 80) * attempt, ct);
            }
        }
    }

    private async Task<EscalationDto> EscalateOnceAsync(Guid ticketId, EscalateTicketRequest r, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var ticket = await w.LoadAsync(ticketId, ct);
        TicketWorkbench.EnsureOpen(ticket);
        w.EnsureCanWork(ticket);

        var reason = await db.EscalationReasons.FirstOrDefaultAsync(x => x.Id == r.ReasonId && x.IsActive, ct)
            ?? throw RequestValidationException.For("reasonId", "سبب التصعيد غير موجود.");

        AppUser? toUser = null;
        if (r.ToUserId is { } toUserId)
        {
            if (toUserId == userId) throw RequestValidationException.For("toUserId", "لا يمكنك التصعيد إلى نفسك.");
            toUser = await db.SupportStaff().FirstOrDefaultAsync(u => u.Id == toUserId, ct)
                ?? throw RequestValidationException.For("toUserId", "الفني غير موجود أو غير مفعّل.");
        }
        Unit? toUnit = null;
        if (r.ToUnitId is { } depId)
        {
            toUnit = await db.Units.FirstOrDefaultAsync(d => d.Id == depId && d.IsActive, ct)
                ?? throw RequestValidationException.For("toUnitId", "الفريق غير موجود.");
        }

        var tier = ticket.CurrentTier;

        var transferred = await w.StatusAsync(S.Transferred, ct);
        if (ticket.Status.Id != transferred.Id) TicketWorkbench.EnsureTransition(ticket, transferred);

        var now = w.Now;
        var startedAt = ticket.TierStartedAt ?? ticket.FirstRespondedAt ?? ticket.CreatedAt;
        var minutesSpent = Math.Max(0, (int)(now - startedAt).TotalMinutes);
        var escalation = new Escalation
        {
            Ticket = ticket,
            FromUserId = userId,
            ToUserId = toUser?.Id,
            ToUnitId = toUnit?.Id,
            FromTier = tier,
            ToTier = tier,
            ReasonId = reason.Id,
            ReasonNote = Clean(r.ReasonNote),
            StepsTried = r.StepsTried.Trim(),
            MinutesSpent = minutesSpent,
            CreatedAt = now,
        };
        db.Escalations.Add(escalation);

        // Execution moves; the owner stays accountable until closure.
        var previousAssignee = ticket.AssigneeId;
        ticket.AssigneeId = toUser?.Id;
        ticket.AssignedUnitId = toUnit?.Id ?? toUser?.UnitId;
        ticket.TierStartedAt = now;
        ticket.EscalationCount++;
        TicketSla.MarkResponded(ticket, now);

        var roleTitle = toUser is not null ? await w.RoleTitleAsync(toUser.Id, ct) : null;
        var toLabel = toUser is not null ? $"{await w.UserNameAsync(toUser.Id, ct)} ({roleTitle})" : toUnit!.Name;

        // Internal record filled from the escalation template.
        var template = await w.FindTemplateAsync(r.TemplateId, ct)
                       ?? await db.Templates.Where(t => t.Type == TemplateType.Escalation && t.IsActive)
                           .OrderBy(t => t.Name).FirstOrDefaultAsync(ct);
        var values = new Dictionary<string, string?>
        {
            ["ticket_number"] = ticket.TicketNumber,
            ["reason"] = reason.Name + (escalation.ReasonNote is null ? "" : $" — {escalation.ReasonNote}"),
            ["to"] = toLabel,
            ["minutes"] = minutesSpent.ToString(),
            ["steps_tried"] = escalation.StepsTried,
        };
        var internalBody = template is null
            ? $"السبب: {values["reason"]}\nإلى مَن: {toLabel}\nالوقت: {minutesSpent} د\nما جُرّب: {escalation.StepsTried}"
            : TemplateRenderer.Render(template.Body, values);
        w.AddUpdate(ticket, TicketUpdateType.Escalation, internalBody, visible: false, userId, templateId: template?.Id);

        // What the requester sees: where execution went and why — not who or how long.
        var publicTarget = toUnit?.Name ?? roleTitle!;
        w.ChangeStatusWithUpdate(ticket, transferred, TicketUpdateType.Escalation,
            $"حُوّل التنفيذ إلى {publicTarget}. السبب: {reason.Name}.", visible: true, userId);

        var message = $"صُعّدت إليك التذكرة #{ticket.TicketNumber} ({ticket.Priority.Code}): {ticket.Title}"
                      + $" — من {await w.UserNameAsync(userId, ct)} ({minutesSpent} د) — السبب: {values["reason"]}"
                      + $" — ما جُرّب: {NotificationText.Quote(escalation.StepsTried)}";
        if (toUser is not null) notifier.Notify(toUser.Id, NotificationType.TicketEscalated, message, ticket.Id);
        else notifier.Notify(await w.UnitAgentIdsAsync(toUnit!.Id, ct), NotificationType.TicketEscalated, message, ticket.Id);
        notifier.Notify(ticket.RequesterId, NotificationType.TicketUpdated,
            $"بلاغك #{ticket.TicketNumber}: حُوّل التنفيذ إلى {publicTarget}. السبب: {reason.Name}.", ticket.Id);
        var informed = new[] { ticket.OwnerId, previousAssignee }.OfType<Guid>().Where(id => id != toUser?.Id).Distinct();
        notifier.Notify(informed, NotificationType.TicketEscalated,
            $"صُعّدت التذكرة #{ticket.TicketNumber} إلى {toLabel} — بواسطة {await w.UserNameAsync(userId, ct)}. السبب: {values["reason"]}", ticket.Id);

        await db.SaveChangesAsync(ct);
        // Built without the scope check: escalating to another unit may take the ticket out of the caller's scope,
        // and a 404 after a saved escalation would invite a duplicate retry.
        return (await QueryAsync(ticket.Id, ct)).First(e => e.Id == escalation.Id);
    }

    public async Task<IReadOnlyList<EscalationDto>> GetForTicketAsync(Guid ticketId, CancellationToken ct)
    {
        await w.EnsureInScopeAsync(ticketId, ct);
        return await QueryAsync(ticketId, ct);
    }

    private async Task<IReadOnlyList<EscalationDto>> QueryAsync(Guid ticketId, CancellationToken ct)
    {
        var mask = await w.MaskAsync(ct);
        return await db.Escalations.AsNoTracking()
            .Where(e => e.TicketId == ticketId)
            .OrderBy(e => e.CreatedAt)
            .Select(e => new EscalationDto(
                e.Id,
                new UserRef(e.FromUserId, e.FromUserId == mask ? HiddenAccounts.Label : e.FromUser.FullName, null),
                e.FromTier, e.ToTier,
                e.ToUser == null ? null : new UserRef(e.ToUser.Id, e.ToUser.Id == mask ? HiddenAccounts.Label : e.ToUser.FullName, null),
                e.ToUnit == null ? null : new NamedRef(e.ToUnit.Id, e.ToUnit.Name),
                e.Reason == null ? null : e.Reason.Name,
                e.ReasonNote, e.StepsTried, e.MinutesSpent, e.CreatedAt, e.AcceptedAt))
            .ToListAsync(ct);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
