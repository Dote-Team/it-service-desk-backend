using FluentValidation;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Tickets;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.SlaExtensions;

/// <summary>"تمديد وقت الحل": how long, and why (mandatory).</summary>
public record ExtendTicketRequest(int Minutes, string Reason);

public class ExtendTicketRequestValidator : AbstractValidator<ExtendTicketRequest>
{
    public const int MaxMinutes = 240;

    public ExtendTicketRequestValidator()
    {
        RuleFor(x => x.Minutes).InclusiveBetween(1, MaxMinutes)
            .WithMessage($"مدة التمديد بين دقيقة واحدة و{MaxMinutes / 60} ساعات.");
        RuleFor(x => x.Reason).NotEmpty().WithMessage("سبب التمديد إجباري.")
            .Must(r => r is null || r.Trim().Length >= 10).WithMessage("اكتب سبباً واضحاً (10 أحرف على الأقل).")
            .MaximumLength(1000);
    }
}

/// <summary>One extension as the managers see it.</summary>
public record SlaExtensionDto(
    Guid Id,
    TicketRef Ticket,
    PriorityRef Priority,
    UserRef Technician,
    string? Unit,
    string? ShiftName,
    int Minutes,
    string Reason,
    int ElapsedMinutes,
    int? MinutesSinceTaken,
    DateTime PreviousDueAt,
    DateTime NewDueAt,
    bool WasLate,
    DateTime CreatedAt,
    /// <summary>Open, ResolvedWithinExtension, ResolvedLate.</summary>
    string Outcome,
    DateTime? ResolvedAt);

public record SlaExtensionSummaryItem(UserRef Technician, int Count, int TotalMinutes, int Late);

public class SlaExtensionQuery
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public Guid? UserId { get; set; }
}

public interface ISlaExtensionService
{
    Task<IReadOnlyList<SlaExtensionDto>> ListAsync(SlaExtensionQuery query, CancellationToken ct);
    Task<IReadOnlyList<SlaExtensionSummaryItem>> SummaryAsync(SlaExtensionQuery query, CancellationToken ct);
    Task<SlaExtensionDto?> ForTicketAsync(Guid ticketId, CancellationToken ct);
}

/// <summary>The extensions report: the whole center for center-wide scopes, the unit's own for a unit manager.</summary>
public class SlaExtensionService(IAppDbContext db, ICurrentUser me, IHiddenAccounts hidden) : ISlaExtensionService
{
    public async Task<IReadOnlyList<SlaExtensionDto>> ListAsync(SlaExtensionQuery q, CancellationToken ct) =>
        await Project(Scoped(q).OrderByDescending(e => e.CreatedAt).Take(500), await hidden.MaskAsync(ct)).ToListAsync(ct);

    public async Task<IReadOnlyList<SlaExtensionSummaryItem>> SummaryAsync(SlaExtensionQuery q, CancellationToken ct)
    {
        var mask = await hidden.MaskAsync(ct);
        var rows = await Scoped(q).GroupBy(e => new { e.UserId, e.User.FullName })
            .Select(g => new { g.Key.UserId, g.Key.FullName, Count = g.Count(), Total = g.Sum(e => e.Minutes), Late = g.Count(e => e.WasLate) })
            .OrderByDescending(x => x.Count).ThenByDescending(x => x.Total)
            .ToListAsync(ct);
        return rows.Select(r => new SlaExtensionSummaryItem(new UserRef(r.UserId, r.UserId == mask ? HiddenAccounts.Label : r.FullName, null), r.Count, r.Total, r.Late)).ToList();
    }

    /// <summary>For the ticket page (the caller already passed the ticket's scope check).</summary>
    public async Task<SlaExtensionDto?> ForTicketAsync(Guid ticketId, CancellationToken ct) =>
        await Project(db.SlaExtensions.AsNoTracking().Where(e => e.TicketId == ticketId), await hidden.MaskAsync(ct)).FirstOrDefaultAsync(ct);

    private IQueryable<SlaExtension> Scoped(SlaExtensionQuery q)
    {
        var query = db.SlaExtensions.AsNoTracking();
        if (me.Access is not { } a) return query.Where(_ => false);
        if (!(a.IsSuperAdmin || a.Scope is DataScope.All or DataScope.Center))
            query = a.UnitId is { } unit
                ? query.Where(e => e.UnitId == unit || e.User.UnitId == unit)
                : query.Where(e => e.UserId == a.UserId);
        if (q.From is { } from) query = query.Where(e => e.CreatedAt >= from);
        if (q.To is { } to) query = query.Where(e => e.CreatedAt < to);
        if (q.UserId is { } userId) query = query.Where(e => e.UserId == userId);
        return query;
    }

    private static IQueryable<SlaExtensionDto> Project(IQueryable<SlaExtension> q, Guid mask) => q.Select(e => new SlaExtensionDto(
        e.Id,
        new TicketRef(e.TicketId, e.Ticket.TicketNumber, e.Ticket.Title),
        new PriorityRef(e.Ticket.Priority.Id, e.Ticket.Priority.Code, e.Ticket.Priority.Name, e.Ticket.Priority.Level),
        new UserRef(e.UserId, e.UserId == mask ? HiddenAccounts.Label : e.User.FullName, null),
        e.Unit != null ? e.Unit.Name : null,
        e.ShiftName,
        e.Minutes,
        e.Reason,
        e.ElapsedMinutes,
        e.MinutesSinceTaken,
        e.PreviousDueAt,
        e.NewDueAt,
        e.WasLate,
        e.CreatedAt,
        e.Ticket.ResolvedAt == null ? "Open" : e.Ticket.ResolutionBreached ? "ResolvedLate" : "ResolvedWithinExtension",
        e.Ticket.ResolvedAt));
}
