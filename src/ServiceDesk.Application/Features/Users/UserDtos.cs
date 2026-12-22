using FluentValidation;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Users;

public record RegistrationItem(
    Guid Id,
    string FullName,
    string UserName,
    string? Email,
    string? PhoneNumber,
    string? OrganizationName,
    UserStatus Status,
    DateTime RequestedAt,
    DateTime? ApprovedAt,
    string? ApprovedByName,
    string? RejectionReason,
    Guid? OrganizationId = null,
    /// <summary>The organization as the applicant typed it, until the request is approved.</summary>
    string? RequestedOrganization = null);

/// <param name="OrganizationId">The beneficiary's organization; required when the applicant only typed a name.</param>
public record ApproveRegistrationRequest(Guid? OrganizationId);

public record RejectRegistrationRequest(string? Reason);

public record UserListItem(
    Guid Id,
    string UserName,
    string FullName,
    string? Email,
    UserStatus Status,
    IReadOnlyList<string> Roles,
    string? UnitName,
    string? OrganizationName,
    DateTime? LastLoginAt,
    bool IsLockedOut,
    string? RoleName = null,
    Guid? UnitId = null,
    bool IsProtected = false);

public class UserQuery
{
    public string? Search { get; set; }
    public string? Role { get; set; }
    public UserStatus? Status { get; set; }
    public Guid? UnitId { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public record CreateUserRequest(
    string UserName,
    string Email,
    string FullName,
    string? PhoneNumber,
    string Password,
    string Role,
    Guid? UnitId,
    Guid? OrganizationId,
    string? Location);

public record UpdateUserRequest(
    string Email,
    string FullName,
    string? PhoneNumber,
    string Role,
    Guid? UnitId,
    Guid? OrganizationId,
    string? Location,
    UserStatus Status);

public record ResetPasswordRequest(string NewPassword);

public class CreateUserRequestValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserRequestValidator()
    {
        RuleFor(x => x.UserName).NotEmpty().MaximumLength(64)
            .Matches("^[a-zA-Z0-9._-]+$").WithMessage("اسم المستخدم يقبل الأحرف الإنجليزية والأرقام و . _ - فقط.");
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(150);
        RuleFor(x => x.PhoneNumber).MaximumLength(30);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Role).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Location).MaximumLength(200);
    }
}

public class UpdateUserRequestValidator : AbstractValidator<UpdateUserRequest>
{
    public UpdateUserRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(150);
        RuleFor(x => x.PhoneNumber).MaximumLength(30);
        RuleFor(x => x.Role).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Location).MaximumLength(200);
        RuleFor(x => x.Status).IsInEnum();
    }
}

public class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator() => RuleFor(x => x.NewPassword).NotEmpty().MaximumLength(128);
}

public class RejectRegistrationRequestValidator : AbstractValidator<RejectRegistrationRequest>
{
    public RejectRegistrationRequestValidator() => RuleFor(x => x.Reason).MaximumLength(500);
}
