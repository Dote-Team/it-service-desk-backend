using FluentValidation;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Auth;

/// <param name="Login">Username or email.</param>
public record LoginRequest(string Login, string Password);

public record RefreshRequest(string RefreshToken);

/// <param name="OrganizationName">The applicant's organization as they type it; the approver matches it to a real one.</param>
/// <param name="OrganizationId">Older clients that still pick from the list send this instead of the name.</param>
public record RegisterExternalRequest(
    string FullName,
    string UserName,
    string Email,
    string PhoneNumber,
    string? OrganizationName,
    Guid? OrganizationId,
    string Password);

public record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public record AuthResponse(
    string AccessToken,
    DateTime AccessTokenExpiresAt,
    string RefreshToken,
    DateTime RefreshTokenExpiresAt,
    UserProfile User);

public record RoleInfo(string Code, string DisplayName, byte? TierLevel, int Rank = 0);

/// <summary>
/// What the signed-in user may do, for the front end to show or hide screens. The API enforces the same rules on
/// every request from the database, so this is a convenience, never a source of trust.
/// </summary>
public record AccessSummary(
    string? Role,
    string? RoleName,
    int Rank,
    bool IsSuperAdmin,
    DataScope DataScope,
    IReadOnlyCollection<string> Permissions,
    /// <summary>Requesters (normal users) only get the portal.</summary>
    bool PortalOnly);

public record NamedRef(Guid Id, string Name);

public record UserProfile(
    Guid Id,
    string UserName,
    string FullName,
    string? Email,
    string? PhoneNumber,
    UserStatus Status,
    IReadOnlyList<RoleInfo> Roles,
    NamedRef? Unit,
    NamedRef? Organization,
    string? Location)
{
    /// <summary>Filled for the signed-in user (login, refresh, /api/auth/me).</summary>
    public AccessSummary? Access { get; init; }
}

public class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Login).NotEmpty().WithMessage("أدخل اسم المستخدم أو البريد الإلكتروني.").MaximumLength(256);
        RuleFor(x => x.Password).NotEmpty().WithMessage("أدخل كلمة المرور.").MaximumLength(128);
    }
}

public class RefreshRequestValidator : AbstractValidator<RefreshRequest>
{
    public RefreshRequestValidator() => RuleFor(x => x.RefreshToken).NotEmpty().MaximumLength(200);
}

public class RegisterExternalRequestValidator : AbstractValidator<RegisterExternalRequest>
{
    public RegisterExternalRequestValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().WithMessage("الاسم مطلوب.").MaximumLength(150);
        RuleFor(x => x.UserName).NotEmpty().MaximumLength(64)
            .Matches("^[a-zA-Z0-9._-]+$").WithMessage("اسم المستخدم يقبل الأحرف الإنجليزية والأرقام و . _ - فقط.");
        RuleFor(x => x.Email).NotEmpty().EmailAddress().WithMessage("البريد الإلكتروني غير صحيح.").MaximumLength(256);
        RuleFor(x => x.PhoneNumber).NotEmpty().WithMessage("رقم التواصل مطلوب.").MaximumLength(30);
        RuleFor(x => x.OrganizationName).NotEmpty().When(x => x.OrganizationId is null).WithMessage("اكتب اسم الجهة.");
        RuleFor(x => x.OrganizationName).MaximumLength(150);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(128);
    }
}

public class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty();
        RuleFor(x => x.NewPassword).NotEmpty().MaximumLength(128)
            .NotEqual(x => x.CurrentPassword).WithMessage("كلمة المرور الجديدة يجب أن تختلف عن الحالية.");
    }
}
