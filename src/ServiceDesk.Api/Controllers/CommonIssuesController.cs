using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ServiceDesk.Api.Infrastructure;
using ServiceDesk.Application.Features.Lookups;
using P = ServiceDesk.Domain.Constants.Permissions;

namespace ServiceDesk.Api.Controllers;

/// <summary>"المشاكل الشائعة": frequent problems with their tested solution, picked when opening a ticket.</summary>
[ApiController]
[Route("api/common-issues")]
[Authorize]
public class CommonIssuesController(ICommonIssueService issues) : ControllerBase
{
    /// <summary>قائمة المشاكل الشائعة</summary>
    /// <remarks>المشاكل الشائعة المفعّلة مع بحث بالكلمات (search) وتصفية بالمجموعة (group). يختار منها المستفيد عند فتح البلاغ.
    /// الحل والتحقق يظهران لفريق الدعم فقط؛ المستفيد يرى العنوان والمجموعة.<br/>الصلاحية: أي مستخدم مسجّل الدخول.</remarks>
    [HttpGet]
    public Task<IReadOnlyList<CommonIssueDto>> List([FromQuery] CommonIssueQuery query, CancellationToken ct) =>
        issues.ListAsync(query, ct);

    /// <summary>مشكلة شائعة</summary>
    /// <remarks>الصلاحية: أي مستخدم مسجّل الدخول (الحل لفريق الدعم فقط).</remarks>
    [HttpGet("{id:guid}")]
    public Task<CommonIssueDto> Get(Guid id, CancellationToken ct) => issues.GetAsync(id, ct);

    /// <summary>إضافة مشكلة شائعة</summary>
    /// <remarks>الصلاحية: CommonIssues.Manage.</remarks>
    [HasPermission(P.Lookups.CommonIssues)]
    [HttpPost]
    public async Task<ActionResult<CommonIssueDto>> Create(SaveCommonIssueRequest request, CancellationToken ct)
    {
        var created = await issues.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    /// <summary>تعديل مشكلة شائعة</summary>
    /// <remarks>يعدّل العنوان والحل والتحقق والمجموعة والتصنيف، أو يفعّلها / يوقفها.<br/>الصلاحية: CommonIssues.Manage.</remarks>
    [HasPermission(P.Lookups.CommonIssues)]
    [HttpPut("{id:guid}")]
    public Task<CommonIssueDto> Update(Guid id, SaveCommonIssueRequest request, CancellationToken ct) =>
        issues.UpdateAsync(id, request, ct);
}
