using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;

namespace ServiceDesk.Api.Infrastructure;

/// <summary>Maps expected application errors to RFC 7807 ProblemDetails; everything else is a logged 500.</summary>
public class AppExceptionHandler(IProblemDetailsService problemDetails, ILogger<AppExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var (status, title, code) = exception switch
        {
            RequestValidationException => (StatusCodes.Status400BadRequest, exception.Message, "validation"),
            NotFoundException e => (StatusCodes.Status404NotFound, e.Message, e.Code),
            UnauthorizedException e => (StatusCodes.Status401Unauthorized, e.Message, e.Code),
            ForbiddenException e => (StatusCodes.Status403Forbidden, e.Message, e.Code),
            ConflictException e => (StatusCodes.Status409Conflict, e.Message, e.Code),
            BusinessRuleException e => (StatusCodes.Status422UnprocessableEntity, e.Message, e.Code),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict,
                "تم تعديل هذا السجل من مستخدم آخر. حدّث الصفحة وأعد المحاولة.", "concurrency"),
            // A unique index caught two concurrent requests doing the same thing (e.g. rating a ticket twice).
            DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } } => (StatusCodes.Status409Conflict,
                "تم تنفيذ هذا الإجراء مسبقاً.", "duplicate"),
            _ => (StatusCodes.Status500InternalServerError, "حدث خطأ غير متوقع.", "server_error"),
        };

        if (status == StatusCodes.Status500InternalServerError)
            logger.LogError(exception, "Unhandled exception for {Method} {Path}", context.Request.Method, context.Request.Path);

        var problem = exception is RequestValidationException v
            ? new ValidationProblemDetails(v.Errors) { Title = title }
            : new ProblemDetails { Title = title };
        problem.Status = status;
        problem.Extensions["code"] = code;

        context.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = problem,
            Exception = exception,
        });
    }
}
