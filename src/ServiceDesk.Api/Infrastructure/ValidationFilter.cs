using FluentValidation;
using Microsoft.AspNetCore.Mvc.Filters;
using ServiceDesk.Application.Common;

namespace ServiceDesk.Api.Infrastructure;

/// <summary>Runs the FluentValidation validator (if one exists) for every action argument.</summary>
public class ValidationFilter(IServiceProvider services) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        foreach (var argument in context.ActionArguments.Values)
        {
            if (argument is null) continue;

            var validatorType = typeof(IValidator<>).MakeGenericType(argument.GetType());
            if (services.GetService(validatorType) is not IValidator validator) continue;

            var result = await validator.ValidateAsync(
                new ValidationContext<object>(argument), context.HttpContext.RequestAborted);
            if (!result.IsValid)
            {
                var errors = result.Errors
                    .GroupBy(e => JsonName(e.PropertyName))
                    .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray());
                throw new RequestValidationException(errors);
            }
        }

        await next();
    }

    private static string JsonName(string property) =>
        string.IsNullOrEmpty(property) ? "general" : char.ToLowerInvariant(property[0]) + property[1..];
}
