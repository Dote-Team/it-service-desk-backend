using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using P = ServiceDesk.Domain.Constants.Permissions;
using ServiceDesk.Api.Infrastructure;
using Microsoft.AspNetCore.RateLimiting;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Ai;
using ServiceDesk.Application.Features.Attachments;
using ServiceDesk.Application.Features.Escalations;
using ServiceDesk.Application.Features.FieldVisits;
using ServiceDesk.Application.Features.Tickets;
using ServiceDesk.Domain.Constants;

namespace ServiceDesk.Api.Controllers;

/// <summary>Support team interface: ticket board, ticket handling, attachments.</summary>
[ApiController]
[Route("api/tickets")]
[Authorize]
public class TicketsController(
    ITicketQueryService queries,
    ITicketCommandService commands,
    IAttachmentService attachments,
    IEscalationService escalations,
    IFieldVisitService fieldVisits,
    ITicketAssistant assistant,
    TicketAnalysisQueue analysis) : ControllerBase
{
    /// <summary>لوحة البلاغات</summary>
    /// <remarks>بلاغات الفريق مرتبة حسب الأولوية ثم الوقت المتبقي. view: all | p1 | breached | transferred | awaiting | mine | unassigned | closed.<br/>الصلاحية: Tickets.View.</remarks>
    [HasPermission(P.Tickets.View)]
    [HttpGet]
    public Task<PagedResult<TicketListItem>> Board([FromQuery] TicketBoardQuery query, CancellationToken ct) =>
        queries.GetBoardAsync(query, ct);

    /// <summary>عدادات تبويبات اللوحة</summary>
    /// <remarks>عدد البلاغات بكل تبويب من تبويبات لوحة البلاغات.<br/>الصلاحية: Tickets.View.</remarks>
    [HasPermission(P.Tickets.View)]
    [HttpGet("counts")]
    public Task<BoardCounts> Counts(CancellationToken ct) => queries.GetBoardCountsAsync(ct);

    /// <summary>تفاصيل بلاغ</summary>
    /// <remarks>كل تفاصيل البلاغ: البيانات، التحديثات، المرفقات، الـ SLA، السجل.<br/>الصلاحية: Tickets.View.</remarks>
    [HasPermission(P.Tickets.View)]
    [HttpGet("{id:guid}")]
    public Task<TicketDetail> Get(Guid id, CancellationToken ct) => queries.GetDetailAsync(id, ct);

    /// <summary>فتح بلاغ نيابة عن متصل</summary>
    /// <remarks>الموظف يفتح بلاغ نيابة عن مستفيد (اتصال هاتفي) ويصير هو المالك. يحلّله المساعد الذكي مباشرة.<br/>الصلاحية: Tickets.CreateOnBehalf.</remarks>
    [HasPermission(P.Tickets.CreateOnBehalf)]
    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.Submissions)]
    public async Task<ActionResult<TicketCreatedResponse>> CreateOnBehalf(CreateTicketOnBehalfRequest request, CancellationToken ct)
    {
        var created = await commands.CreateOnBehalfAsync(request, ct);
        analysis.Enqueue(created.Id);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    /// <summary>اقتراحات من الأرشيف</summary>
    /// <remarks>اقتراحات المساعد الذكي (القرار للفني): التصنيف، الأولوية، البلاغ الأصلي إذا مكرر، وحلول نجحت ببلاغات مشابهة مع مصدرها، ولكل اقتراح نسبة ثقة وسبب.<br/>الصلاحية: Tickets.View.</remarks>
    [HasPermission(P.Tickets.View)]
    [HttpGet("{id:guid}/suggestions")]
    public Task<IReadOnlyList<AiSuggestionDto>> Suggestions(Guid id, CancellationToken ct) => assistant.GetForTicketAsync(id, ct);

    /// <summary>قبول اقتراح</summary>
    /// <remarks>يطبّق الاقتراح (تصنيف / أولوية / دمج مع الأصلي) بنفس قواعد التنفيذ اليدوي.<br/>الصلاحية: Tickets.Work.</remarks>
    [HasPermission(P.Tickets.Work)]
    [HttpPost("{id:guid}/suggestions/{suggestionId:guid}/accept")]
    public Task<AiSuggestionDto> AcceptSuggestion(Guid id, Guid suggestionId, CancellationToken ct) =>
        assistant.AcceptAsync(id, suggestionId, ct);

    /// <summary>رفض اقتراح</summary>
    /// <remarks>يرفض اقتراح المساعد الذكي.<br/>الصلاحية: Tickets.Work.</remarks>
    [HasPermission(P.Tickets.Work)]
    [HttpPost("{id:guid}/suggestions/{suggestionId:guid}/reject")]
    public Task<AiSuggestionDto> RejectSuggestion(Guid id, Guid suggestionId, CancellationToken ct) =>
        assistant.RejectAsync(id, suggestionId, ct);

    /// <summary>استلام البلاغ</summary>
    /// <remarks>يصير الموظف المالك إذا البلاغ ما عنده مالك، وإلا يصير المنفّذ. ويُستخدم أيضاً لقبول تصعيد.<br/>الصلاحية: Tickets.Work.</remarks>
    [HasPermission(P.Tickets.Work)]
    [HttpPost("{id:guid}/take")]
    public async Task<IActionResult> Take(Guid id, CancellationToken ct)
    {
        await commands.TakeAsync(id, ct);
        return NoContent();
    }

    /// <summary>تحويل التنفيذ</summary>
    /// <remarks>يحوّل تنفيذ البلاغ لفني و/أو فريق متخصص. الملكية تبقى لنفس الشخص.<br/>الصلاحية: Tickets.Assign.</remarks>
    [HasPermission(P.Tickets.Assign)]
    [HttpPost("{id:guid}/assign")]
    public async Task<IActionResult> Assign(Guid id, AssignTicketRequest request, CancellationToken ct)
    {
        await commands.AssignAsync(id, request, ct);
        return NoContent();
    }

    /// <summary>رد أو ملاحظة داخلية</summary>
    /// <remarks>visibleToRequester=true رد يشوفه المستفيد، وإلا ملاحظة داخلية للفريق فقط.<br/>الصلاحية: Tickets.Work.</remarks>
    [HasPermission(P.Tickets.Work)]
    [HttpPost("{id:guid}/updates")]
    [EnableRateLimiting(RateLimitPolicies.Submissions)]
    public async Task<IActionResult> AddUpdate(Guid id, AddTicketUpdateRequest request, CancellationToken ct)
    {
        await commands.AddUpdateAsync(id, request, ct);
        return NoContent();
    }

    /// <summary>تغيير الحالة</summary>
    /// <remarks>قيد التنفيذ، أو بانتظار المستفيد (يوقف عدّاد الـ SLA)، أو ملغي.<br/>الصلاحية: Tickets.Work.</remarks>
    [HasPermission(P.Tickets.Work)]
    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> ChangeStatus(Guid id, ChangeStatusRequest request, CancellationToken ct)
    {
        await commands.ChangeStatusAsync(id, request, ct);
        return NoContent();
    }

    /// <summary>تصنيف البلاغ</summary>
    /// <remarks>تأكيد / تغيير الأولوية والتصنيف. تغيير الأولوية يعيد حساب مواعيد الـ SLA.<br/>الصلاحية: Tickets.Work.</remarks>
    [HasPermission(P.Tickets.Work)]
    [HttpPost("{id:guid}/classify")]
    public async Task<IActionResult> Classify(Guid id, ClassifyTicketRequest request, CancellationToken ct)
    {
        await commands.ClassifyAsync(id, request, ct);
        return NoContent();
    }

    /// <summary>حل البلاغ</summary>
    /// <remarks>يعلّم البلاغ كمحلول مع وصف الحل؛ ينتظر تأكيد المستفيد (عدّاد الـ SLA متوقف).<br/>الصلاحية: Tickets.Work.</remarks>
    [HasPermission(P.Tickets.Work)]
    [HttpPost("{id:guid}/resolve")]
    public async Task<IActionResult> Resolve(Guid id, ResolveTicketRequest request, CancellationToken ct)
    {
        await commands.ResolveAsync(id, request, ct);
        return NoContent();
    }

    /// <summary>تصعيد البلاغ</summary>
    /// <remarks>تصعيد بالقالب (السبب، إلى منو، الوقت المصروف، شنو تجرّب). المستلم (فني محدد أو فريق مختص؛ واحد منهما إلزامي) يقبله عبر POST /take.<br/>الصلاحية: Tickets.Escalate.</remarks>
    /// <summary>تمديد وقت الحل</summary>
    /// <remarks>مرة واحدة لكل تذكرة، حتى 4 ساعات، والسبب إجباري. يُطبَّق فوراً دون موافقة ويُبلَّغ مدير المركز ومسؤول الوحدة.
    /// إن كانت التذكرة قد تجاوزت الوقت تبقى محسوبة متأخرة. للمالك أو المنفّذ أو المشرف. لا يظهر للمستفيد.
    /// <br/>الصلاحية: Tickets.Work.</remarks>
    [HasPermission(P.Tickets.Work)]
    [HttpPost("{id:guid}/extend")]
    public async Task<IActionResult> Extend(Guid id, ServiceDesk.Application.Features.SlaExtensions.ExtendTicketRequest request, CancellationToken ct)
    {
        await commands.ExtendAsync(id, request, ct);
        return NoContent();
    }

    [HasPermission(P.Tickets.Escalate)]
    [HttpPost("{id:guid}/escalate")]
    public async Task<ActionResult<EscalationDto>> Escalate(Guid id, EscalateTicketRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await escalations.EscalateAsync(id, request, ct));

    /// <summary>سجل تصعيدات البلاغ</summary>
    /// <remarks>كل التصعيدات اللي صارت على البلاغ.<br/>الصلاحية: Tickets.View.</remarks>
    [HasPermission(P.Tickets.View)]
    [HttpGet("{id:guid}/escalations")]
    public Task<IReadOnlyList<EscalationDto>> Escalations(Guid id, CancellationToken ct) => escalations.GetForTicketAsync(id, ct);

    /// <summary>جدولة زيارة ميدانية</summary>
    /// <remarks>ينشئ زيارة ميدانية للبلاغ؛ التنفيذ ينتقل للفني الميداني.<br/>الصلاحية: FieldVisits.Schedule.</remarks>
    [HasPermission(P.FieldVisits.Schedule)]
    [HttpPost("{id:guid}/field-visits")]
    public async Task<ActionResult<FieldVisitDto>> ScheduleVisit(Guid id, ScheduleFieldVisitRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await fieldVisits.ScheduleAsync(id, request, ct));

    /// <summary>تعليم كمكرر</summary>
    /// <remarks>يربط البلاغ ببلاغ أصلي ويغلقه كمكرر.<br/>الصلاحية: Tickets.MarkDuplicate.</remarks>
    [HasPermission(P.Tickets.MarkDuplicate)]
    [HttpPost("{id:guid}/duplicate")]
    public async Task<IActionResult> MarkDuplicate(Guid id, MarkDuplicateRequest request, CancellationToken ct)
    {
        await commands.MarkDuplicateAsync(id, request, ct);
        return NoContent();
    }

    /// <summary>رفع مرفق (فريق الدعم)</summary>
    /// <remarks>يرفع ملف كمالك البلاغ أو المنفّذ أو مشرف. داخلي إلا إذا visibleToRequester=true.<br/>الصلاحية: Tickets.Work.</remarks>
    [HasPermission(P.Tickets.Work)]
    [HttpPost("{id:guid}/attachments")]
    [EnableRateLimiting(RateLimitPolicies.Submissions)]
    [RequestSizeLimit(AttachmentLimits.RequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentLimits.RequestBytes)]
    public async Task<ActionResult<AttachmentDto>> Upload(Guid id, IFormFile file, [FromForm] string? note,
        [FromForm] bool visibleToRequester = false, CancellationToken ct = default)
    {
        await using var stream = file.OpenReadStream();
        var dto = await attachments.UploadAsStaffAsync(id, new UploadFile(stream, file.FileName, file.Length), note, visibleToRequester, ct);
        return StatusCode(StatusCodes.Status201Created, dto);
    }

    /// <summary>تنزيل مرفق (فريق الدعم)</summary>
    /// <remarks>ينزّل مرفق من البلاغ (دائماً كتنزيل، ما ينفتح بالمتصفح).<br/>الصلاحية: Tickets.View.</remarks>
    [HasPermission(P.Tickets.View)]
    [HttpGet("{id:guid}/attachments/{attachmentId:guid}")]
    public async Task<IActionResult> Download(Guid id, Guid attachmentId, CancellationToken ct)
    {
        var file = await attachments.DownloadAsStaffAsync(id, attachmentId, ct);
        return AttachmentLimits.ToFileResult(this, file);
    }
}

