namespace ServiceDesk.Application.Common;

/// <summary>Base for expected errors; mapped to ProblemDetails by the API.</summary>
public abstract class AppException(string message, string? code = null) : Exception(message)
{
    /// <summary>Machine-readable code the frontend can switch on (e.g. "account_pending").</summary>
    public string? Code { get; } = code;
}

public sealed class NotFoundException(string entity, object key)
    : AppException($"{entity} ({key}) غير موجود.", "not_found");

/// <summary>Invalid credentials or token (401).</summary>
public sealed class UnauthorizedException(string message, string code = "unauthorized")
    : AppException(message, code);

/// <summary>Authenticated but not allowed (403).</summary>
public sealed class ForbiddenException(string message, string code = "forbidden")
    : AppException(message, code);

/// <summary>State conflict or concurrent modification (409).</summary>
public sealed class ConflictException(string message, string code = "conflict")
    : AppException(message, code);

/// <summary>A business rule rejected the request (422).</summary>
public sealed class BusinessRuleException(string message, string code = "business_rule")
    : AppException(message, code);

/// <summary>Field-level validation errors (400), e.g. from Identity password rules.</summary>
public sealed class RequestValidationException(IDictionary<string, string[]> errors)
    : AppException("البيانات المدخلة غير صحيحة.", "validation")
{
    public IDictionary<string, string[]> Errors { get; } = errors;

    public static RequestValidationException For(string field, params string[] messages) =>
        new(new Dictionary<string, string[]> { [field] = messages });
}
