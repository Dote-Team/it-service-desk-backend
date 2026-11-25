using System.Linq.Expressions;
using Microsoft.AspNetCore.Identity;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Entities;

namespace ServiceDesk.Application.Features.Auth;

public static class UserProjections
{
    public static readonly Expression<Func<AppUser, UserProfile>> Profile = u => new UserProfile(
        u.Id,
        u.UserName!,
        u.FullName,
        u.Email,
        u.PhoneNumber,
        u.Status,
        u.UserRoles.Select(ur => new RoleInfo(ur.Role.Name!, ur.Role.DisplayName, ur.Role.TierLevel, ur.Role.Rank)).ToList(),
        u.Unit == null ? null : new NamedRef(u.Unit.Id, u.Unit.Name),
        u.Organization == null ? null : new NamedRef(u.Organization.Id, u.Organization.Name),
        u.Location);
}

public static class IdentityResultExtensions
{
    /// <summary>Turns Identity errors (password rules, duplicate user...) into a 400 with field errors.</summary>
    public static void ThrowIfFailed(this IdentityResult result)
    {
        if (result.Succeeded) return;

        var errors = result.Errors
            .GroupBy(e => FieldFor(e.Code))
            .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray());
        throw new RequestValidationException(errors);
    }

    private static string FieldFor(string code) => code switch
    {
        _ when code.StartsWith("Password", StringComparison.Ordinal) => "password",
        "DuplicateUserName" or "InvalidUserName" => "userName",
        "DuplicateEmail" or "InvalidEmail" => "email",
        "DuplicateRoleName" or "InvalidRoleName" or "UserAlreadyInRole" or "UserNotInRole" => "role",
        _ => "general",
    };
}
