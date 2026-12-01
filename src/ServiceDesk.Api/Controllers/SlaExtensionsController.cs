using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ServiceDesk.Api.Infrastructure;
using ServiceDesk.Application.Features.SlaExtensions;
using P = ServiceDesk.Domain.Constants.Permissions;

namespace ServiceDesk.Api.Controllers;

/// <summary>"تمديدات وقت الحل": who extended a ticket's resolution time, by how much, and why.</summary>
[ApiController]
[Route("api/sla-extensions")]
[Authorize]
public class SlaExtensionsController(ISlaExtensionService extensions) : ControllerBase
{
    /// <summary>تمديدات وقت الحل</summary>
    /// <remarks>كل تمديد: التذكرة، الفني ووردية التمديد، الوقت المستغرق قبل التمديد، مدة التمديد وسببه، وهل كانت متأخرة،
    /// ونتيجتها (مفتوحة / حُلّت ضمن الوقت الممدد / متأخرة). تصفية بالفترة from/to والفني userId. مسؤول الوحدة يرى وحدته.
    /// <br/>الصلاحية: SlaExtensions.View.</remarks>
    [HasPermission(P.SlaExtensions.View)]
    [HttpGet]
    public Task<IReadOnlyList<SlaExtensionDto>> List([FromQuery] SlaExtensionQuery query, CancellationToken ct) =>
        extensions.ListAsync(query, ct);

    /// <summary>عدد التمديدات ومجموع دقائقها لكل فني</summary>
    /// <remarks>الصلاحية: SlaExtensions.View.</remarks>
    [HasPermission(P.SlaExtensions.View)]
    [HttpGet("summary")]
    public Task<IReadOnlyList<SlaExtensionSummaryItem>> Summary([FromQuery] SlaExtensionQuery query, CancellationToken ct) =>
        extensions.SummaryAsync(query, ct);
}
