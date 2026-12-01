using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Auth;
using ServiceDesk.Application.Features.Escalations;
using ServiceDesk.Application.Features.FieldVisits;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;
using ServiceDesk.Domain.Services;
using S = ServiceDesk.Domain.Constants.TicketStatusCodes;

namespace ServiceDesk.Application.Features.Tickets;

public interface ITicketQueryService
{
    Task<PagedResult<TicketListItem>> GetBoardAsync(TicketBoardQuery query, CancellationToken ct);
    Task<BoardCounts> GetBoardCountsAsync(CancellationToken ct);
    Task<TicketDetail> GetDetailAsync(Guid id, CancellationToken ct);

    Task<PagedResult<MyTicketItem>> GetMyTicketsAsync(MyTicketsQuery query, CancellationToken ct);
    Task<MyTicketsSummary> GetMySummaryAsync(CancellationToken ct);
    Task<MyTicketDetail> GetMyTicketAsync(Guid id, CancellationToken ct);
}

public class TicketQueryService(
    IAppDbContext db,
    ICurrentUser me,
    ISettingsProvider settings,
    IEscalationService escalations,
    IFieldVisitService fieldVisits,
    IDataScope scope,
    ServiceDesk.Application.Features.SlaExtensions.ISlaExtensionService extensions,
    IHiddenAccounts hidden,
    TimeProvider clock) : ITicketQueryService
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>The general manager's id for this viewer (his name reads «الإدارة»); set by each read.</summary>
    private Guid _mask;

    private string Name(Guid id, string name) => id == _mask ? HiddenAccounts.Label : name;

    // =====================================================================
    // Support team
    // =====================================================================

    public async Task<PagedResult<TicketListItem>> GetBoardAsync(TicketBoardQuery q, CancellationToken ct)
    {
        var query = ApplyView(scope.Tickets(db.Tickets.AsNoTracking()), q.View);
        var mask = _mask = await hidden.MaskAsync(ct);

        if (!string.IsNullOrWhiteSpace(q.Status)) query = query.Where(t => t.Status.Code == q.Status);
        if (q.PriorityId is not null) query = query.Where(t => t.PriorityId == q.PriorityId);
        if (q.CategoryId is not null) query = query.Where(t => t.CategoryId == q.CategoryId);
        if (q.UnitId is not null) query = query.Where(t => t.AssignedUnitId == q.UnitId);
        if (q.RequesterId is not null) query = query.Where(t => t.RequesterId == q.RequesterId);
        var s = string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim().TrimStart('#').Trim();
        if (!string.IsNullOrEmpty(s))
        {
            // The number matches from its first digits ("104" finds #10482); the rest anywhere in the ticket's details.
            query = query.Where(t => t.TicketNumber.StartsWith(s)
                || t.Title.Contains(s) || t.Description.Contains(s)
                || (t.RequesterId != mask && (t.Requester.FullName.Contains(s) || t.Requester.UserName!.Contains(s)))
                || (t.ContactPhone != null && t.ContactPhone.Contains(s))
                || (t.Location != null && t.Location.Contains(s))
                || (t.ResolutionSummary != null && t.ResolutionSummary.Contains(s))
                || (t.Category != null && t.Category.Name.Contains(s))
                || (t.AssignedUnit != null && t.AssignedUnit.Name.Contains(s))
                || (t.Owner != null && t.OwnerId != mask && t.Owner.FullName.Contains(s))
                || (t.Assignee != null && t.AssigneeId != mask && t.Assignee.FullName.Contains(s)));
        }

        // Ordered by urgency, then by the time left to resolve — "not by who shouts loudest".
        // Paused tickets sort after running ones of the same priority. A search puts number matches first.
        var ordered = string.IsNullOrEmpty(s)
            ? query.OrderBy(t => t.ClosedAt != null)
            : query.OrderBy(t => !t.TicketNumber.StartsWith(s)).ThenBy(t => t.ClosedAt != null);
        // Two steps: sort and page on the ids alone (a narrow sort, whatever the number of tickets in scope), then load
        // the wide rows of that one page only. Sorting the full rows asked SQL Server for a memory grant that grows
        // with every open ticket and timed out unit-scoped boards at a few thousand tickets.
        var (pageNo, pageSize) = PagingExtensions.Normalize(q.Page, q.PageSize);
        var total = await query.CountAsync(ct);
        var ids = await ordered
            .ThenBy(t => t.Priority.Level)
            .ThenBy(t => t.SlaPausedAt != null)
            .ThenBy(t => t.ResolutionDueAt)
            .ThenBy(t => t.Id)
            .Select(t => t.Id)
            .Skip((pageNo - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);
        var rows = ids.Count == 0 ? new List<ListRowData>() : await db.Tickets.AsNoTracking().Where(t => ids.Contains(t.Id)).Select(ListRow).ToListAsync(ct);
        var position = ids.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
        var page = new PagedResult<ListRowData>(rows.OrderBy(r => position[r.Id]).ToList(), pageNo, pageSize, total);

        var titles = await RoleTitlesAsync(page.Items.SelectMany(r => new[] { r.OwnerId, r.AssigneeId }), ct);
        var now = Now;
        return new PagedResult<TicketListItem>(
            page.Items.Select(r => ToListItem(r, titles, now)).ToList(), page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<BoardCounts> GetBoardCountsAsync(CancellationToken ct)
    {
        // One pass over the open tickets in scope (was seven queries, each repeating the scope filter).
        // The conditions mirror ApplyView.
        var now = Now;
        var userId = me.UserId;
        var c = await ApplyView(scope.Tickets(db.Tickets.AsNoTracking()), "all")
            .GroupBy(_ => 1)
            .Select(g => new
            {
                All = g.Count(),
                P1 = g.Count(t => t.Priority.Level == 1),
                Breached = g.Count(t => t.ResponseBreached || t.ResolutionBreached
                    || (t.SlaPausedAt == null && t.ResolvedAt == null && t.ResolutionDueAt < now)
                    || (t.SlaPausedAt == null && t.FirstRespondedAt == null && t.FirstResponseDueAt < now)),
                Transferred = g.Count(t => t.Status.Code == S.Transferred || t.Status.Code == S.FieldVisit
                    || (t.AssigneeId != null && t.AssigneeId != t.OwnerId)),
                Awaiting = g.Count(t => t.Status.Code == S.AwaitingConfirmation),
                Mine = g.Count(t => t.OwnerId == userId || t.AssigneeId == userId),
                Unassigned = g.Count(t => t.OwnerId == null || t.AssigneeId == null),
            })
            .FirstOrDefaultAsync(ct);
        return c is null
            ? new BoardCounts(0, 0, 0, 0, 0, 0, 0)
            : new BoardCounts(c.All, c.P1, c.Breached, c.Transferred, c.Awaiting, c.Mine, c.Unassigned);
    }

    private IQueryable<Ticket> ApplyView(IQueryable<Ticket> q, string? view)
    {
        var now = Now;
        var userId = me.UserId;
        if (view == "closed") return q.Where(t => t.ClosedAt != null);

        q = q.Where(t => t.ClosedAt == null);
        return view switch
        {
            "p1" => q.Where(t => t.Priority.Level == 1),
            "breached" => q.Where(t => t.ResponseBreached || t.ResolutionBreached
                || (t.SlaPausedAt == null && t.ResolvedAt == null && t.ResolutionDueAt < now)
                || (t.SlaPausedAt == null && t.FirstRespondedAt == null && t.FirstResponseDueAt < now)),
            "transferred" => q.Where(t => t.Status.Code == S.Transferred || t.Status.Code == S.FieldVisit
                || (t.AssigneeId != null && t.AssigneeId != t.OwnerId)),
            "awaiting" => q.Where(t => t.Status.Code == S.AwaitingConfirmation),
            "mine" => q.Where(t => t.OwnerId == userId || t.AssigneeId == userId),
            "unassigned" => q.Where(t => t.OwnerId == null || t.AssigneeId == null),
            _ => q,
        };
    }

    public async Task<TicketDetail> GetDetailAsync(Guid id, CancellationToken ct)
    {
        var t = await db.Tickets.AsNoTracking()
            .Include(x => x.Requester).ThenInclude(u => u.Unit)
            .Include(x => x.Requester).ThenInclude(u => u.Organization)
            .Include(x => x.OpenedBy).Include(x => x.Owner).Include(x => x.Assignee)
            .Include(x => x.AssignedUnit).Include(x => x.Category)
            .Include(x => x.Priority).Include(x => x.Status).Include(x => x.DuplicateOf)
            .Include(x => x.CommonIssue).ThenInclude(i => i!.Category)
            .FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("التذكرة", id);
        if (!await scope.CanSeeTicketAsync(id, ct)) throw new NotFoundException("التذكرة", id);

        _mask = await hidden.MaskAsync(ct);
        var updates = await LoadUpdatesAsync(id, visibleOnly: false, ct);
        var attachments = await LoadAttachmentsAsync(id, visibleOnly: false, ct);
        var titles = await RoleTitlesAsync(
            new Guid?[] { t.RequesterId, t.OpenedById, t.OwnerId, t.AssigneeId }.Concat(updates.Select(u => u.AuthorId)), ct);

        var attachmentsByUpdate = attachments.Where(a => a.UpdateId is not null).ToLookup(a => a.UpdateId!.Value);
        var tier1Limit = await settings.GetIntAsync(SettingKeys.Tier1MaxMinutes, 15, ct);
        var elapsed = t.TierStartedAt is { } started && !t.Status.IsClosed ? (int?)(Now - started).TotalMinutes : null;

        return new TicketDetail(
            t.Id, t.TicketNumber, t.Title, t.Description,
            ToUserRef(t.Requester, titles)!, t.Requester.Unit?.Name, t.Requester.Organization?.Name,
            ToUserRef(t.OpenedBy, titles), t.ContactPhone, t.Channel, t.Location,
            t.Category is null ? null : new NamedRef(t.Category.Id, t.Category.Name),
            t.FirstSeenAt,
            ToPriorityRef(t.Priority), ToStatusRef(t.Status),
            ToUserRef(t.Owner, titles), ToUserRef(t.Assignee, titles),
            t.AssignedUnit is null ? null : new NamedRef(t.AssignedUnit.Id, t.AssignedUnit.Name),
            new TierTimer(t.CurrentTier, t.TierStartedAt, elapsed, t.EscalationCount == 0 ? tier1Limit : null),
            ToSla(TicketSla.Snapshot(t, Now)),
            t.FirstRespondedAt, t.ResolutionSummary, t.ResolvedAt, t.ConfirmedAt, t.ClosedAt,
            t.EscalationCount, t.ReopenCount,
            t.DuplicateOf is null ? null : new TicketRef(t.DuplicateOf.Id, t.DuplicateOf.TicketNumber, t.DuplicateOf.Title),
            t.CreatedAt,
            updates.Select(u => ToUpdateDto(u, t.RequesterId, titles, attachmentsByUpdate)).ToList(),
            attachments.Select(a => ToAttachmentDto(a, titles)).ToList(),
            await escalations.GetForTicketAsync(id, ct),
            await fieldVisits.GetForTicketAsync(id, ct))
        {
            Extension = await extensions.ForTicketAsync(id, ct),
            CommonIssue = t.CommonIssue is not { } i
                ? null
                : new ServiceDesk.Application.Features.Lookups.CommonIssueDto(i.Id, i.Title, i.Group,
                    i.Category is null ? null : new ServiceDesk.Application.Features.Lookups.NamedRefLite(i.Category.Id, i.Category.Name),
                    i.Solution, i.Verification, i.SortOrder, i.IsActive),
        };
    }

    // =====================================================================
    // Requester (portal)
    // =====================================================================

    public async Task<PagedResult<MyTicketItem>> GetMyTicketsAsync(MyTicketsQuery q, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var query = db.Tickets.AsNoTracking().Where(t => t.RequesterId == userId);

        query = q.State switch
        {
            "open" => query.Where(t => !t.Status.IsClosed),
            "closed" => query.Where(t => t.Status.IsClosed),
            _ => query,
        };
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim().TrimStart('#').Trim();
            // Searching the archive includes the applied solutions ("ابحث في بلاغاتك وحلولها").
            // The number matches from its first digits ("104" finds #10482).
            query = query.Where(t => t.TicketNumber.StartsWith(s) || t.Title.Contains(s) || t.Description.Contains(s)
                                     || (t.ResolutionSummary != null && t.ResolutionSummary.Contains(s))
                                     || (t.Location != null && t.Location.Contains(s))
                                     || (t.Category != null && t.Category.Name.Contains(s)));
        }

        return await query
            .OrderBy(t => t.Status.IsClosed)
            .ThenByDescending(t => t.LastActivityAt)
            .Select(t => new MyTicketItem(
                t.Id, t.TicketNumber, t.Title,
                new RequesterStatus(t.Status.Code, t.Status.RequesterLabel, t.Status.IsClosed),
                new PriorityRef(t.Priority.Id, t.Priority.Code, t.Priority.Name, t.Priority.Level),
                t.CreatedAt, t.LastActivityAt, t.ClosedAt, t.ResolutionSummary,
                t.Status.Code == S.AwaitingConfirmation))
            .ToPagedAsync(q.Page, q.PageSize, ct);
    }

    public async Task<MyTicketsSummary> GetMySummaryAsync(CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var counts = await db.Tickets.AsNoTracking()
            .Where(t => t.RequesterId == userId)
            .GroupBy(t => new { t.Status.IsClosed, Awaiting = t.Status.Code == S.AwaitingConfirmation })
            .Select(g => new { g.Key.IsClosed, g.Key.Awaiting, Count = g.Count() })
            .ToListAsync(ct);

        return new MyTicketsSummary(
            counts.Sum(c => c.Count),
            counts.Where(c => !c.IsClosed).Sum(c => c.Count),
            counts.Where(c => c.IsClosed).Sum(c => c.Count),
            counts.Where(c => c.Awaiting).Sum(c => c.Count));
    }

    public async Task<MyTicketDetail> GetMyTicketAsync(Guid id, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var t = await db.Tickets.AsNoTracking()
            .Include(x => x.Priority).Include(x => x.Status)
            .FirstOrDefaultAsync(x => x.Id == id && x.RequesterId == userId, ct)
            ?? throw new NotFoundException("التذكرة", id);

        _mask = await hidden.MaskAsync(ct);
        var updates = await LoadUpdatesAsync(id, visibleOnly: true, ct);
        var attachments = await LoadAttachmentsAsync(id, visibleOnly: true, ct);
        var titles = await RoleTitlesAsync(updates.Select(u => u.AuthorId).Append(t.OwnerId)
            .Concat(attachments.Select(a => (Guid?)a.UploadedById)), ct);
        var rating = await db.TicketRatings.AsNoTracking()
            .Where(r => r.TicketId == id).Select(r => (byte?)r.Score).FirstOrDefaultAsync(ct);

        // Progress bar: first the creation, then every status change the requester can see.
        var timeline = new List<TimelineStep> { new(S.New, "استُلمت", t.CreatedAt) };
        timeline.AddRange(updates.Where(u => u.NewStatus is not null)
            .Select(u => new TimelineStep(u.NewStatus!.Code, u.NewStatus.RequesterLabel, u.CreatedAt)));

        var attachmentsByUpdate = attachments.Where(a => a.UpdateId is not null).ToLookup(a => a.UpdateId!.Value);
        var myUpdates = updates.Select(u => new MyTicketUpdate(
            u.Id, u.UpdateType, u.Body,
            u.AuthorId == userId ? "أنت" : u.AuthorId is null ? "النظام" : titles.GetValueOrDefault(u.AuthorId.Value) ?? "فريق الدعم",
            u.AuthorId == userId, u.CreatedAt,
            attachmentsByUpdate[u.Id].Select(a => ToRequesterAttachmentDto(a, userId, titles)).ToList())).ToList();

        return new MyTicketDetail(
            t.Id, t.TicketNumber, t.Title, t.Description, t.Location,
            t.FirstSeenAt,
            new RequesterStatus(t.Status.Code, t.Status.RequesterLabel, t.Status.IsClosed),
            ToPriorityRef(t.Priority),
            t.OwnerId is { } ownerId ? titles.GetValueOrDefault(ownerId) : null,
            t.ResolutionSummary,
            CanConfirm: t.Status.Code == S.AwaitingConfirmation,
            CanRate: t.Status.Code == S.Closed && rating is null,
            rating, t.CreatedAt, t.ClosedAt, timeline, myUpdates,
            await db.FieldVisits.AsNoTracking()
                .Where(v => v.TicketId == id && v.Status != FieldVisitStatus.Cancelled)
                .OrderByDescending(v => v.CreatedAt)
                .Select(v => new RequesterVisitInfo(v.Status, v.ScheduledAt, v.Location))
                .FirstOrDefaultAsync(ct));
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private Task<List<TicketUpdate>> LoadUpdatesAsync(Guid ticketId, bool visibleOnly, CancellationToken ct) =>
        db.TicketUpdates.AsNoTracking()
            .Include(u => u.Author).Include(u => u.OldStatus).Include(u => u.NewStatus)
            .Include(u => u.OldPriority).Include(u => u.NewPriority)
            .Where(u => u.TicketId == ticketId && (!visibleOnly || u.VisibleToRequester))
            .OrderBy(u => u.CreatedAt).ThenBy(u => u.Id)
            .ToListAsync(ct);

    private Task<List<TicketAttachment>> LoadAttachmentsAsync(Guid ticketId, bool visibleOnly, CancellationToken ct) =>
        db.TicketAttachments.AsNoTracking().Include(a => a.UploadedBy)
            .Where(a => a.TicketId == ticketId && (!visibleOnly || a.Update == null || a.Update.VisibleToRequester))
            .OrderBy(a => a.CreatedAt)
            .ToListAsync(ct);

    /// <summary>Display title of each user's role ("أخصائي الأنظمة"), used instead of names in the portal.</summary>
    private async Task<Dictionary<Guid, string>> RoleTitlesAsync(IEnumerable<Guid?> userIds, CancellationToken ct)
    {
        var ids = userIds.OfType<Guid>().Distinct().ToList();
        if (ids.Count == 0) return [];
        var rows = await db.UserRoles.AsNoTracking()
            .Where(ur => ids.Contains(ur.UserId))
            .Select(ur => new { ur.UserId, ur.Role.DisplayName, ur.Role.Id })
            .ToListAsync(ct);
        // The general manager's role is never shown: «الإدارة» instead.
        return rows.GroupBy(r => r.UserId).ToDictionary(g => g.Key,
            g => g.Key == _mask ? HiddenAccounts.Label : g.OrderBy(r => r.Id).First().DisplayName);
    }

    private sealed record ListRowData(
        Guid Id, string TicketNumber, string Title,
        Guid RequesterId, string RequesterName, string? RequesterUnit, string? Category,
        Priority Priority, TicketStatus Status,
        Guid? OwnerId, string? OwnerName, Guid? AssigneeId, string? AssigneeName,
        Guid? UnitId, string? UnitName, byte CurrentTier, TicketChannel Channel,
        DateTime CreatedAt, DateTime LastActivityAt,
        DateTime FirstResponseDueAt, DateTime ResolutionDueAt, DateTime? FirstRespondedAt,
        DateTime? ResolvedAt, DateTime? ClosedAt, DateTime? SlaPausedAt, bool ResponseBreached, bool ResolutionBreached);

    private static readonly System.Linq.Expressions.Expression<Func<Ticket, ListRowData>> ListRow = t => new ListRowData(
        t.Id, t.TicketNumber, t.Title,
        t.RequesterId, t.Requester.FullName, t.Requester.Unit != null ? t.Requester.Unit.Name : null,
        t.Category != null ? t.Category.Name : null,
        t.Priority, t.Status,
        t.OwnerId, t.Owner != null ? t.Owner.FullName : null,
        t.AssigneeId, t.Assignee != null ? t.Assignee.FullName : null,
        t.AssignedUnitId, t.AssignedUnit != null ? t.AssignedUnit.Name : null,
        t.CurrentTier, t.Channel, t.CreatedAt, t.LastActivityAt,
        t.FirstResponseDueAt, t.ResolutionDueAt, t.FirstRespondedAt, t.ResolvedAt, t.ClosedAt, t.SlaPausedAt,
        t.ResponseBreached, t.ResolutionBreached);

    private TicketListItem ToListItem(ListRowData r, Dictionary<Guid, string> titles, DateTime now)
    {
        var sla = TicketSla.Snapshot(new Ticket
        {
            FirstResponseDueAt = r.FirstResponseDueAt, ResolutionDueAt = r.ResolutionDueAt,
            FirstRespondedAt = r.FirstRespondedAt, ResolvedAt = r.ResolvedAt, ClosedAt = r.ClosedAt,
            SlaPausedAt = r.SlaPausedAt, ResponseBreached = r.ResponseBreached, ResolutionBreached = r.ResolutionBreached,
        }, now);

        return new TicketListItem(
            r.Id, r.TicketNumber, r.Title,
            new UserRef(r.RequesterId, Name(r.RequesterId, r.RequesterName), null), r.RequesterId == _mask ? null : r.RequesterUnit, r.Category,
            ToPriorityRef(r.Priority), ToStatusRef(r.Status),
            r.OwnerId is { } o ? new UserRef(o, Name(o, r.OwnerName!), titles.GetValueOrDefault(o)) : null,
            r.AssigneeId is { } a ? new UserRef(a, Name(a, r.AssigneeName!), titles.GetValueOrDefault(a)) : null,
            r.UnitId is { } d ? new NamedRef(d, r.UnitName!) : null,
            r.CurrentTier, r.Channel, r.CreatedAt, r.LastActivityAt, ToSla(sla));
    }

    private TicketUpdateDto ToUpdateDto(TicketUpdate u, Guid requesterId, Dictionary<Guid, string> titles,
        ILookup<Guid, TicketAttachment> attachments) => new(
        u.Id, u.UpdateType, u.Body, ToUserRef(u.Author, titles), u.AuthorId == requesterId,
        u.OldStatus?.Name, u.NewStatus?.Name,
        u.OldPriority is null ? null : $"{u.OldPriority.Code} {u.OldPriority.Name}",
        u.NewPriority is null ? null : $"{u.NewPriority.Code} {u.NewPriority.Name}",
        u.VisibleToRequester, u.CreatedAt, attachments[u.Id].Select(a => ToAttachmentDto(a, titles)).ToList());

    /// <summary>Portal view: the uploader is "أنت" or a role title — never a staff member's name or account id.</summary>
    private static AttachmentDto ToRequesterAttachmentDto(TicketAttachment a, Guid requesterId, Dictionary<Guid, string> titles) => new(
        a.Id, a.FileName, a.MimeType, a.SizeBytes, a.CreatedAt,
        a.UploadedById == requesterId
            ? new UserRef(requesterId, "أنت", null)
            : new UserRef(Guid.Empty, titles.GetValueOrDefault(a.UploadedById) ?? "فريق الدعم", null));

    private AttachmentDto ToAttachmentDto(TicketAttachment a, Dictionary<Guid, string> titles) => new(
        a.Id, a.FileName, a.MimeType, a.SizeBytes, a.CreatedAt,
        new UserRef(a.UploadedById, Name(a.UploadedById, a.UploadedBy.FullName), titles.GetValueOrDefault(a.UploadedById)));

    private UserRef? ToUserRef(AppUser? u, Dictionary<Guid, string> titles) =>
        u is null ? null : new UserRef(u.Id, Name(u.Id, u.FullName), titles.GetValueOrDefault(u.Id));

    private static PriorityRef ToPriorityRef(Priority p) => new(p.Id, p.Code, p.Name, p.Level);
    private static StatusRef ToStatusRef(TicketStatus s) => new(s.Id, s.Code, s.Name, s.IsClosed);

    private static SlaInfo ToSla(SlaSnapshot s) => new(
        s.FirstResponseDueAt, s.ResolutionDueAt, s.IsPaused,
        s.ResponseRemaining is { } r ? (int)Math.Floor(r.TotalMinutes) : null,
        s.ResolutionRemaining is { } x ? (int)Math.Floor(x.TotalMinutes) : null,
        s.ResponseBreached, s.ResolutionBreached);
}
