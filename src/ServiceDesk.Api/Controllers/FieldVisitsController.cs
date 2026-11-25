using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using P = ServiceDesk.Domain.Constants.Permissions;
using ServiceDesk.Api.Infrastructure;
using ServiceDesk.Application.Features.FieldVisits;
using ServiceDesk.Application.Features.Templates;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Api.Controllers;

/// <summary>"الزيارات الميدانية" screen. Visits are created from a ticket: POST /api/tickets/{id}/field-visits.</summary>
[ApiController]
[Route("api/field-visits")]
[Authorize]
public class FieldVisitsController(IFieldVisitService visits) : ControllerBase
{
    /// <summary>قائمة الزيارات الميدانية</summary>
    /// <remarks>شاشة الزيارات الميدانية مرتبة: بالطريق، قيد التنفيذ، المجدولة (حسب الوقت)، ثم المنتهية. تُنشأ الزيارة من البلاغ عبر POST /api/tickets/{id}/field-visits.<br/>الصلاحية: FieldVisits.View أو FieldVisits.Perform.</remarks>
    [HasPermission(P.FieldVisits.View, P.FieldVisits.Perform)]
    [HttpGet]
    public Task<IReadOnlyList<FieldVisitDto>> Get([FromQuery] FieldVisitQuery query, CancellationToken ct) =>
        visits.GetAsync(query, ct);

    /// <summary>تفاصيل زيارة ميدانية</summary>
    /// <remarks>يرجع بيانات زيارة واحدة.<br/>الصلاحية: FieldVisits.View أو FieldVisits.Perform.</remarks>
    [HasPermission(P.FieldVisits.View, P.FieldVisits.Perform)]
    [HttpGet("{id:guid}")]
    public Task<FieldVisitDto> GetById(Guid id, CancellationToken ct) => visits.GetByIdAsync(id, ct);

    /// <summary>إعادة جدولة زيارة</summary>
    /// <remarks>يغيّر موعد الزيارة الميدانية مع ذكر السبب.<br/>الصلاحية: FieldVisits.Perform أو FieldVisits.Schedule أو FieldVisits.Manage.</remarks>
    [HasPermission(P.FieldVisits.Perform, P.FieldVisits.Schedule, P.FieldVisits.Manage)]
    [HttpPost("{id:guid}/reschedule")]
    public Task<FieldVisitDto> Reschedule(Guid id, RescheduleFieldVisitRequest request, CancellationToken ct) =>
        visits.RescheduleAsync(id, request, ct);

    /// <summary>الفني بالطريق</summary>
    /// <remarks>يسجّل أن الفني الميداني انطلق للموقع (يُشعَر المستفيد).<br/>الصلاحية: FieldVisits.Perform أو FieldVisits.Schedule أو FieldVisits.Manage.</remarks>
    [HasPermission(P.FieldVisits.Perform, P.FieldVisits.Schedule, P.FieldVisits.Manage)]
    [HttpPost("{id:guid}/on-the-way")]
    public Task<FieldVisitDto> OnTheWay(Guid id, CancellationToken ct) => visits.MarkOnTheWayAsync(id, ct);

    /// <summary>بدء الزيارة</summary>
    /// <remarks>يسجّل وصول الفني وبدء العمل في الموقع.<br/>الصلاحية: FieldVisits.Perform أو FieldVisits.Schedule أو FieldVisits.Manage.</remarks>
    [HasPermission(P.FieldVisits.Perform, P.FieldVisits.Schedule, P.FieldVisits.Manage)]
    [HttpPost("{id:guid}/start")]
    public Task<FieldVisitDto> Start(Guid id, CancellationToken ct) => visits.StartAsync(id, ct);

    /// <summary>إنهاء وتوثيق الزيارة</summary>
    /// <remarks>يكتب تقرير الزيارة. إذا resolved=true البلاغ يتحول للمستفيد حتى يأكد الحل.<br/>الصلاحية: FieldVisits.Perform أو FieldVisits.Schedule أو FieldVisits.Manage.</remarks>
    [HasPermission(P.FieldVisits.Perform, P.FieldVisits.Schedule, P.FieldVisits.Manage)]
    [HttpPost("{id:guid}/complete")]
    public Task<FieldVisitDto> Complete(Guid id, CompleteFieldVisitRequest request, CancellationToken ct) =>
        visits.CompleteAsync(id, request, ct);

    /// <summary>إلغاء زيارة</summary>
    /// <remarks>يلغي الزيارة الميدانية مع ذكر السبب.<br/>الصلاحية: FieldVisits.Perform أو FieldVisits.Schedule أو FieldVisits.Manage.</remarks>
    [HasPermission(P.FieldVisits.Perform, P.FieldVisits.Schedule, P.FieldVisits.Manage)]
    [HttpPost("{id:guid}/cancel")]
    public Task<FieldVisitDto> Cancel(Guid id, CancelFieldVisitRequest request, CancellationToken ct) =>
        visits.CancelAsync(id, request, ct);
}

/// <summary>Reply / escalation / closure / problem-description templates.</summary>
[ApiController]
[Route("api/templates")]
[Authorize]
public class TemplatesController(ITemplateService templates) : ControllerBase
{
    /// <summary>قائمة القوالب</summary>
    /// <remarks>قوالب الرد / التصعيد / الإغلاق / وصف المشكلة. المتغيرات المدعومة: {ticket_number} {reason} {to} {minutes} {steps_tried} {resolution} {requester} {location} {description} {first_seen}. ممكن التصفية بالنوع type، و includeInactive يجيب المعطّلة أيضاً.<br/>الصلاحية: Tickets.Work أو Templates.Manage.</remarks>
    [HasPermission(P.Tickets.Work, P.Templates.Manage)]
    [HttpGet]
    public Task<IReadOnlyList<TemplateDto>> Get([FromQuery] TemplateType? type, [FromQuery] bool includeInactive, CancellationToken ct) =>
        templates.GetAsync(type, includeInactive, ct);

    /// <summary>إضافة قالب</summary>
    /// <remarks>ينشئ قالب نصي جديد.<br/>الصلاحية: Templates.Manage.</remarks>
    [HasPermission(P.Templates.Manage)]
    [HttpPost]
    public async Task<ActionResult<TemplateDto>> Create(SaveTemplateRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await templates.CreateAsync(request, ct));

    /// <summary>تعديل قالب</summary>
    /// <remarks>يعدّل نص القالب أو نوعه أو يفعّله / يعطّله.<br/>الصلاحية: Templates.Manage.</remarks>
    [HasPermission(P.Templates.Manage)]
    [HttpPut("{id:guid}")]
    public Task<TemplateDto> Update(Guid id, SaveTemplateRequest request, CancellationToken ct) =>
        templates.UpdateAsync(id, request, ct);
}
