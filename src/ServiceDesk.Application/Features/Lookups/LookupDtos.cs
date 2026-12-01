using FluentValidation;

namespace ServiceDesk.Application.Features.Lookups;

public record PriorityDto(Guid Id, string Code, string Name, byte Level, int FirstResponseMinutes, int ResolutionMinutes, bool NotifyManager);
public record UpdatePriorityRequest(string Name, int FirstResponseMinutes, int ResolutionMinutes, bool NotifyManager);

public record TicketStatusDto(Guid Id, string Code, string Name, string RequesterLabel, int SortOrder, bool PausesSla, bool IsClosed);
public record UpdateTicketStatusRequest(string Name, string RequesterLabel, int SortOrder);

public record CategoryDto(Guid Id, string Name, Guid? ParentId, Guid? DefaultPriorityId, Guid? DefaultUnitId, bool IsActive);
public record SaveCategoryRequest(string Name, Guid? ParentId, Guid? DefaultPriorityId, Guid? DefaultUnitId, bool IsActive = true);

public record UnitDto(Guid Id, string Name, Guid? ParentId, bool IsSpecialist, string? Location, bool IsActive);
public record SaveUnitRequest(string Name, Guid? ParentId, bool IsSpecialist, string? Location, bool IsActive = true);

public record OrganizationDto(Guid Id, string Name, string? ContactPhone, bool IsActive);
public record SaveOrganizationRequest(string Name, string? ContactPhone, bool IsActive = true);

public record EscalationReasonDto(Guid Id, string Name, bool IsActive);
public record SaveEscalationReasonRequest(string Name, bool IsActive = true);

public record RoleDto(Guid Id, string Code, string DisplayName, byte? TierLevel, int Rank, bool IsSystem, int UserCount = 0)
{
    public bool IsFixed => ServiceDesk.Domain.Constants.SystemRoles.IsFixed(Code);

    /// <summary>Held by one account at most (المدير العام).</summary>
    public bool IsSingle => ServiceDesk.Domain.Constants.SystemRoles.Single.Contains(Code);
}

public record ShiftDto(Guid Id, string Name, TimeOnly StartTime, TimeOnly EndTime, int SortOrder);

public record SystemSettingDto(string Key, string Value, string? Description, DateTime? UpdatedAt);
public record UpdateSystemSettingRequest(string Value);

public class UpdatePriorityRequestValidator : AbstractValidator<UpdatePriorityRequest>
{
    public UpdatePriorityRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(50);
        RuleFor(x => x.FirstResponseMinutes).GreaterThan(0);
        RuleFor(x => x.ResolutionMinutes).GreaterThanOrEqualTo(x => x.FirstResponseMinutes)
            .WithMessage("زمن الحل لا يكون أقل من زمن أول رد.");
    }
}

public class UpdateTicketStatusRequestValidator : AbstractValidator<UpdateTicketStatusRequest>
{
    public UpdateTicketStatusRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.RequesterLabel).NotEmpty().MaximumLength(100);
    }
}

public class SaveCategoryRequestValidator : AbstractValidator<SaveCategoryRequest>
{
    public SaveCategoryRequestValidator() => RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
}

public class SaveUnitRequestValidator : AbstractValidator<SaveUnitRequest>
{
    public SaveUnitRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Location).MaximumLength(200);
    }
}

public class SaveOrganizationRequestValidator : AbstractValidator<SaveOrganizationRequest>
{
    public SaveOrganizationRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.ContactPhone).MaximumLength(30);
    }
}

public class SaveEscalationReasonRequestValidator : AbstractValidator<SaveEscalationReasonRequest>
{
    public SaveEscalationReasonRequestValidator() => RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
}

public class UpdateSystemSettingRequestValidator : AbstractValidator<UpdateSystemSettingRequest>
{
    public UpdateSystemSettingRequestValidator() => RuleFor(x => x.Value).NotEmpty().MaximumLength(500);
}
