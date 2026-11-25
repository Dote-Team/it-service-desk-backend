using System.IdentityModel.Tokens.Jwt;
using ServiceDesk.Application.Common;

namespace ServiceDesk.Api.Infrastructure;

public class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private HttpContext? Context => accessor.HttpContext;

    public Guid? UserId =>
        Guid.TryParse(Context?.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var id) ? id : null;

    public bool IsAuthenticated => Context?.User.Identity?.IsAuthenticated == true;

    public string? IpAddress => Context?.Connection.RemoteIpAddress?.ToString();

    public AccessProfile? Access => Context is { } http ? AccessProfileMiddleware.Get(http) : null;
}
