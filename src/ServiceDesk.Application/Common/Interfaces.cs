using Microsoft.EntityFrameworkCore;
using ServiceDesk.Domain.Entities;

namespace ServiceDesk.Application.Common;

public interface IAppDbContext
{
    DbSet<AppUser> Users { get; }
    DbSet<AppRole> Roles { get; }
    DbSet<AppUserRole> UserRoles { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<Permission> Permissions { get; }
    DbSet<RolePermission> RolePermissions { get; }
    DbSet<UserPermission> UserPermissions { get; }
    DbSet<ShiftSupervisor> ShiftSupervisors { get; }

    DbSet<Organization> Organizations { get; }
    DbSet<Unit> Units { get; }
    DbSet<Priority> Priorities { get; }
    DbSet<Category> Categories { get; }
    DbSet<CommonIssue> CommonIssues { get; }
    DbSet<PickupViolation> PickupViolations { get; }
    DbSet<SlaExtension> SlaExtensions { get; }
    DbSet<ActivityLog> ActivityLogs { get; }
    DbSet<TicketStatus> TicketStatuses { get; }
    DbSet<EscalationReason> EscalationReasons { get; }
    DbSet<SystemSetting> SystemSettings { get; }

    DbSet<Ticket> Tickets { get; }
    DbSet<TicketUpdate> TicketUpdates { get; }
    DbSet<TicketAttachment> TicketAttachments { get; }
    DbSet<Escalation> Escalations { get; }
    DbSet<FieldVisit> FieldVisits { get; }
    DbSet<SlaEvent> SlaEvents { get; }
    DbSet<TicketRating> TicketRatings { get; }
    DbSet<Template> Templates { get; }

    DbSet<Notification> Notifications { get; }
    DbSet<KbArticle> KbArticles { get; }
    DbSet<KbArticleVote> KbArticleVotes { get; }
    DbSet<KbSolution> KbSolutions { get; }
    DbSet<KbSolutionVote> KbSolutionVotes { get; }
    DbSet<KbComment> KbComments { get; }
    DbSet<AiSuggestion> AiSuggestions { get; }
    DbSet<Shift> Shifts { get; }
    DbSet<ShiftAssignment> ShiftAssignments { get; }
    DbSet<ShiftHandover> ShiftHandovers { get; }
    DbSet<HandoverItem> HandoverItems { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<TextEmbedding> TextEmbeddings { get; }

    Task<int> SaveChangesAsync(CancellationToken ct = default);

    /// <summary>Drops every tracked change (used to rerun a command after a concurrency conflict).</summary>
    void DiscardChanges();

    /// <summary>Runs several saves (e.g. Identity's own saves plus ours) as one transaction; joins an open one.</summary>
    Task<T> InTransactionAsync<T>(Func<Task<T>> work, CancellationToken ct);
}

public interface ICurrentUser
{
    Guid? UserId { get; }
    bool IsAuthenticated { get; }
    string? IpAddress { get; }

    /// <summary>The caller's permissions and data scope, loaded from the database for this request
    /// (null when anonymous or outside a request).</summary>
    AccessProfile? Access { get; }

    bool Has(string permission) => Access?.Has(permission) == true;

    /// <summary>Throws <see cref="ForbiddenException"/> unless the caller holds the permission.</summary>
    void Require(string permission)
    {
        if (!Has(permission)) throw new ForbiddenException("لا تملك صلاحية تنفيذ هذا الإجراء.", "permission_required");
    }

    /// <summary>UserId or throws <see cref="UnauthorizedException"/>.</summary>
    Guid RequireUserId() =>
        UserId ?? throw new UnauthorizedException("يجب تسجيل الدخول.");
}

public record AccessToken(string Token, DateTime ExpiresAt);

public interface ITokenService
{
    /// <summary>The token identifies the user only: roles and permissions are always read from the database.</summary>
    AccessToken CreateAccessToken(AppUser user);

    /// <summary>Cryptographically random opaque token (returned to the client once).</summary>
    string GenerateRefreshToken();

    /// <summary>Hash stored in the database (the raw token is never stored).</summary>
    string HashRefreshToken(string token);

    TimeSpan RefreshTokenLifetime { get; }
}

/// <summary>Access tokens are re-checked against the account (status + security stamp) through a short cache.</summary>
public interface ISessionCache
{
    /// <summary>Drops the cached state so a just-revoked session is refused on its very next request.</summary>
    void Forget(Guid userId);
}
