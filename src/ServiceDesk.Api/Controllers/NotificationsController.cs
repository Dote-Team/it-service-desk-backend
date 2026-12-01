using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Notifications;

namespace ServiceDesk.Api.Controllers;

[ApiController]
[Route("api/notifications")]
[Authorize]
public class NotificationsController(INotificationService notifications) : ControllerBase
{
    /// <summary>إشعاراتي</summary>
    /// <remarks>إشعارات المستخدم الحالي مع تقسيم صفحات. unreadOnly=true يعرض غير المقروءة فقط، وtype (يتكرر) يحصرها بأنواع.<br/>الصلاحية: أي مستخدم مسجّل الدخول.</remarks>
    [HttpGet]
    public Task<PagedResult<NotificationDto>> Get([FromQuery] bool unreadOnly = false, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20, [FromQuery(Name = "type")] ServiceDesk.Domain.Enums.NotificationType[]? types = null,
        CancellationToken ct = default) =>
        notifications.GetMineAsync(unreadOnly, page, pageSize, ct, types);

    /// <summary>عدد الإشعارات غير المقروءة</summary>
    /// <remarks>الرقم اللي يظهر على أيقونة الجرس.<br/>الصلاحية: أي مستخدم مسجّل الدخول.</remarks>
    [HttpGet("unread-count")]
    public async Task<object> UnreadCount(CancellationToken ct) => new { count = await notifications.CountUnreadAsync(ct) };

    /// <summary>تعليم إشعار كمقروء</summary>
    /// <remarks>يعلّم إشعار واحد كمقروء.<br/>الصلاحية: أي مستخدم مسجّل الدخول.</remarks>
    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct)
    {
        await notifications.MarkReadAsync(id, ct);
        return NoContent();
    }

    /// <summary>إشعارات تنعرض على الشاشة (منبثقة)</summary>
    /// <remarks>الإشعارات اللي وصلت للمستخدم وما شافها بعد على الشاشة (غير مقروءة وغير معروضة)، الأحدث أولاً، بحد أقصى take (20) مع العدد الكلي total. الواجهة تعرضها كنوافذ منبثقة بعد تسجيل الدخول مباشرة. نفس القائمة تصل تلقائياً عبر SignalR بحدث notificationsPending عند الاتصال، والإشعار الجديد يصل فوراً بحدث notification. بعد العرض استدعِ popups/shown.<br/>الصلاحية: أي مستخدم مسجّل الدخول.</remarks>
    [HttpGet("popups")]
    public Task<NotificationPopups> Popups([FromQuery] int take = NotificationService.MaxPopups, CancellationToken ct = default) =>
        notifications.GetPopupsAsync(take, ct);

    /// <summary>تأكيد عرض الإشعارات على الشاشة</summary>
    /// <remarks>الواجهة ترسل معرّفات الإشعارات اللي عرضتها كنوافذ منبثقة حتى ما تنعرض مرة ثانية (تبقى بالجرس لحد ما تنقرأ). يغلقها أيضاً بباقي تبويبات وأجهزة نفس المستخدم عبر حدث notificationsShown. يرجع عدد اللي تعلّمت.<br/>الصلاحية: أي مستخدم مسجّل الدخول (إشعاراته فقط).</remarks>
    [HttpPost("popups/shown")]
    public async Task<object> PopupsShown(MarkShownRequest request, CancellationToken ct) =>
        new { marked = await notifications.MarkShownAsync(request, ct) };

    /// <summary>تعليم الكل كمقروء</summary>
    /// <remarks>يعلّم كل إشعارات المستخدم كمقروءة.<br/>الصلاحية: أي مستخدم مسجّل الدخول.</remarks>
    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        await notifications.MarkAllReadAsync(ct);
        return NoContent();
    }
}
