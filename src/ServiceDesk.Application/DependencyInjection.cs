using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Access;
using ServiceDesk.Application.Features.Ai;
using ServiceDesk.Application.Features.Attachments;
using ServiceDesk.Application.Features.Auth;
using ServiceDesk.Application.Features.Escalations;
using ServiceDesk.Application.Features.FieldVisits;
using ServiceDesk.Application.Features.Handovers;
using ServiceDesk.Application.Features.Knowledge;
using ServiceDesk.Application.Features.Ratings;
using ServiceDesk.Application.Features.Reports;
using ServiceDesk.Application.Features.Audit;
using ServiceDesk.Application.Features.Maintenance;
using ServiceDesk.Application.Features.Shifts;
using ServiceDesk.Application.Features.Templates;
using ServiceDesk.Application.Features.Lookups;
using ServiceDesk.Application.Features.Notifications;
using ServiceDesk.Application.Features.Sla;
using ServiceDesk.Application.Features.Tickets;
using ServiceDesk.Application.Features.Users;

namespace ServiceDesk.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<AttachmentOptions>().BindConfiguration(AttachmentOptions.Section);

        services.AddScoped<ISettingsProvider, SettingsProvider>();
        services.AddScoped<INotifier, Notifier>();
        services.AddScoped<ISecurityEvents, SecurityEvents>();

        services.AddSingleton<AccessCacheGeneration>();
        services.AddScoped<IAccessResolver, AccessResolver>();
        services.AddScoped<IDataScope, DataScopeFilter>();
        services.AddScoped<IHiddenAccounts, HiddenAccounts>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IUserAdminService, UserAdminService>();
        services.AddScoped<IAccessAdminService, AccessAdminService>();
        services.AddScoped<IUserDirectoryService, UserDirectoryService>();
        services.AddScoped<ICommonIssueService, CommonIssueService>();
        services.AddScoped<ServiceDesk.Application.Features.Violations.ITicketIntake, ServiceDesk.Application.Features.Violations.TicketIntake>();
        services.AddScoped<ServiceDesk.Application.Features.Violations.IPickupViolationMonitor, ServiceDesk.Application.Features.Violations.PickupViolationMonitor>();
        services.AddScoped<ServiceDesk.Application.Features.Violations.IPickupViolationService, ServiceDesk.Application.Features.Violations.PickupViolationService>();
        services.AddScoped<ServiceDesk.Application.Features.SlaExtensions.ISlaExtensionService, ServiceDesk.Application.Features.SlaExtensions.SlaExtensionService>();
        services.AddScoped<ServiceDesk.Application.Features.Audit.IActivityLogService, ServiceDesk.Application.Features.Audit.ActivityLogService>();
        services.AddScoped<ILookupService, LookupService>();
        services.AddScoped<TicketWorkbench>();
        services.AddScoped<ITicketCommandService, TicketCommandService>();
        services.AddScoped<ITicketQueryService, TicketQueryService>();
        services.AddScoped<IAttachmentService, AttachmentService>();
        services.AddScoped<IEscalationService, EscalationService>();
        services.AddScoped<IFieldVisitService, FieldVisitService>();
        services.AddScoped<ITemplateService, TemplateService>();
        services.AddScoped<IShiftService, ShiftService>();
        services.AddScoped<IHandoverService, HandoverService>();
        services.AddScoped<IKnowledgeService, KnowledgeService>();
        services.AddScoped<IKbDiscussionService, KbDiscussionService>();
        services.AddScoped<KbStats>();
        services.AddScoped<IRatingService, RatingService>();
        services.AddMemoryCache();
        services.AddScoped<IKpiCalculator, KpiCalculator>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<IMaintenanceJob, MaintenanceJob>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<ISlaMonitor, SlaMonitor>();
        services.AddScoped<IAutoCloseJob, AutoCloseJob>();

        // Smart features (proposal slide 10). The embedder (local model or statistical fallback) comes from Infrastructure.
        services.AddOptions<AiOptions>().BindConfiguration(AiOptions.Section);
        services.AddSingleton<EmbeddingIndexState>();
        services.AddSingleton<TicketAnalysisQueue>();
        services.AddScoped<EmbeddingStore>();
        services.AddScoped<ITicketAssistant, TicketAssistant>();
        services.AddScoped<IKnowledgeAssistant, KnowledgeAssistant>();
        services.AddScoped<IEmbeddingIndexer, EmbeddingIndexer>();
        return services;
    }
}
