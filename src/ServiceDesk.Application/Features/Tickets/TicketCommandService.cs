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
    /// <summary>"تمديد وقت الحل": once per ticket, up to 4 hours, reason required; no approval, managers are told.</summary>
    Task ExtendAsync(Guid ticketId, ServiceDesk.Application.Features.SlaExtensions.ExtendTicketRequest request, CancellationToken ct);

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
    IDataScope scope,
    ServiceDesk.Application.Features.Violations.ITicketIntake intake,
    ServiceDesk.Application.Features.Knowledge.KbStats kbStats) : ITicketCommandService
{
    private DateTime Now => w.Now;

    // =====================================================================
    // Concurrency: the AI analysis writes to a new ticket in the background while people act on it. A command that
    // hits a newer version of the ticket reruns on fresh data (its checks run again, e.g. "already taken").
    // =====================================================================

    public Task AddRequesterNoteAsync(Guid ticketId, RequesterNoteRequest r, CancellationToken ct) => RetryOnConflictAsync(() => AddRequesterNoteOnceAsync(ticketId, r, ct));
    public Task ConfirmResolutionAsync(Guid ticketId, ConfirmResolutionRequest r, CancellationToken ct) => RetryOnConflictAsync(() => ConfirmResolutionOnceAsync(ticketId, r, ct));
    public Task RejectResolutionAsync(Guid ticketId, RejectResolutionRequest r, CancellationToken ct) => RetryOnConflictAsync(() => RejectResolutionOnceAsync(ticketId, r, ct));
    public Task RateAsync(Guid ticketId, RateTicketRequest r, CancellationToken ct) => RetryOnConflictAsync(() => RateOnceAsync(ticketId, r, ct));
    public Task TakeAsync(Guid ticketId, CancellationToken ct) => RetryOnConflictAsync(() => TakeOnceAsync(ticketId, ct));
    public Task AssignAsync(Guid ticketId, AssignTicketRequest r, CancellationToken ct) => RetryOnConflictAsync(() => AssignOnceAsync(ticketId, r, ct));
    public Task AddUpdateAsync(Guid ticketId, AddTicketUpdateRequest r, CancellationToken ct) => RetryOnConflictAsync(() => AddUpdateOnceAsync(ticketId, r, ct));
    public Task ChangeStatusAsync(Guid ticketId, ChangeStatusRequest r, CancellationToken ct) => RetryOnConflictAsync(() => ChangeStatusOnceAsync(ticketId, r, ct));
    public Task ClassifyAsync(Guid ticketId, ClassifyTicketRequest r, CancellationToken ct) => RetryOnConflictAsync(() => ClassifyOnceAsync(ticketId, r, ct));
    public Task ResolveAsync(Guid ticketId, ResolveTicketRequest r, CancellationToken ct) => RetryOnConflictAsync(() => ResolveOnceAsync(ticketId, r, ct));
    public Task MarkDuplicateAsync(Guid ticketId, MarkDuplicateRequest r, CancellationToken ct) => RetryOnConflictAsync(() => MarkDuplicateOnceAsync(ticketId, r, ct));
    public Task ExtendAsync(Guid ticketId, ServiceDesk.Application.Features.SlaExtensions.ExtendTicketRequest r, CancellationToken ct) =>
        RetryOnConflictAsync(() => ExtendOnceAsync(ticketId, r, ct));
    public Task ApplyAiPriorityAsync(Guid ticketId, Guid priorityId, string reason, CancellationToken ct) => RetryOnConflictAsync(() => ApplyAiPriorityOnceAsync(ticketId, priorityId, reason, ct));

    private async Task RetryOnConflictAsync(Func<Task> command)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await command();
                return;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 5)
            {
                db.DiscardChanges();
                // Several people writing to one busy ticket: spread the retries so they don't collide again.
                await Task.Delay(Random.Shared.Next(20, 80) * attempt);
            }
        }
    }

    // =====================================================================
    // Creation
    // =====================================================================

    public async Task<TicketCreatedResponse> CreateAsync(CreateTicketRequest r, CancellationToken ct)
    {
        var requester = await db.Users.FirstAsync(u => u.Id == me.RequireUserId(), ct);
        var article = await FindKbArticleAsync(r.KbArticleId, ct);
        // Opened from a knowledge-base problem: its common issue (title, category, routing) unless one was picked.
        var issue = await FindCommonIssueAsync(r.CommonIssueId ?? article?.CommonIssueId, ct);
        var category = await FindCategoryAsync(issue?.CategoryId ?? article?.CategoryId, ct);
        // The system proposes a priority (category default, else P3); the technician confirms it.
        var priority = await DefaultPriorityAsync(category, ct);

        var ticket = await NewTicketAsync(requester, r.Description, issue?.Title ?? article?.Title, r.Location, r.ContactPhone,
            category, priority, r.FirstSeenAt, TicketChannel.Portal, ct);
        ticket.CommonIssueId = issue?.Id;
        ticket.KbArticleId = article?.Id;
        if (article is not null)
            w.AddUpdate(ticket, TicketUpdateType.System, $"جرّب المستفيد حل المقالة «{article.Title}» قبل فتح البلاغ ولم تُحل المشكلة.",
                visible: false, authorId: null);
        // Every new ticket lands in the intake unit (التقني), which routes it on; its free shift members are on watch.
        ticket.AssignedUnitId = await intake.IntakeUnitIdAsync(ct) ?? ticket.AssignedUnitId;
        await intake.WatchPickupAsync(ticket, Now, ct);

        w.AddUpdate(ticket, TicketUpdateType.System, "استُلم البلاغ وصدر رقم التذكرة.", visible: true, authorId: null);
        // The requester's receipt: the number to quote, and the promise of news at every step.
        notifier.Receipt(requester.Id, NotificationType.TicketCreated,
            $"استُلم بلاغك برقم #{ticket.TicketNumber}: {ticket.Title}. سيصلك إشعار عند كل تحديث عليه حتى إغلاقه.", ticket.Id);
        NotifyManagersIfCritical(ticket, priority, await ManagerIdsAsync(ct));
        await NotifyOnDutyFrontLineAsync(ticket, priority, ct);
        await db.SaveChangesAsync(ct);
        await kbStats.RefreshForTicketAsync(ticket.KbArticleId, ticket.CommonIssueId, ct);
        return new TicketCreatedResponse(ticket.Id, ticket.TicketNumber);
    }

    public async Task<TicketCreatedResponse> CreateOnBehalfAsync(CreateTicketOnBehalfRequest r, CancellationToken ct)
    {
        var agentId = me.RequireUserId();
        var requester = await db.Users.FirstOrDefaultAsync(u => u.Id == r.RequesterId, ct)
            ?? throw RequestValidationException.For("requesterId", "المستفيد غير موجود.");
        if (requester.Status != UserStatus.Active)
            throw RequestValidationException.For("requesterId", "حساب المستفيد غير مفعّل.");
        // A beneficiary, or a colleague the caller's scope covers (never a hidden account such as the general manager's).
        var isBeneficiary = await db.UserRoles.AnyAsync(ur => ur.UserId == requester.Id && ur.Role.Name == SystemRoles.NormalUser, ct);
        if (!isBeneficiary && !await scope.Users(db.Users.AsNoTracking()).AnyAsync(u => u.Id == requester.Id, ct))
            throw RequestValidationException.For("requesterId", "المستفيد غير موجود.");

        var article = await FindKbArticleAsync(r.KbArticleId, ct);
        var issue = await FindCommonIssueAsync(r.CommonIssueId ?? article?.CommonIssueId, ct);
        var category = await FindCategoryAsync(issue?.CategoryId ?? article?.CategoryId, ct);
        // The level is the AI model's; only whoever may change it (the unit manager) sets one up front.
        if (r.PriorityId is not null && !me.Has(Permissions.Tickets.ChangePriority))
            throw new ForbiddenException("مستوى المشكلة يحدده النموذج الذكي، ويغيّره مسؤول الوحدة فقط.", "priority_requires_unit_manager");
        var priority = r.PriorityId is { } pid
            ? await db.Priorities.FirstOrDefaultAsync(p => p.Id == pid, ct)
              ?? throw RequestValidationException.For("priorityId", "الأولوية غير موجودة.")
            : await DefaultPriorityAsync(category, ct);

        var ticket = await NewTicketAsync(requester, r.Description, issue?.Title ?? article?.Title, r.Location, r.ContactPhone,
            category, priority, r.FirstSeenAt, r.Channel, ct);
        ticket.CommonIssueId = issue?.Id;
        ticket.KbArticleId = article?.Id;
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
        await kbStats.RefreshForTicketAsync(ticket.KbArticleId, ticket.CommonIssueId, ct);
        return new TicketCreatedResponse(ticket.Id, ticket.TicketNumber);
    }

    /// <summary>The published knowledge-base problem the ticket was opened from.</summary>
    private async Task<KbArticle?> FindKbArticleAsync(Guid? id, CancellationToken ct) =>
        id is null
            ? null
            : await db.KbArticles.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id && a.Status == KbArticleStatus.Published, ct)
              ?? throw RequestValidationException.For("kbArticleId", "المقالة غير موجودة أو غير منشورة.");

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

    private async Task TakeOnceAsync(Guid ticketId, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var ticket = await w.LoadAsync(ticketId, ct);
        TicketWorkbench.EnsureOpen(ticket);

        // Taking an escalated ticket is how the receiver accepts the escalation.
        var pending = await db.Escalations.Where(e => e.TicketId == ticket.Id && e.AcceptedAt == null)
            .OrderByDescending(e => e.CreatedAt).FirstOrDefaultAsync(ct);
        var taker = await db.Users.Where(u => u.Id == userId).Select(u => new { u.UnitId, u.FullName }).FirstAsync(ct);
        var myUnitId = taker.UnitId;
        // Only an escalation the ticket still follows (not one superseded by a later routing) addresses the taker.
        var addressedToMe = pending is not null
            && ((pending.ToUserId == userId && ticket.AssigneeId == userId)
                || (pending.ToUserId is null && pending.ToUnitId is not null && pending.ToUnitId == myUnitId
                    && ticket.AssignedUnitId == myUnitId));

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
        if (pending is not null)
        {
            pending.AcceptedAt = Now;
            if (pending.FromUserId != ticket.OwnerId)
                notifier.Notify(pending.FromUserId, NotificationType.TicketAssigned,
                    $"قَبِل {await w.UserNameAsync(userId, ct)} التذكرة #{ticket.TicketNumber} التي صعّدتها: {ticket.Title}", ticket.Id);
        }

        ticket.TierStartedAt ??= Now;
        TicketSla.MarkResponded(ticket, Now);

        var firstPickup = ticket.Status.Code == S.New;
        var target = ticket.Status.Code is S.New or S.Transferred ? await w.StatusAsync(S.InProgress, ct) : ticket.Status;
        w.ChangeStatusWithUpdate(ticket, target, TicketUpdateType.Assignment, "بدأ الفني المعالجة.", visible: true, userId);

        if (ticket.OwnerId != userId && ticket.OwnerId is { } ownerId)
            notifier.Notify(ownerId, NotificationType.TicketAssigned,
                $"استلم {await w.UserNameAsync(userId, ct)} تنفيذ التذكرة #{ticket.TicketNumber}: {ticket.Title}", ticket.Id);
        notifier.Notify(ticket.RequesterId, NotificationType.TicketUpdated,
            firstPickup
                ? $"بدأت معالجة بلاغك #{ticket.TicketNumber}: {ticket.Title}"
                : $"استلم الفريق المختص بلاغك #{ticket.TicketNumber} ويعمل عليه الآن.", ticket.Id);
        await db.SaveChangesAsync(ct);
    }

    private async Task AssignOnceAsync(Guid ticketId, AssignTicketRequest r, CancellationToken ct)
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
        if (assignee is not null && unit is not null && assignee.UnitId != unit.Id)
            throw RequestValidationException.For("assigneeId", "الفني المختار ليس من الوحدة المحوَّل إليها.");
        // The same routing again (a double click, a resent request): nothing to do, no duplicate history or alerts.
        if (ticket.AssigneeId == assignee?.Id && ticket.AssignedUnitId == (unit?.Id ?? assignee?.UnitId)
            && ticket.Status.Code == (assignee is not null && assignee.Id == ticket.OwnerId ? S.InProgress : S.Transferred))
            return;

        var previousAssignee = ticket.AssigneeId;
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
            w.AddUpdate(ticket, TicketUpdateType.Assignment, $"أُسند التنفيذ إلى {await w.UserNameAsync(assignee.Id, ct)}.", visible: false, userId);

        var details = $"#{ticket.TicketNumber} ({ticket.Priority.Code}): {ticket.Title} — من {await w.UserNameAsync(userId, ct)}"
                      + (string.IsNullOrWhiteSpace(r.Note) ? "" : $" — ملاحظة: {NotificationText.Quote(r.Note)}");
        if (assignee is not null)
            notifier.Notify(assignee.Id, NotificationType.TicketAssigned, $"أُسندت إليك التذكرة {details}", ticket.Id);
        else
            notifier.Notify(await w.UnitAgentIdsAsync(unit!.Id, ct), NotificationType.TicketAssigned,
                $"حُوّلت إلى فريقكم التذكرة {details}", ticket.Id);
        // Whoever held the execution until now, and the owner (still accountable) when someone else routed it.
        if (previousAssignee is { } previous && previous != assignee?.Id && previous != ticket.OwnerId)
            notifier.Notify(previous, NotificationType.TicketAssigned,
                $"لم تعد مكلّفاً بتنفيذ التذكرة #{ticket.TicketNumber}: حُوّلت إلى {(assignee is null ? unit!.Name : await w.UserNameAsync(assignee.Id, ct))}.",
                ticket.Id);
        if (ticket.OwnerId is { } owner && owner != assignee?.Id)
            notifier.Notify(owner, NotificationType.TicketAssigned, $"حُوّل تنفيذ تذكرتك {details}", ticket.Id);
        notifier.Notify(ticket.RequesterId, NotificationType.TicketUpdated,
            $"بلاغك #{ticket.TicketNumber}: حُوّل التنفيذ إلى {publicTarget}.", ticket.Id);
        await db.SaveChangesAsync(ct);
    }

    private async Task AddUpdateOnceAsync(Guid ticketId, AddTicketUpdateRequest r, CancellationToken ct)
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

    private async Task ChangeStatusOnceAsync(Guid ticketId, ChangeStatusRequest r, CancellationToken ct)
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
        // Taking back a solution that awaited confirmation reopens the work: same as the requester rejecting it
        // (the resolution is cleared so the SLA clock and the reports see an open ticket again).
        var reopening = ticket.Status.Code == S.AwaitingConfirmation; // the workbench clears the resolution
        var body = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();
        w.ChangeStatusWithUpdate(ticket, status, reopening ? TicketUpdateType.Reopen : TicketUpdateType.StatusChange, body, visible: true, userId);
        if (status.Code == S.Cancelled)
        {
            ticket.ClosedAt = Now;
            await w.CancelActiveVisitsAsync(ticket, ct);
        }

        notifier.Notify(ticket.RequesterId, status.Code == S.Cancelled ? NotificationType.TicketClosed : NotificationType.TicketUpdated,
            $"بلاغك #{ticket.TicketNumber}: {status.RequesterLabel}." + (body is null ? "" : $" {NotificationText.Quote(body)}"),
            ticket.Id);
        w.NotifyWorkers(ticket, $"غيّر {await w.UserNameAsync(userId, ct)} حالة التذكرة #{ticket.TicketNumber} إلى «{status.Name}»."
                                + (body is null ? "" : $" {NotificationText.Quote(body)}"));
        await db.SaveChangesAsync(ct);
    }

    private async Task ClassifyOnceAsync(Guid ticketId, ClassifyTicketRequest r, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var ticket = await w.LoadAsync(ticketId, ct);
        TicketWorkbench.EnsureOpen(ticket);
        w.EnsureCanWork(ticket);

        var priority = r.PriorityId is not { } priorityId || priorityId == ticket.PriorityId
            ? ticket.Priority
            : await db.Priorities.FirstOrDefaultAsync(p => p.Id == priorityId, ct)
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
            TicketSla.ApplyPriority(ticket, priority, Now);
            NotifyManagersIfCritical(ticket, priority, await ManagerIdsAsync(ct));
            w.NotifyWorkers(ticket, $"تغيّر مستوى التذكرة #{ticket.TicketNumber} من {oldPriority.Code} إلى {priority.Code} {priority.Name}"
                                    + $" — بواسطة {await w.UserNameAsync(userId, ct)}. تحقق من الوقت المتبقي للحل.");
            // A person overruled the level the model applied: that counts against the model's accuracy.
            var applied = await db.AiSuggestions.Where(s => s.TicketId == ticket.Id && s.SuggestionType == AiSuggestionType.Priority
                && s.Outcome == AiSuggestionOutcome.Accepted && s.DecidedById == null).ToListAsync(ct);
            foreach (var s in applied)
            {
                s.Outcome = AiSuggestionOutcome.Rejected;
                s.DecidedById = userId;
            }
        }

        var note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();
        w.AddUpdate(ticket, TicketUpdateType.PriorityChange,
            note ?? $"صُنّفت التذكرة: {priority.Code} {priority.Name}" + (category is null ? "" : $" — {category.Name}"),
            visible: false, userId, oldPriority: oldPriority, newPriority: priority);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The AI model sets the level of a new ticket (no user; recorded in the ticket's log).</summary>
    private async Task ApplyAiPriorityOnceAsync(Guid ticketId, Guid priorityId, string reason, CancellationToken ct)
    {
        // Runs in the background analysis (no signed-in user), so not limited to a data scope.
        var ticket = await w.LoadUnscopedAsync(ticketId, ct);
        if (ticket.Status.IsClosed || ticket.PriorityId == priorityId) return;
        // A level set by a person (the unit manager) is final: the model never overrides it.
        if (await db.TicketUpdates.AnyAsync(u => u.TicketId == ticketId && u.UpdateType == TicketUpdateType.PriorityChange
                && u.AuthorId != null && u.OldPriorityId != u.NewPriorityId, ct))
            return;
        var priority = await db.Priorities.FirstAsync(p => p.Id == priorityId, ct);
        var oldPriority = ticket.Priority;
        ticket.Priority = priority;
        ticket.PriorityId = priority.Id;
        TicketSla.ApplyPriority(ticket, priority, Now);
        NotifyManagersIfCritical(ticket, priority, await ManagerIdsAsync(ct));
        w.AddUpdate(ticket, TicketUpdateType.PriorityChange, $"حدّد النموذج الذكي مستوى المشكلة: {priority.Code} {priority.Name} — {reason}",
            visible: false, authorId: null, oldPriority: oldPriority, newPriority: priority);
        await db.SaveChangesAsync(ct);
    }

    private async Task ResolveOnceAsync(Guid ticketId, ResolveTicketRequest r, CancellationToken ct)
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
        w.NotifyWorkers(ticket, $"حلّ {await w.UserNameAsync(userId, ct)} التذكرة #{ticket.TicketNumber} وهي بانتظار تأكيد المستفيد: "
                                + NotificationText.Quote(ticket.ResolutionSummary));
        await db.SaveChangesAsync(ct);
    }

    private async Task ExtendOnceAsync(Guid ticketId, ServiceDesk.Application.Features.SlaExtensions.ExtendTicketRequest r, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var ticket = await w.LoadAsync(ticketId, ct);
        TicketWorkbench.EnsureOpen(ticket);
        w.EnsureCanWork(ticket);
        if (ticket.ResolvedAt is not null || ticket.Status.Code == S.AwaitingConfirmation)
            throw new BusinessRuleException("التذكرة محلولة وبانتظار تأكيد المستفيد؛ لا حاجة لتمديد الوقت.", "already_resolved");
        if (ticket.SlaExtendedMinutes > 0 || await db.SlaExtensions.AnyAsync(e => e.TicketId == ticket.Id, ct))
            throw new ConflictException("مُدّد وقت هذه التذكرة مسبقاً؛ التمديد مرة واحدة فقط.", "already_extended");

        var now = Now;
        var elapsed = TicketSla.ElapsedMinutes(ticket, now);
        int? sinceTaken = ticket.TierStartedAt is { } taken ? Math.Max(0, (int)Math.Floor((now - taken).TotalMinutes)) : null;
        var previousDue = ticket.ResolutionDueAt;
        var late = TicketSla.Extend(ticket, r.Minutes, now);
        if (!late)
        {
            // The early warning fires again before the NEW deadline (it is raised once per ticket otherwise).
            db.SlaEvents.RemoveRange(await db.SlaEvents
                .Where(e => e.TicketId == ticket.Id && e.EventType == SlaEventType.ResolutionWarning).ToListAsync(ct));
        }

        var technician = await db.Users.Where(u => u.Id == userId).Select(u => new { u.FullName, u.UnitId }).FirstAsync(ct);
        var shiftName = (await shifts.ResolveAsync(now, ct))?.Current.Shift.Name;
        var reason = r.Reason.Trim();
        db.SlaExtensions.Add(new SlaExtension
        {
            TicketId = ticket.Id,
            UserId = userId,
            UnitId = ticket.AssignedUnitId ?? technician.UnitId,
            ShiftName = shiftName,
            Minutes = r.Minutes,
            Reason = reason,
            ElapsedMinutes = elapsed,
            MinutesSinceTaken = sinceTaken,
            PreviousDueAt = previousDue,
            NewDueAt = ticket.ResolutionDueAt,
            WasLate = late,
            CreatedAt = now,
        });
        // Internal only: the requester is not told about the extension.
        w.AddUpdate(ticket, TicketUpdateType.System,
            $"مُدّد وقت الحل {DurationText(r.Minutes)} بعد {DurationText(elapsed)} من وصول البلاغ" + (late ? " (بعد تجاوز الوقت؛ تبقى متأخرة)" : "")
            + $". السبب: {reason}", visible: false, userId);

        // The center managers and the managers of the ticket's unit (and of the technician's unit).
        var units = new[] { ticket.AssignedUnitId, technician.UnitId }.OfType<Guid>().Distinct().ToList();
        var managers = await db.Users.Where(u => u.Status == UserStatus.Active
                && (u.UserRoles.Any(ur => ur.Role.Name == SystemRoles.CenterManager)
                    || (u.UnitId != null && units.Contains(u.UnitId.Value) && u.UserRoles.Any(ur => ur.Role.Name == SystemRoles.UnitManager))))
            .Select(u => u.Id).ToListAsync(ct);
        notifier.Notify(managers, NotificationType.SlaExtended, NotificationText.Fit(
            $"تمديد وقت: مدّد {await w.UserNameAsync(userId, ct)}" + (shiftName is null ? "" : $" (الوردية {shiftName})")
            + $" وقت حل التذكرة #{ticket.TicketNumber} «{ticket.Title}» {DurationText(r.Minutes)} بعد {DurationText(elapsed)} من وصولها"
            + (late ? "، وكانت قد تجاوزت الوقت" : "") + $". السبب: {reason}"), ticket.Id);
        await db.SaveChangesAsync(ct);
    }

    private static string DurationText(int minutes) =>
        minutes < 60 ? $"{minutes} دقيقة"
        : minutes % 60 == 0 ? (minutes / 60 == 1 ? "ساعة" : minutes / 60 == 2 ? "ساعتين" : $"{minutes / 60} ساعات")
        : $"{minutes / 60} س {minutes % 60} د";

    private async Task MarkDuplicateOnceAsync(Guid ticketId, MarkDuplicateRequest r, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var ticket = await w.LoadAsync(ticketId, ct);
        w.EnsureCanWork(ticket);

        if (r.DuplicateOfId == ticket.Id)
            throw RequestValidationException.For("duplicateOfId", "لا يمكن ربط التذكرة بنفسها.");
        // The original must be a ticket the caller may see (its number is shown to the requester).
        var original = await scope.Tickets(db.Tickets).Include(t => t.Status).FirstOrDefaultAsync(t => t.Id == r.DuplicateOfId, ct)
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

        notifier.Notify(ticket.RequesterId, NotificationType.TicketClosed, $"بلاغك #{ticket.TicketNumber}: {body}", ticket.Id);
        w.NotifyWorkers(ticket, $"دُمجت التذكرة #{ticket.TicketNumber} مع #{original.TicketNumber} وأُغلقت كمكررة.");
        w.NotifyWorkers(original, $"رُبطت بالتذكرة #{original.TicketNumber} تذكرة مكررة #{ticket.TicketNumber} (يتابع مستفيدها من خلال تذكرتك).");
        await db.SaveChangesAsync(ct);
    }

    // =====================================================================
    // Requester actions
    // =====================================================================

    private async Task AddRequesterNoteOnceAsync(Guid ticketId, RequesterNoteRequest r, CancellationToken ct)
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

        await w.NotifyWorkersOrTeamAsync(ticket, $"أضاف المستفيد ملاحظة على التذكرة #{ticket.TicketNumber}: {NotificationText.Quote(r.Body)}", ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task ConfirmResolutionOnceAsync(Guid ticketId, ConfirmResolutionRequest r, CancellationToken ct)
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
        notifier.Receipt(ticket.RequesterId, NotificationType.TicketClosed,
            $"أُغلق بلاغك #{ticket.TicketNumber} بعد تأكيدك. شكراً لك"
            + (r.Score is null ? " — قيّم الخدمة من صفحة البلاغ ليساعدنا رأيك على التحسين." : " على تقييمك."), ticket.Id);
        await db.SaveChangesAsync(ct);
    }

    private async Task RejectResolutionOnceAsync(Guid ticketId, RejectResolutionRequest r, CancellationToken ct)
    {
        var ticket = await LoadOwnAsync(ticketId, ct);
        if (ticket.Status.Code != S.AwaitingConfirmation)
            throw new ConflictException("لا يوجد حل بانتظار تأكيدك على هذا البلاغ.", "not_awaiting_confirmation");

        var inProgress = await w.StatusAsync(S.InProgress, ct);
        w.ChangeStatusWithUpdate(ticket, inProgress, TicketUpdateType.Reopen, $"المشكلة ما زالت قائمة: {r.Reason.Trim()}",
            visible: true, ticket.RequesterId);

        await w.NotifyWorkersOrTeamAsync(ticket,
            $"أعاد المستفيد فتح التذكرة #{ticket.TicketNumber}: المشكلة ما زالت قائمة. {NotificationText.Quote(r.Reason)}", ct);
        notifier.Receipt(ticket.RequesterId, NotificationType.TicketUpdated,
            $"أُعيد فتح بلاغك #{ticket.TicketNumber} وأُبلغ الفريق بأن المشكلة ما زالت قائمة. سنوافيك بالتحديثات.", ticket.Id);
        await db.SaveChangesAsync(ct);
    }

    private async Task RateOnceAsync(Guid ticketId, RateTicketRequest r, CancellationToken ct)
    {
        var ticket = await LoadOwnAsync(ticketId, ct);
        if (ticket.Status.Code != S.Closed)
            throw new ConflictException("يمكن التقييم بعد إغلاق البلاغ فقط.", "not_closed");
        if (await db.TicketRatings.AnyAsync(x => x.TicketId == ticket.Id, ct))
            throw new ConflictException("قيّمت هذا البلاغ مسبقاً.", "already_rated");

        db.TicketRatings.Add(new TicketRating { TicketId = ticket.Id, UserId = ticket.RequesterId, Score = r.Score, Comment = Clean(r.Comment) });
        await AlertLowRatingAsync(ticket, r.Score, r.Comment, ct);
        notifier.Notify(new[] { ticket.OwnerId, ticket.AssigneeId }.OfType<Guid>(), NotificationType.TicketRated,
            $"قيّم المستفيد التذكرة #{ticket.TicketNumber}: {r.Score}/5 {NotificationText.Quote(r.Comment)}", ticket.Id);
        notifier.Receipt(ticket.RequesterId, NotificationType.TicketRated, $"شكراً لتقييمك بلاغ #{ticket.TicketNumber} ({r.Score}/5).", ticket.Id);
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
        // Only the unit the ticket landed in (التقني at intake): the other units hear of it when it's routed to them.
        var unitId = ticket.AssignedUnitId;
        var frontLine = await db.SupportStaff()
            .Where(u => onDuty.Contains(u.Id) && (unitId == null || u.UnitId == unitId) && u.Id != me.UserId)
            .Select(u => u.Id).ToListAsync(ct);
        var requesterName = await w.UserNameAsync(ticket.RequesterId, ct);
        foreach (var userId in frontLine)
            db.Notifications.Add(new Notification
            {
                UserId = userId,
                Ticket = ticket,
                Type = NotificationType.TicketCreated,
                Message = NotificationText.Fit($"بلاغ جديد {priority.Code}: #{ticket.TicketNumber} — {ticket.Title}"
                                               + $" — من {requesterName}" + (ticket.Location is null ? "" : $" ({ticket.Location})")),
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
