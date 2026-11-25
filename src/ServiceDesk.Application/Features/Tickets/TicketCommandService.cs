using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Shifts;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;
using ServiceDesk.Domain.Services;
using S = ServiceDesk.Domain.Constants.TicketStatusCodes;

namespace ServiceDesk.Application.Features.Tickets;

public interface ITicketCommandService
{
    // Requester (portal)
    Task<TicketCreatedResponse> CreateAsync(CreateTicketRequest request, CancellationToken ct);
    Task AddRequesterNoteAsync(Guid ticketId, RequesterNoteRequest request, CancellationToken ct);
    Task ConfirmResolutionAsync(Guid ticketId, ConfirmResolutionRequest request, CancellationToken ct);
    Task RejectResolutionAsync(Guid ticketId, RejectResolutionRequest request, CancellationToken ct);
    Task RateAsync(Guid ticketId, RateTicketRequest request, CancellationToken ct);

    // Support team
    Task<TicketCreatedResponse> CreateOnBehalfAsync(CreateTicketOnBehalfRequest request, CancellationToken ct);
    Task TakeAsync(Guid ticketId, CancellationToken ct);
    Task AssignAsync(Guid ticketId, AssignTicketRequest request, CancellationToken ct);
    Task AddUpdateAsync(Guid ticketId, AddTicketUpdateRequest request, CancellationToken ct);
    Task ChangeStatusAsync(Guid ticketId, ChangeStatusRequest request, CancellationToken ct);
    Task ClassifyAsync(Guid ticketId, ClassifyTicketRequest request, CancellationToken ct);
    Task ResolveAsync(Guid ticketId, ResolveTicketRequest request, CancellationToken ct);
    Task MarkDuplicateAsync(Guid ticketId, MarkDuplicateRequest request, CancellationToken ct);

    /// <summary>System call: the AI model sets the level (priority) of a ticket.</summary>
    Task ApplyAiPriorityAsync(Guid ticketId, Guid priorityId, string reason, CancellationToken ct);
}

