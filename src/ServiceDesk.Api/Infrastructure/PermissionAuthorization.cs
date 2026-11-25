using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using ServiceDesk.Application.Common;

namespace ServiceDesk.Api.Infrastructure;

/// <summary>
/// Requires at least one of the given permissions, checked against the database (via <see cref="IAccessResolver"/>),
/// never against anything the client sends. The super admin passes every check.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class HasPermissionAttribute(params string[] permissions)
    : AuthorizeAttribute(PermissionPolicy.Prefix + string.Join(PermissionPolicy.Separator, permissions));

public static class PermissionPolicy
{
    public const string Prefix = "perm:";
    public const char Separator = '|';
}

public sealed class PermissionRequirement(IReadOnlyList<string> anyOf) : IAuthorizationRequirement
{
    public IReadOnlyList<string> AnyOf { get; } = anyOf;
}

/// <summary>Builds "perm:A|B" policies on demand; everything else goes to the default provider.</summary>
public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (!policyName.StartsWith(PermissionPolicy.Prefix, StringComparison.Ordinal))
            return await base.GetPolicyAsync(policyName);
        var codes = policyName[PermissionPolicy.Prefix.Length..].Split(PermissionPolicy.Separator, StringSplitOptions.RemoveEmptyEntries);
        return new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .AddRequirements(new PermissionRequirement(codes))
            .Build();
    }
}

public sealed class PermissionAuthorizationHandler(IHttpContextAccessor accessor, IAccessResolver resolver)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var http = accessor.HttpContext;
        var profile = http is null ? null : AccessProfileMiddleware.Get(http);
        if (profile is null && Guid.TryParse(context.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var userId))
            profile = await resolver.GetAsync(userId, http?.RequestAborted ?? default);
        if (profile is not null && requirement.AnyOf.Any(profile.Has))
            context.Succeed(requirement);
    }
}

/// <summary>Loads the caller's permissions once per request, right after authentication.</summary>
public sealed class AccessProfileMiddleware(RequestDelegate next)
{
    private static readonly object Key = new();

    public static AccessProfile? Get(HttpContext http) => http.Items.TryGetValue(Key, out var value) ? value as AccessProfile : null;

    public async Task InvokeAsync(HttpContext http, IAccessResolver resolver)
    {
        if (http.User.Identity?.IsAuthenticated == true
            && Guid.TryParse(http.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var userId))
        {
            var profile = await resolver.GetAsync(userId, http.RequestAborted);
            if (profile is not null) http.Items[Key] = profile;
        }
        await next(http);
    }
}
