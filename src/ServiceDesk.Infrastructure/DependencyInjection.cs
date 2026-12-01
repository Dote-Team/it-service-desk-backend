using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Ai;
using ServiceDesk.Infrastructure.Ai;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Infrastructure.Identity;
using ServiceDesk.Infrastructure.Jobs;
using ServiceDesk.Application.Features.Reports;
using ServiceDesk.Infrastructure.Persistence;
using ServiceDesk.Infrastructure.Reports;
using ServiceDesk.Infrastructure.Storage;

namespace ServiceDesk.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        // Configuration is read lazily (at resolve time) so hosts and tests can override it.
        services.AddDbContext<AppDbContext>((sp, o) =>
        {
            var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString("Default")
                ?? throw new InvalidOperationException("Connection string 'Default' is not configured.");
            o.UseSqlServer(connectionString, sql => sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
             .UseSnakeCaseNamingConvention();
        });
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddIdentityCore<AppUser>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.Password.RequiredLength = 8;
                o.Password.RequireDigit = true;
                o.Password.RequireLowercase = true;
                o.Password.RequireUppercase = true;
                o.Password.RequireNonAlphanumeric = false;
                // No account lockout (owner's decision): wrong passwords never lock an account.
                o.Lockout.AllowedForNewUsers = false;
            })
            .AddRoles<AppRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders()
            .AddErrorDescriber<ArabicIdentityErrorDescriber>();

        services.AddOptions<JwtOptions>().BindConfiguration(JwtOptions.Section).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<SeedOptions>().BindConfiguration(SeedOptions.Section);
        services.AddSingleton<ITokenService, TokenService>();
        services.AddScoped<SessionValidator>();
        services.AddScoped<ISessionCache>(sp => sp.GetRequiredService<SessionValidator>());
        services.AddScoped<DbSeeder>();
        services.AddScoped<ITicketNumberGenerator, TicketNumberGenerator>();
        services.AddOptions<FileStorageOptions>().BindConfiguration(FileStorageOptions.Section);
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        // Replaced by the API host with the SignalR publisher.
        services.TryAddSingleton<IRealtimePublisher, NullRealtimePublisher>();
        services.AddOptions<ReportOptions>().BindConfiguration(ReportOptions.Section);
        services.AddOptions<BackupOptions>().BindConfiguration(BackupOptions.Section);
        services.AddScoped<DatabaseBackupJob>();
        services.AddSingleton<QuestPdfReportRenderer>();
        services.AddSingleton<IReportRenderer>(sp => sp.GetRequiredService<QuestPdfReportRenderer>());
        services.AddSingleton<ITextEmbedder>(TextEmbedderFactory.Create);
        services.AddSingleton<ITextReranker>(TextRerankerFactory.Create);
        services.AddHostedService<AiWarmup>();
        services.AddHostedService<TicketAnalysisWorker>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((o, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                o.MapInboundClaims = false;
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = jwt.GetSecurityKey(),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = "sub",
                    RoleClaimType = System.Security.Claims.ClaimTypes.Role,
                };

                o.Events = new JwtBearerEvents
                {
                    // SignalR sends the token in the query string for WebSockets.
                    OnMessageReceived = ctx =>
                    {
                        var token = ctx.Request.Query["access_token"];
                        if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                            ctx.Token = token;
                        return Task.CompletedTask;
                    },
                    // A valid signature is not enough: the account must still be active with the same security stamp.
                    OnTokenValidated = async ctx =>
                    {
                        var sessions = ctx.HttpContext.RequestServices.GetRequiredService<SessionValidator>();
                        if (!await sessions.IsCurrentAsync(ctx.Principal!, ctx.HttpContext.RequestAborted))
                            ctx.Fail("The session was revoked.");
                    },
                };
            });

        return services;
    }
}
