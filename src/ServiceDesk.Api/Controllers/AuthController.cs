using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Auth;

namespace ServiceDesk.Api.Controllers;

[ApiController]
[Route("api/auth")]
[Produces("application/json")]
public class AuthController(IAuthService auth, ICurrentUser currentUser) : ControllerBase
{
    /// <summary>تسجيل الدخول</summary>
    /// <remarks>يسجّل دخول المستخدم باسم المستخدم أو البريد مع كلمة المرور، ويرجع Access Token و Refresh Token مع بيانات المستخدم. محمي بحدّ لعدد المحاولات.<br/>الصلاحية: بدون تسجيل دخول.</remarks>
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public Task<AuthResponse> Login(LoginRequest request, CancellationToken ct) => auth.LoginAsync(request, ct);

    /// <summary>تجديد التوكن</summary>
    /// <remarks>يستبدل Refresh Token صالح بـ Access Token و Refresh Token جديدين (التوكن القديم يُلغى - Rotation).<br/>الصلاحية: بدون تسجيل دخول.</remarks>
    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public Task<AuthResponse> Refresh(RefreshRequest request, CancellationToken ct) => auth.RefreshAsync(request, ct);

    /// <summary>تسجيل الخروج من هذا الجهاز</summary>
    /// <remarks>يلغي الـ Refresh Token المرسَل فقط، فيخرج المستخدم من الجهاز الحالي.<br/>الصلاحية: بدون تسجيل دخول.</remarks>
    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout(RefreshRequest request, CancellationToken ct)
    {
        await auth.LogoutAsync(request, ct);
        return NoContent();
    }

    /// <summary>تسجيل الخروج من كل الأجهزة</summary>
    /// <remarks>يلغي كل جلسات المستخدم الحالي على جميع الأجهزة.<br/>الصلاحية: أي مستخدم مسجّل الدخول.</remarks>
    [HttpPost("logout-all")]
    [Authorize]
    public async Task<IActionResult> LogoutAll(CancellationToken ct)
    {
        await auth.LogoutEverywhereAsync(ct);
        return NoContent();
    }

    /// <summary>تسجيل مستفيد خارجي جديد</summary>
    /// <remarks>تسجيل ذاتي للمستفيدين الخارجيين. الحساب يبقى بحالة (بانتظار الاعتماد) لحد ما يعتمده مدير المركز من شاشة اعتماد المستفيدين.<br/>الصلاحية: بدون تسجيل دخول.</remarks>
    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<ActionResult<UserProfile>> Register(RegisterExternalRequest request, CancellationToken ct)
    {
        var profile = await auth.RegisterExternalAsync(request, ct);
        return StatusCode(StatusCodes.Status201Created, profile);
    }

    /// <summary>بيانات المستخدم الحالي</summary>
    /// <remarks>يرجع الملف الشخصي للمستخدم صاحب التوكن (الاسم، الدور، الوحدة، الصلاحيات...).<br/>الصلاحية: أي مستخدم مسجّل الدخول.</remarks>
    [HttpGet("me")]
    [Authorize]
    public Task<UserProfile> Me(CancellationToken ct) => auth.GetProfileAsync(currentUser.RequireUserId(), ct);

    /// <summary>تغيير كلمة المرور</summary>
    /// <remarks>المستخدم يغيّر كلمة مروره بإدخال الحالية والجديدة.<br/>الصلاحية: أي مستخدم مسجّل الدخول.</remarks>
    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
    {
        await auth.ChangePasswordAsync(request, ct);
        return NoContent();
    }
}

public static class RateLimitPolicies
{
    public const string Auth = "auth";

    /// <summary>Endpoints that create tickets, notes, replies or attachments.</summary>
    public const string Submissions = "submissions";
}
