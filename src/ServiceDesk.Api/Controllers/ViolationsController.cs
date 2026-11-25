using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ServiceDesk.Api.Infrastructure;
using ServiceDesk.Application.Features.Violations;
using P = ServiceDesk.Domain.Constants.Permissions;

namespace ServiceDesk.Api.Controllers;

/// <summary>"مخالفات الاستلام": who was free on the shift and did not take a new ticket in time.</summary>
[ApiController]
[Route("api/violations")]
[Authorize]
public class ViolationsController(IPickupViolationService violations) : ControllerBase
{
    /// <summary>مخالفات الاستلام</summary>
    /// <remarks>كل مخالفة: الموظف الذي كان في الوردية دون أي تذكرة عند وصول التذكرة الجديدة، ولم يستلمها أحد خلال المهلة
    /// (الإعداد Violations.PickupMinutes، 15 دقيقة). تصفية بالفترة from/to والموظف userId. مسؤول الوحدة يرى وحدته فقط.<br/>الصلاحية: Violations.View.</remarks>
    [HasPermission(P.Violations.View)]
    [HttpGet]
    public Task<IReadOnlyList<PickupViolationDto>> List([FromQuery] PickupViolationQuery query, CancellationToken ct) =>
        violations.ListAsync(query, ct);

    /// <summary>عدد المخالفات لكل موظف</summary>
    /// <remarks>الصلاحية: Violations.View.</remarks>
    [HasPermission(P.Violations.View)]
    [HttpGet("summary")]
    public Task<IReadOnlyList<ViolationSummaryItem>> Summary([FromQuery] PickupViolationQuery query, CancellationToken ct) =>
        violations.SummaryAsync(query, ct);
}