public class TicketCommandService(
    IAppDbContext db,
    ICurrentUser me,
    ITicketNumberGenerator numbers,
    INotifier notifier,
    IShiftService shifts,
    TicketWorkbench w,
    ServiceDesk.Application.Features.Violations.ITicketIntake intake) : ITicketCommandService
{
    private DateTime Now => w.Now;

    // =====================================================================
    // Creation
    // =====================================================================

    public async Task<TicketCreatedResponse> CreateAsync(CreateTicketRequest r, CancellationToken ct)
    {
        var requester = await db.Users.FirstAsync(u => u.Id == me.RequireUserId(), ct);
        var issue = await FindCommonIssueAsync(r.CommonIssueId, ct);
        var category = await FindCategoryAsync(issue?.CategoryId, ct);
        // The system proposes a priority (category default, else P3); the technician confirms it.
        var priority = await DefaultPriorityAsync(category, ct);

        var ticket = await NewTicketAsync(requester, r.Description, issue?.Title, r.Location, r.ContactPhone,
            category, priority, r.FirstSeenAt, TicketChannel.Portal, ct);
        ticket.CommonIssueId = issue?.Id;
        // Every new ticket lands in the intake unit (التقني), which routes it on; its free shift members are on watch.
        ticket.AssignedUnitId = await intake.IntakeUnitIdAsync(ct) ?? ticket.AssignedUnitId;
        await intake.WatchPickupAsync(ticket, Now, ct);

        w.AddUpdate(ticket, TicketUpdateType.System, "استُلم البلاغ وصدر رقم التذكرة.", visible: true, authorId: null);
        NotifyManagersIfCritical(ticket, priority, await ManagerIdsAsync(ct));
        await NotifyOnDutyFrontLineAsync(ticket, priority, ct);
        await db.SaveChangesAsync(ct);
        return new TicketCreatedResponse(ticket.Id, ticket.TicketNumber);
    }

    public async Task<TicketCreatedResponse> CreateOnBehalfAsync(CreateTicketOnBehalfRequest r, CancellationToken ct)
    {
        var agentId = me.RequireUserId();
        var requester = await db.Users.FirstOrDefaultAsync(u => u.Id == r.RequesterId, ct)
            ?? throw RequestValidationException.For("requesterId", "المستفيد غير موجود.");
        if (requester.Status != UserStatus.Active)
            throw RequestValidationException.For("requesterId", "حساب المستفيد غير مفعّل.");

        var issue = await FindCommonIssueAsync(r.CommonIssueId, ct);
        var category = await FindCategoryAsync(issue?.CategoryId, ct);
        var priority = r.PriorityId is { } pid
            ? await db.Priorities.FirstOrDefaultAsync(p => p.Id == pid, ct)
              ?? throw RequestValidationException.For("priorityId", "الأولوية غير موجودة.")
            : await DefaultPriorityAsync(category, ct);

        var ticket = await NewTicketAsync(requester, r.Description, issue?.Title, r.Location, r.ContactPhone,
            category, priority, r.FirstSeenAt, r.Channel, ct);
        ticket.CommonIssueId = issue?.Id;
        ticket.AssignedUnitId = await intake.IntakeUnitIdAsync(ct) ?? ticket.AssignedUnitId;

        // The agent who took the call owns the ticket and has already responded.
        ticket.OpenedById = agentId;
        ticket.OwnerId = agentId;
        ticket.AssigneeId = agentId;
        ticket.TierStartedAt = Now;
        TicketSla.MarkResponded(ticket, Now);
        ticket.Status = await w.StatusAsync(S.InProgress, ct);

        w.AddUpdate(ticket, TicketUpdateType.System, "فُتحت التذكرة نيابة عن المتصل وسُجّلت الحقول الأربعة.",
            visible: true, authorId: agentId, newStatus: ticket.Status);
        notifier.Notify(requester.Id, NotificationType.TicketCreated,
            $"سُجّل بلاغك برقم #{ticket.TicketNumber}: {ticket.Title}", ticket.Id);
        NotifyManagersIfCritical(ticket, priority, await ManagerIdsAsync(ct));
        await db.SaveChangesAsync(ct);
        return new TicketCreatedResponse(ticket.Id, ticket.TicketNumber);
    }

    /// <summary>The common issue picked in the form (active ones only).</summary>
    private async Task<CommonIssue?> FindCommonIssueAsync(Guid? id, CancellationToken ct) =>
        id is null
            ? null
            : await db.CommonIssues.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id && i.IsActive, ct)
              ?? throw RequestValidationException.For("commonIssueId", "المشكلة الشائعة غير موجودة أو موقوفة.");

    private async Task<Ticket> NewTicketAsync(
        AppUser requester, string description, string? title, string? location, string? contactPhone,
        Category? category, Priority priority, DateTime? firstSeenAt, TicketChannel channel, CancellationToken ct)
    {
        var now = Now;
        var ticket = new Ticket
        {
            TicketNumber = await numbers.NextAsync(ct),
            Title = string.IsNullOrWhiteSpace(title) ? DeriveTitle(description) : title.Trim(),
            Description = description.Trim(),
            Requester = requester,
            RequesterId = requester.Id,
            Channel = channel,
            // "مَن" fields are pre-filled from the account unless given explicitly.
            Location = Clean(location) ?? requester.Location,
            ContactPhone = Clean(contactPhone) ?? requester.PhoneNumber,
            Category = category,
            FirstSeenAt = firstSeenAt,
            Priority = priority,
            Status = await w.StatusAsync(S.New, ct),
            AssignedUnitId = category?.DefaultUnitId,
            CurrentTier = 1,
            CreatedAt = now,
            LastActivityAt = now,
        };
        TicketSla.Start(ticket, priority, now);
        db.Tickets.Add(ticket);
        return ticket;
    }

    // =====================================================================
    // Support team actions
    // =====================================================================

    public async Task TakeAsync(Guid ticketId, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var ticket = await w.LoadAsync(ticketId, ct);
        TicketWorkbench.EnsureOpen(ticket);

        // Taking an escalated ticket is how the receiver accepts the escalation.
        var pending = await db.Escalations.Where(e => e.TicketId == ticket.Id && e.AcceptedAt == null)
            .OrderByDescending(e => e.CreatedAt).FirstOrDefaultAsync(ct);
        var taker = await db.Users.Where(u => u.Id == userId).Select(u => new { u.UnitId, u.FullName }).FirstAsync(ct);
        var myUnitId = taker.UnitId;
        var addressedToMe = pending is not null
            && (pending.ToUserId == userId || (pending.ToUserId is null && pending.ToUnitId is not null && pending.ToUnitId == myUnitId));

        var isOverseer = w.IsOverseer;

        // Execution handed to a team (owner kept, no assignee): only that team, the owner, or an overseer picks it up.
        if (ticket.OwnerId is not null && ticket.OwnerId != userId && ticket.AssigneeId is null
            && ticket.AssignedUnitId is not null && ticket.AssignedUnitId != myUnitId
            && !addressedToMe && !isOverseer)
            throw new ForbiddenException("هذه التذكرة محوّلة إلى فريق آخر.", "routed_to_other_team");

        if (ticket.OwnerId is null)
        {
            ticket.OwnerId = userId;
            ticket.AssigneeId = userId;
        }
        else if (ticket.AssigneeId is null)
        {
            // Transferred to a team: a member picks up the execution; the owner stays accountable.
            ticket.AssigneeId = userId;
        }
        // The assignee acknowledges a ticket escalated or transferred to them by taking it.
        else if (!(ticket.AssigneeId == userId && (pending?.ToUserId == userId || ticket.Status.Code == S.Transferred)))
        {
            throw new ConflictException(ticket.AssigneeId == userId
                ? "التذكرة مستلمة من قبلك."
                : "استلم فني آخر هذه التذكرة.", "already_taken");
        }
        if (pending is not null) pending.AcceptedAt = Now;

        ticket.TierStartedAt ??= Now;
        TicketSla.MarkResponded(ticket, Now);

        var target = ticket.Status.Code is S.New or S.Transferred ? await w.StatusAsync(S.InProgress, ct) : ticket.Status;
        w.ChangeStatusWithUpdate(ticket, target, TicketUpdateType.Assignment, "بدأ الفني المعالجة.", visible: true, userId);

        if (ticket.OwnerId != userId && ticket.OwnerId is { } ownerId)
            notifier.Notify(ownerId, NotificationType.TicketAssigned,
                $"استلم {taker.FullName} تنفيذ التذكرة #{ticket.TicketNumber}: {ticket.Title}", ticket.Id);
        notifier.Notify(ticket.RequesterId, NotificationType.TicketUpdated,
            $"بدأت معالجة بلاغك #{ticket.TicketNumber}: {ticket.Title}", ticket.Id);
        await db.SaveChangesAsync(ct);
    }

    public async Task AssignAsync(Guid ticketId, AssignTicketRequest r, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var ticket = await w.LoadAsync(ticketId, ct);
        TicketWorkbench.EnsureOpen(ticket);
        w.EnsureCanWork(ticket);

        AppUser? assignee = null;
        if (r.AssigneeId is { } assigneeId)
        {
            assignee = await db.SupportStaff().FirstOrDefaultAsync(u => u.Id == assigneeId, ct)
                ?? throw RequestValidationException.For("assigneeId", "الفني غير موجود أو غير مفعّل.");
        }
        Unit? unit = null;
        if (r.UnitId is { } unitId)
        {
            unit = await db.Units.FirstOrDefaultAsync(d => d.Id == unitId && d.IsActive, ct)
                ?? throw RequestValidationException.For("unitId", "الفريق غير موجود.");
        }

        ticket.AssigneeId = assignee?.Id;
        ticket.AssignedUnitId = unit?.Id ?? assignee?.UnitId;
        // A supervisor dispatching an unowned ticket makes the assignee its owner.
        ticket.OwnerId ??= assignee?.Id;
        TicketSla.MarkResponded(ticket, Now);

        var newStatus = assignee is not null && assignee.Id == ticket.OwnerId
            ? await w.StatusAsync(S.InProgress, ct)
            : await w.StatusAsync(S.Transferred, ct);
        if (newStatus.Id != ticket.Status.Id) TicketWorkbench.EnsureTransition(ticket, newStatus);

        // The requester sees the team or the role ("أخصائي الأنظمة"), never a person's name (portal design).
        var publicTarget = unit?.Name ?? await w.RoleTitleAsync(assignee!.Id, ct);
        var reason = string.IsNullOrWhiteSpace(r.Note) ? "" : $" السبب: {r.Note.Trim()}";
        w.ChangeStatusWithUpdate(ticket, newStatus, TicketUpdateType.Assignment, $"حُوّل التنفيذ إلى {publicTarget}.{reason}",
            visible: true, userId);
        if (assignee is not null)
            w.AddUpdate(ticket, TicketUpdateType.Assignment, $"أُسند التنفيذ إلى {assignee.FullName}.", visible: false, userId);

        var details = $"#{ticket.TicketNumber} ({ticket.Priority.Code}): {ticket.Title} — من {await w.UserNameAsync(userId, ct)}"
                      + (string.IsNullOrWhiteSpace(r.Note) ? "" : $" — ملاحظة: {NotificationText.Quote(r.Note)}");
        if (assignee is not null)
            notifier.Notify(assignee.Id, NotificationType.TicketAssigned, $"أُسندت إليك التذكرة {details}", ticket.Id);
        else
            notifier.Notify(await w.UnitAgentIdsAsync(unit!.Id, ct), NotificationType.TicketAssigned,
                $"حُوّلت إلى فريقكم التذكرة {details}", ticket.Id);
        await db.SaveChangesAsync(ct);
    }

    public async Task AddUpdateAsync(Guid ticketId, AddTicketUpdateRequest r, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var ticket = await w.LoadAsync(ticketId, ct);
        TicketWorkbench.EnsureOpen(ticket);
        await w.EnsureTemplateAsync(r.TemplateId, ct);

        // Any agent may leave an internal note; replies to the requester come from those working the ticket.
        if (r.VisibleToRequester)
        {
            w.EnsureCanWork(ticket);
            TicketSla.MarkResponded(ticket, Now);
            notifier.Notify(ticket.RequesterId, NotificationType.TicketUpdated,
                $"رد جديد على بلاغك #{ticket.TicketNumber}: {NotificationText.Quote(r.Body)}", ticket.Id);
        }
        w.AddUpdate(ticket, TicketUpdateType.Comment, r.Body.Trim(), r.VisibleToRequester, userId, templateId: r.TemplateId);
        w.NotifyWorkers(ticket, (r.VisibleToRequester ? "رد للمستفيد" : "ملاحظة داخلية")
            + $" من {await w.UserNameAsync(userId, ct)} على التذكرة #{ticket.TicketNumber}: {NotificationText.Quote(r.Body)}");
        await db.SaveChangesAsync(ct);
    }

    public async Task ChangeStatusAsync(Guid ticketId, ChangeStatusRequest r, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var ticket = await w.LoadAsync(ticketId, ct);
        w.EnsureCanWork(ticket);

        if (!TicketWorkflow.ManuallySettable.Contains(r.StatusCode))
            throw RequestValidationException.For("statusCode", "هذه الحالة تُضبط بإجراء مخصص (الحل، التحويل، التأكيد...).");
        // Cancelling ends a ticket without the requester's confirmation: a supervisor decides, so no ticket "disappears".
        if (r.StatusCode == S.Cancelled && !me.Has(Permissions.Tickets.Cancel))
            throw new ForbiddenException("إلغاء التذكرة يحتاج صلاحية إلغاء البلاغات.", "cancel_requires_overseer");
        var status = await w.StatusAsync(r.StatusCode, ct);
        TicketWorkbench.EnsureTransition(ticket, status);

        TicketSla.MarkResponded(ticket, Now);
        var body = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();
        w.ChangeStatusWithUpdate(ticket, status, TicketUpdateType.StatusChange, body, visible: true, userId);
        if (status.Code == S.Cancelled)
        {
            ticket.ClosedAt = Now;
            await w.CancelActiveVisitsAsync(ticket, ct);
        }

        notifier.Notify(ticket.RequesterId, NotificationType.TicketUpdated,
            $"بلاغك #{ticket.TicketNumber}: {status.RequesterLabel}." + (body is null ? "" : $" {NotificationText.Quote(body)}"),
            ticket.Id);
        await db.SaveChangesAsync(ct);
    }

    public async Task ClassifyAsync(Guid ticketId, ClassifyTicketRequest r, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var ticket = await w.LoadAsync(ticketId, ct);
        TicketWorkbench.EnsureOpen(ticket);
        w.EnsureCanWork(ticket);

        var priority = await db.Priorities.FirstOrDefaultAsync(p => p.Id == r.PriorityId, ct)
            ?? throw RequestValidationException.For("priorityId", "الأولوية غير موجودة.");
        var category = r.CategoryId is null ? ticket.Category : await FindCategoryAsync(r.CategoryId, ct);

        var oldPriority = ticket.Priority;
        // The level is set by the AI model; only the unit manager (Tickets.ChangePriority) changes it.
        if (priority.Id != oldPriority.Id && !me.Has(Permissions.Tickets.ChangePriority))
            throw new ForbiddenException("مستوى المشكلة يحدده النموذج الذكي، ويغيّره مسؤول الوحدة فقط.", "priority_requires_unit_manager");
        ticket.Category = category;
        ticket.CategoryId = category?.Id;
        if (oldPriority.Id != priority.Id)
        {
            ticket.Priority = priority;
            ticket.PriorityId = priority.Id;
            TicketSla.ApplyPriority(ticket, priority);
            NotifyManagersIfCritical(ticket, priority, await ManagerIdsAsync(ct));
        }

        var note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();
        w.AddUpdate(ticket, TicketUpdateType.PriorityChange,
            note ?? $"صُنّفت التذكرة: {priority.Code} {priority.Name}" + (category is null ? "" : $" — {category.Name}"),
            visible: false, userId, oldPriority: oldPriority, newPriority: priority);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The AI model sets the level of a new ticket (no user; recorded in the ticket's log).</summary>
    public async Task ApplyAiPriorityAsync(Guid ticketId, Guid priorityId, string reason, CancellationToken ct)
    {
        // Runs in the background analysis (no signed-in user), so not limited to a data scope.
        var ticket = await w.LoadUnscopedAsync(ticketId, ct);
        if (ticket.Status.IsClosed || ticket.PriorityId == priorityId) return;
        var priority = await db.Priorities.FirstAsync(p => p.Id == priorityId, ct);
        var oldPriority = ticket.Priority;
        ticket.Priority = priority;
        ticket.PriorityId = priority.Id;
        TicketSla.ApplyPriority(ticket, priority);
        NotifyManagersIfCritical(ticket, priority, await ManagerIdsAsync(ct));
        w.AddUpdate(ticket, TicketUpdateType.PriorityChange, $"حدّد النموذج الذكي مستوى المشكلة: {priority.Code} {priority.Name} — {reason}",
            visible: false, authorId: null, oldPriority: oldPriority, newPriority: priority);
        await db.SaveChangesAsync(ct);
    }

    public async Task ResolveAsync(Guid ticketId, ResolveTicketRequest r, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var ticket = await w.LoadAsync(ticketId, ct);
        w.EnsureCanWork(ticket);
        await w.EnsureTemplateAsync(r.TemplateId, ct);

        var status = await w.StatusAsync(S.AwaitingConfirmation, ct);
        TicketWorkbench.EnsureTransition(ticket, status);

        TicketSla.MarkResponded(ticket, Now);
        TicketSla.MarkResolved(ticket, Now);
        ticket.ResolutionSummary = r.ResolutionSummary.Trim();
        w.ChangeStatusWithUpdate(ticket, status, TicketUpdateType.Resolution, ticket.ResolutionSummary, visible: true, userId,
            templateId: r.TemplateId);

        notifier.Notify(ticket.RequesterId, NotificationType.AwaitingConfirmation,
            $"تم حل بلاغك #{ticket.TicketNumber}: {NotificationText.Quote(ticket.ResolutionSummary)}. هل حُلّت مشكلتك؟ لن يُغلق إلا بعد تأكيدك.",
            ticket.Id);
        await db.SaveChangesAsync(ct);
    }

    public async Task MarkDuplicateAsync(Guid ticketId, MarkDuplicateRequest r, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var ticket = await w.LoadAsync(ticketId, ct);
        w.EnsureCanWork(ticket);

        if (r.DuplicateOfId == ticket.Id)
            throw RequestValidationException.For("duplicateOfId", "لا يمكن ربط التذكرة بنفسها.");
        var original = await db.Tickets.Include(t => t.Status).FirstOrDefaultAsync(t => t.Id == r.DuplicateOfId, ct)
            ?? throw RequestValidationException.For("duplicateOfId", "التذكرة الأصلية غير موجودة.");
        if (original.DuplicateOfId is not null)
            throw RequestValidationException.For("duplicateOfId", "التذكرة الأصلية مكررة بدورها؛ اربطها بالأصل.");
        // The requester is told to follow the original: it must still be in progress.
        if (original.Status.IsClosed)
            throw RequestValidationException.For("duplicateOfId", "التذكرة الأصلية مغلقة؛ اربط بتذكرة مفتوحة.");

        var cancelled = await w.StatusAsync(S.Cancelled, ct);
        TicketWorkbench.EnsureTransition(ticket, cancelled);

        ticket.DuplicateOfId = original.Id;
        ticket.ClosedAt = Now;
        await w.CancelActiveVisitsAsync(ticket, ct);
        var body = $"دُمجت مع التذكرة #{original.TicketNumber} — ستتابع حالتك من خلالها."
                   + (string.IsNullOrWhiteSpace(r.Note) ? "" : $" {r.Note.Trim()}");
        w.ChangeStatusWithUpdate(ticket, cancelled, TicketUpdateType.StatusChange, body, visible: true, userId);
        w.AddUpdate(original, TicketUpdateType.System, $"رُبطت بها التذكرة المكررة #{ticket.TicketNumber}.", visible: false, userId);

        notifier.Notify(ticket.RequesterId, NotificationType.TicketUpdated, body, ticket.Id);
        await db.SaveChangesAsync(ct);
    }

    // =====================================================================
    // Requester actions
    // =====================================================================

    public async Task AddRequesterNoteAsync(Guid ticketId, RequesterNoteRequest r, CancellationToken ct)
    {
        var ticket = await LoadOwnAsync(ticketId, ct);
        TicketWorkbench.EnsureOpen(ticket);

        var update = w.AddUpdate(ticket, TicketUpdateType.Comment, r.Body.Trim(), visible: true, ticket.RequesterId);

        // A reply while we were waiting on the requester restarts the clock.
        if (ticket.Status.Code == S.PendingRequester)
        {
            var inProgress = await w.StatusAsync(S.InProgress, ct);
            w.Transition(ticket, inProgress);
            update.OldStatus = ticket.Status;
            update.NewStatus = inProgress;
            ticket.Status = inProgress;
        }

        w.NotifyWorkers(ticket, $"أضاف المستفيد ملاحظة على التذكرة #{ticket.TicketNumber}: {NotificationText.Quote(r.Body)}");
        await db.SaveChangesAsync(ct);
    }

    public async Task ConfirmResolutionAsync(Guid ticketId, ConfirmResolutionRequest r, CancellationToken ct)
    {
        var ticket = await LoadOwnAsync(ticketId, ct);
        if (ticket.Status.Code != S.AwaitingConfirmation)
            throw new ConflictException("لا يوجد حل بانتظار تأكيدك على هذا البلاغ.", "not_awaiting_confirmation");

        var closed = await w.StatusAsync(S.Closed, ct);
        ticket.ConfirmedAt = Now;
        ticket.ClosedAt = Now;
        await w.CancelActiveVisitsAsync(ticket, ct);
        w.ChangeStatusWithUpdate(ticket, closed, TicketUpdateType.Confirmation, "أكّد المستفيد الحل وأُغلقت التذكرة.",
            visible: true, ticket.RequesterId);

        if (r.Score is { } score)
        {
            db.TicketRatings.Add(new TicketRating { TicketId = ticket.Id, UserId = ticket.RequesterId, Score = score, Comment = Clean(r.Comment) });
            await AlertLowRatingAsync(ticket, score, r.Comment, ct);
        }

        w.NotifyWorkers(ticket, $"أكّد المستفيد حل التذكرة #{ticket.TicketNumber} وأُغلقت."
                                + (r.Score is { } s ? $" التقييم: {s}/5 {NotificationText.Quote(r.Comment)}" : ""));
        await db.SaveChangesAsync(ct);
    }

    public async Task RejectResolutionAsync(Guid ticketId, RejectResolutionRequest r, CancellationToken ct)
    {
        var ticket = await LoadOwnAsync(ticketId, ct);
        if (ticket.Status.Code != S.AwaitingConfirmation)
            throw new ConflictException("لا يوجد حل بانتظار تأكيدك على هذا البلاغ.", "not_awaiting_confirmation");

        var inProgress = await w.StatusAsync(S.InProgress, ct);
        ticket.ReopenCount++;
        ticket.ResolvedAt = null;
        ticket.ResolutionSummary = null;
        w.ChangeStatusWithUpdate(ticket, inProgress, TicketUpdateType.Reopen, $"المشكلة ما زالت قائمة: {r.Reason.Trim()}",
            visible: true, ticket.RequesterId);

        w.NotifyWorkers(ticket,
            $"أعاد المستفيد فتح التذكرة #{ticket.TicketNumber}: المشكلة ما زالت قائمة. {NotificationText.Quote(r.Reason)}");
        await db.SaveChangesAsync(ct);
    }

    public async Task RateAsync(Guid ticketId, RateTicketRequest r, CancellationToken ct)
    {
        var ticket = await LoadOwnAsync(ticketId, ct);
        if (ticket.Status.Code != S.Closed)
            throw new ConflictException("يمكن التقييم بعد إغلاق البلاغ فقط.", "not_closed");
        if (await db.TicketRatings.AnyAsync(x => x.TicketId == ticket.Id, ct))
            throw new ConflictException("قيّمت هذا البلاغ مسبقاً.", "already_rated");

        db.TicketRatings.Add(new TicketRating { TicketId = ticket.Id, UserId = ticket.RequesterId, Score = r.Score, Comment = Clean(r.Comment) });
        await AlertLowRatingAsync(ticket, r.Score, r.Comment, ct);
        await db.SaveChangesAsync(ct);
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    /// <summary>Requesters only ever see their own tickets; anything else is "not found".</summary>
    private async Task<Ticket> LoadOwnAsync(Guid id, CancellationToken ct)
    {
        var ticket = await w.LoadUnscopedAsync(id, ct);
        if (ticket.RequesterId != me.RequireUserId()) throw new NotFoundException("التذكرة", id);
        return ticket;
    }

    /// <summary>Applies SLA pause/resume for a status change (does not touch ticket.Status).</summary>
    private void NotifyManagersIfCritical(Ticket ticket, Priority priority, IEnumerable<Guid> managerIds)
    {
        if (!priority.NotifyManager) return;
        // Ticket may not have an Id yet; the notification links through the tracked entity on save.
        foreach (var managerId in managerIds.Distinct())
        {
            if (managerId == me.UserId) continue;
            db.Notifications.Add(new Notification
            {
                UserId = managerId,
                Ticket = ticket,
                Type = NotificationType.TicketCreated,
                Message = NotificationText.Fit($"تذكرة {priority.Code} {priority.Name}: #{ticket.TicketNumber} — {ticket.Title}"),
            });
        }
    }

    /// <summary>"لا بلاغ يضيع": the support staff on the current shift see every new portal ticket.</summary>
    private async Task NotifyOnDutyFrontLineAsync(Ticket ticket, Priority priority, CancellationToken ct)
    {
        var onDuty = await shifts.OnDutyUserIdsAsync(Now, includeStandby: false, ct);
        if (onDuty.Count == 0) return;
        var frontLine = await db.SupportStaff().Where(u => onDuty.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct);
        foreach (var userId in frontLine)
            db.Notifications.Add(new Notification
            {
                UserId = userId,
                Ticket = ticket,
                Type = NotificationType.TicketCreated,
                Message = NotificationText.Fit($"بلاغ جديد {priority.Code}: #{ticket.TicketNumber} — {ticket.Title}"
                                               + $" — من {ticket.Requester.FullName}" + (ticket.Location is null ? "" : $" ({ticket.Location})")),
            });
    }

    /// <summary>Ratings of 1–2 go to whoever subscribes to low-rating alerts, for follow-up.</summary>
    private async Task AlertLowRatingAsync(Ticket ticket, byte score, string? comment, CancellationToken ct)
    {
        if (score > 2) return;
        var reviewers = await db.IdsHoldingAsync(Permissions.Alerts.LowRatings, ct, includeSuperAdmin: false);
        notifier.Notify(reviewers, NotificationType.TicketUpdated,
            $"تقييم منخفض ({score}/5) من {await w.UserNameAsync(ticket.RequesterId, ct)} على التذكرة #{ticket.TicketNumber}: "
            + $"{ticket.Title} — يحتاج متابعة. {NotificationText.Quote(comment)}", ticket.Id);
    }

    private Task<List<Guid>> ManagerIdsAsync(CancellationToken ct) =>
        db.IdsHoldingAsync(Permissions.Alerts.CriticalTickets, ct, includeSuperAdmin: false);

    private async Task<Category?> FindCategoryAsync(Guid? id, CancellationToken ct)
    {
        if (id is null) return null;
        return await db.Categories.FirstOrDefaultAsync(c => c.Id == id && c.IsActive, ct)
               ?? throw RequestValidationException.For("categoryId", "الفئة غير موجودة.");
    }

    private async Task<Priority> DefaultPriorityAsync(Category? category, CancellationToken ct)
    {
        if (category?.DefaultPriorityId is { } id)
            return await db.Priorities.FirstAsync(p => p.Id == id, ct);
        return await db.Priorities.FirstOrDefaultAsync(p => p.Code == "P3", ct)
               ?? await db.Priorities.OrderByDescending(p => p.Level).FirstAsync(ct);
    }

    private static string DeriveTitle(string description)
    {
        var firstLine = description.Trim().Split('\n', 2)[0].Trim();
        return firstLine.Length <= 120 ? firstLine : firstLine[..117] + "...";
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