/// <summary>Requester portal: "بلاغاتي". Every endpoint only sees the caller's own tickets.</summary>
[ApiController]
[Route("api/me/tickets")]
[Authorize]
public class MyTicketsController(
    ITicketQueryService queries,
    ITicketCommandService commands,
    IAttachmentService attachments,
    TicketAnalysisQueue analysis) : ControllerBase
{
    /// <summary>بلاغاتي</summary>
    /// <remarks>بلاغات المستخدم الحالي فقط. state: all | open | closed. البحث يشمل الحلول المطبّقة أيضاً.<br/>الصلاحية: MyTickets.View.</remarks>
    [HasPermission(P.MyTickets.View)]
    [HttpGet]
    public Task<PagedResult<MyTicketItem>> List([FromQuery] MyTicketsQuery query, CancellationToken ct) =>
        queries.GetMyTicketsAsync(query, ct);

    /// <summary>ملخص بلاغاتي</summary>
    /// <remarks>عدادات بلاغات المستخدم (مفتوحة، بانتظار تأكيدي، مغلقة...).<br/>الصلاحية: MyTickets.View.</remarks>
    [HasPermission(P.MyTickets.View)]
    [HttpGet("summary")]
    public Task<MyTicketsSummary> Summary(CancellationToken ct) => queries.GetMySummaryAsync(ct);

    /// <summary>تفاصيل بلاغي</summary>
    /// <remarks>تفاصيل بلاغ من بلاغات المستخدم (بدون الملاحظات الداخلية).<br/>الصلاحية: MyTickets.View.</remarks>
    [HasPermission(P.MyTickets.View)]
    [HttpGet("{id:guid}")]
    public Task<MyTicketDetail> Get(Guid id, CancellationToken ct) => queries.GetMyTicketAsync(id, ct);

    /// <summary>فتح بلاغ جديد</summary>
    /// <remarks>المستفيد يرسل بلاغ (الأسئلة الأربعة) ويرجع رقم البلاغ مباشرة. يحلّله المساعد الذكي للفريق.<br/>الصلاحية: MyTickets.Create.</remarks>
    [HasPermission(P.MyTickets.Create)]
    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.Submissions)]
    public async Task<ActionResult<TicketCreatedResponse>> Create(CreateTicketRequest request, CancellationToken ct)
    {
        var created = await commands.CreateAsync(request, ct);
        // Suggestions for the team (never shown to the requester); also closes the loop on assistant answers.
        analysis.Enqueue(created.Id);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    /// <summary>إضافة ملاحظة على بلاغي</summary>
    /// <remarks>المستفيد يضيف معلومة أو رد على بلاغه.<br/>الصلاحية: MyTickets.View.</remarks>
    [HasPermission(P.MyTickets.View)]
    [HttpPost("{id:guid}/notes")]
    [EnableRateLimiting(RateLimitPolicies.Submissions)]
    public async Task<IActionResult> AddNote(Guid id, RequesterNoteRequest request, CancellationToken ct)
    {
        await commands.AddRequesterNoteAsync(id, request, ct);
        return NoContent();
    }

    /// <summary>نعم، أكّد وقيّم</summary>
    /// <remarks>المستفيد يأكد الحل فيُغلق البلاغ، مع تقييم اختياري 1-5.<br/>الصلاحية: MyTickets.View.</remarks>
    [HasPermission(P.MyTickets.View)]
    [HttpPost("{id:guid}/confirm")]
    public async Task<IActionResult> Confirm(Guid id, ConfirmResolutionRequest request, CancellationToken ct)
    {
        await commands.ConfirmResolutionAsync(id, request, ct);
        return NoContent();
    }

    /// <summary>لا، ما زالت قائمة</summary>
    /// <remarks>المستفيد يرفض الحل فيُعاد فتح البلاغ.<br/>الصلاحية: MyTickets.View.</remarks>
    [HasPermission(P.MyTickets.View)]
    [HttpPost("{id:guid}/reject")]
    public async Task<IActionResult> Reject(Guid id, RejectResolutionRequest request, CancellationToken ct)
    {
        await commands.RejectResolutionAsync(id, request, ct);
        return NoContent();
    }

    /// <summary>تقييم البلاغ</summary>
    /// <remarks>تقييم الخدمة 1-5 مع تعليق بعد الإغلاق.<br/>الصلاحية: MyTickets.View.</remarks>
    [HasPermission(P.MyTickets.View)]
    [HttpPost("{id:guid}/rating")]
    public async Task<IActionResult> Rate(Guid id, RateTicketRequest request, CancellationToken ct)
    {
        await commands.RateAsync(id, request, ct);
        return NoContent();
    }

    /// <summary>رفع مرفق على بلاغي</summary>
    /// <remarks>المستفيد يرفع ملف (صورة / مستند) على بلاغه.<br/>الصلاحية: MyTickets.View.</remarks>
    [HasPermission(P.MyTickets.View)]
    [HttpPost("{id:guid}/attachments")]
    [EnableRateLimiting(RateLimitPolicies.Submissions)]
    [RequestSizeLimit(AttachmentLimits.RequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentLimits.RequestBytes)]
    public async Task<ActionResult<AttachmentDto>> Upload(Guid id, IFormFile file, [FromForm] string? note, CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        var dto = await attachments.UploadAsRequesterAsync(id, new UploadFile(stream, file.FileName, file.Length), note, ct);
        return StatusCode(StatusCodes.Status201Created, dto);
    }

    /// <summary>تنزيل مرفق من بلاغي</summary>
    /// <remarks>ينزّل مرفق ظاهر للمستفيد من بلاغه.<br/>الصلاحية: MyTickets.View.</remarks>
    [HasPermission(P.MyTickets.View)]
    [HttpGet("{id:guid}/attachments/{attachmentId:guid}")]
    public async Task<IActionResult> Download(Guid id, Guid attachmentId, CancellationToken ct)
    {
        var file = await attachments.DownloadAsRequesterAsync(id, attachmentId, ct);
        return AttachmentLimits.ToFileResult(this, file);
    }
}

internal static class AttachmentLimits
{
    /// <summary>Hard ceiling for the whole multipart request; the per-file limit (Attachments:MaxFileSizeMb) is checked in the service.</summary>
    public const long RequestBytes = 30L * 1024 * 1024;

    public static IActionResult ToFileResult(ControllerBase controller, FileDownload file)
    {
        controller.Response.Headers.XContentTypeOptions = "nosniff";
        // Always download, never render inline (prevents stored-XSS through uploaded files).
        return controller.File(file.Content, file.MimeType, file.FileName);
    }
}
