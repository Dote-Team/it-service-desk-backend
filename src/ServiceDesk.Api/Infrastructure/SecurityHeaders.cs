namespace ServiceDesk.Api.Infrastructure;

/// <summary>
/// Response headers for a JSON API: nothing may frame, sniff or script it.
/// The interactive docs and the Hangfire dashboard (development only) need a looser policy to load their UI.
/// </summary>
public class SecurityHeadersMiddleware(RequestDelegate next)
{
    private const string ApiPolicy = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";

    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";

            // ProblemDetails are written without a charset; clients that default to Latin-1 garble the Arabic titles.
            if (string.Equals(context.Response.ContentType, "application/problem+json", StringComparison.OrdinalIgnoreCase))
                context.Response.ContentType = "application/problem+json; charset=utf-8";

            var path = context.Request.Path;
            if (!path.StartsWithSegments("/scalar") && !path.StartsWithSegments("/swagger")
                && !path.StartsWithSegments("/hangfire") && !path.StartsWithSegments("/openapi"))
                headers.ContentSecurityPolicy = ApiPolicy;
            return Task.CompletedTask;
        });
        return next(context);
    }
}

/// <summary>Refuses to start a non-development host with development secrets or missing configuration.</summary>
public static class ProductionGuard
{
    public static void Validate(IConfiguration config, IHostEnvironment env)
    {
        if (env.IsDevelopment() || env.IsEnvironment("Testing")) return;

        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(config.GetConnectionString("Default")))
            problems.Add("ConnectionStrings:Default is empty.");

        var key = config["Jwt:SigningKey"] ?? "";
        if (key.Length < 32 || key.Contains("dev-only", StringComparison.OrdinalIgnoreCase) || key.Contains("change-me", StringComparison.OrdinalIgnoreCase))
            problems.Add("Jwt:SigningKey must be a random secret of at least 32 characters (set it via environment variable Jwt__SigningKey).");

        // Staging is the shared test site for the front-end team: sample lookups and a developer's
        // localhost origin are allowed there, never in production. Secrets are checked the same way.
        var staging = env.IsStaging();

        if (!staging && config.GetValue<bool>("Seed:SampleData"))
            problems.Add("Seed:SampleData must be false outside development.");

        // The first administrator's password must not be the published development one.
        if (string.Equals(config["Seed:AdminPassword"], "Admin@12345", StringComparison.Ordinal))
            problems.Add("Seed:AdminPassword is the development password; set a strong one (environment variable Seed__AdminPassword).");
        if (string.Equals(config["Seed:GeneralManagerPassword"], "Gm@12345", StringComparison.Ordinal))
            problems.Add("Seed:GeneralManagerPassword is the development password; set a strong one (environment variable Seed__GeneralManagerPassword).");

        if (!staging && (config.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? []).Any(o => o.Contains("localhost", StringComparison.OrdinalIgnoreCase)))
            problems.Add("Cors:AllowedOrigins contains localhost.");

        if (problems.Count > 0)
            throw new InvalidOperationException("Refusing to start with an unsafe production configuration:\n - " + string.Join("\n - ", problems));
    }
}
