using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServiceDesk.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Customizable RBAC: permission catalog, role and per-user permissions, data scope, protected super admin,
    /// shift supervisors. Data: the eight fixed roles become the four-level structure without losing any user,
    /// ticket or relation —
    /// <list type="bullet">
    /// <item>renamed in place (same ids, so user_roles and history stay): Admin → SuperAdmin, Manager → CenterManager,
    /// Requester → NormalUser, Tier3 → SystemsSpecialist, FieldTech → FieldTechnician;</item>
    /// <item>ExternalRequester → NormalUser (user_type keeps them External);</item>
    /// <item>Supervisor → SystemsSpecialist plus user-level grants of what supervisors could do (supervising a shift is
    /// now an assignment); QualityCoordinator → NormalUser plus grants for reports, ratings and the ticket board;</item>
    /// <item>one protected super admin (the "admin" account, else the oldest); other admins → CenterManager;</item>
    /// <item>one role per user (the highest kept); users without a role → NormalUser; external users → NormalUser.</item>
    /// </list>
    /// Every user whose access had to be decided is listed in audit_logs (entity "RoleMigration", action "NeedsReview").
    /// Default role permissions are given by the seeder on the next start (once per role).
    /// </summary>
    public partial class RbacPermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "data_scope_override",
                table: "users",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_protected",
                table: "users",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "default_data_scope",
                table: "roles",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Own");

            migrationBuilder.AddColumn<string>(
                name: "description",
                table: "roles",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_system",
                table: "roles",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "permissions_seeded_at",
                table: "roles",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "rank",
                table: "roles",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "permissions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    code = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    module = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    is_active = table.Column<bool>(type: "bit", nullable: false),
                    is_sensitive = table.Column<bool>(type: "bit", nullable: false),
                    sort_order = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_permissions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "shift_supervisors",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    shift_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    work_date = table.Column<DateOnly>(type: "date", nullable: false),
                    user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    assigned_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    assigned_at = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ended_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ended_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shift_supervisors", x => x.id);
                    table.ForeignKey(
                        name: "fk_shift_supervisors_shifts_shift_id",
                        column: x => x.shift_id,
                        principalTable: "shifts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shift_supervisors_users_assigned_by_id",
                        column: x => x.assigned_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shift_supervisors_users_ended_by_id",
                        column: x => x.ended_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shift_supervisors_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "role_permissions",
                columns: table => new
                {
                    role_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    permission_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    granted_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    granted_at = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_role_permissions", x => new { x.role_id, x.permission_id });
                    table.ForeignKey(
                        name: "fk_role_permissions_permissions_permission_id",
                        column: x => x.permission_id,
                        principalTable: "permissions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_role_permissions_roles_role_id",
                        column: x => x.role_id,
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_permissions",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    permission_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    effect = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    reason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    granted_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    granted_at = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_permissions", x => new { x.user_id, x.permission_id });
                    table.ForeignKey(
                        name: "fk_user_permissions_permissions_permission_id",
                        column: x => x.permission_id,
                        principalTable: "permissions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_user_permissions_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ux_users_protected",
                table: "users",
                column: "is_protected",
                unique: true,
                filter: "[is_protected] = 1");

            migrationBuilder.CreateIndex(
                name: "ix_permissions_code",
                table: "permissions",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_role_permissions_permission_id",
                table: "role_permissions",
                column: "permission_id");

            migrationBuilder.CreateIndex(
                name: "ix_shift_supervisors_assigned_by_id",
                table: "shift_supervisors",
                column: "assigned_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_shift_supervisors_ended_by_id",
                table: "shift_supervisors",
                column: "ended_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_shift_supervisors_shift_id",
                table: "shift_supervisors",
                column: "shift_id");

            migrationBuilder.CreateIndex(
                name: "ix_shift_supervisors_user_id_work_date",
                table: "shift_supervisors",
                columns: new[] { "user_id", "work_date" });

            migrationBuilder.CreateIndex(
                name: "ux_shift_supervisors_current",
                table: "shift_supervisors",
                columns: new[] { "work_date", "shift_id" },
                unique: true,
                filter: "[ended_at] IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_user_permissions_permission_id",
                table: "user_permissions",
                column: "permission_id");

            // EXEC: in the idempotent deployment script everything is one batch, and SQL Server would reject statements
            // using the columns added above before they exist.
            migrationBuilder.Sql("EXEC(N'" + MigrateRolesSql.Replace("'", "''") + "');");
        }

        private const string MigrateRolesSql = """
            SET NOCOUNT ON;
            DECLARE @now datetime2 = SYSUTCDATETIME();

            -- 1. Rename in place: the role ids (and every user_roles row) stay as they are.
            UPDATE roles SET name = N'SuperAdmin', normalized_name = N'SUPERADMIN'
             WHERE normalized_name = N'ADMIN' AND NOT EXISTS (SELECT 1 FROM roles WHERE normalized_name = N'SUPERADMIN');
            UPDATE roles SET name = N'CenterManager', normalized_name = N'CENTERMANAGER'
             WHERE normalized_name = N'MANAGER' AND NOT EXISTS (SELECT 1 FROM roles WHERE normalized_name = N'CENTERMANAGER');
            UPDATE roles SET name = N'NormalUser', normalized_name = N'NORMALUSER'
             WHERE normalized_name = N'REQUESTER' AND NOT EXISTS (SELECT 1 FROM roles WHERE normalized_name = N'NORMALUSER');
            UPDATE roles SET name = N'SystemsSpecialist', normalized_name = N'SYSTEMSSPECIALIST'
             WHERE normalized_name = N'TIER3' AND NOT EXISTS (SELECT 1 FROM roles WHERE normalized_name = N'SYSTEMSSPECIALIST');
            UPDATE roles SET name = N'FieldTechnician', normalized_name = N'FIELDTECHNICIAN'
             WHERE normalized_name = N'FIELDTECH' AND NOT EXISTS (SELECT 1 FROM roles WHERE normalized_name = N'FIELDTECHNICIAN');

            -- 2. The structure's roles (created here if missing; the seeder completes labels and permissions).
            DECLARE @defs TABLE (name nvarchar(256), display nvarchar(100), rnk int, sys bit, scope nvarchar(40));
            INSERT @defs VALUES
                (N'SuperAdmin', N'مدير النظام', 100, 1, N'All'),
                (N'CenterManager', N'مدير المركز', 50, 1, N'Center'),
                (N'DepartmentManager', N'مسؤول القسم', 20, 1, N'Department'),
                (N'NormalUser', N'مستخدم', 0, 1, N'Own'),
                (N'SystemsSpecialist', N'أخصائي الأنظمة', 10, 0, N'Center'),
                (N'FieldTechnician', N'فني ميداني', 10, 0, N'Center');
            INSERT INTO roles (id, name, normalized_name, concurrency_stamp, display_name, rank, is_system, default_data_scope)
            SELECT NEWID(), d.name, UPPER(d.name), CONVERT(nvarchar(36), NEWID()), d.display, d.rnk, d.sys, d.scope
              FROM @defs d WHERE NOT EXISTS (SELECT 1 FROM roles r WHERE r.normalized_name = UPPER(d.name));
            UPDATE r SET rank = d.rnk, is_system = d.sys, default_data_scope = d.scope
              FROM roles r JOIN @defs d ON r.normalized_name = UPPER(d.name);

            DECLARE @superAdmin uniqueidentifier = (SELECT id FROM roles WHERE normalized_name = N'SUPERADMIN');
            DECLARE @center uniqueidentifier = (SELECT id FROM roles WHERE normalized_name = N'CENTERMANAGER');
            DECLARE @normal uniqueidentifier = (SELECT id FROM roles WHERE normalized_name = N'NORMALUSER');
            DECLARE @specialist uniqueidentifier = (SELECT id FROM roles WHERE normalized_name = N'SYSTEMSSPECIALIST');

            -- 3. Catalog rows the grants below need (placeholders: the seeder fills names and modules on start-up).
            INSERT INTO permissions (id, code, module, name, is_active, is_sensitive, sort_order)
            SELECT NEWID(), v.code, N'-', v.code, 1, 0, 0
              FROM (VALUES (N'Tickets.View'), (N'Tickets.Oversee'), (N'Tickets.Cancel'), (N'Tickets.ChangePriority'),
                           (N'Shifts.ManageSchedule'), (N'Shifts.CallStandby'), (N'Handovers.Approve'),
                           (N'Reports.Dashboard'), (N'Reports.View'), (N'Reports.Export'), (N'Ratings.View'),
                           (N'Alerts.SlaEscalation'), (N'Alerts.LowRatings')) v(code)
             WHERE NOT EXISTS (SELECT 1 FROM permissions p WHERE p.code = v.code);

            CREATE TABLE #review (user_id uniqueidentifier, old_role nvarchar(256) NULL, new_role nvarchar(256) NULL, note nvarchar(400));

            -- 4. Shift supervisors: supervising is now an assignment on a shift; they keep what they could do as grants.
            INSERT #review SELECT DISTINCT ur.user_id, N'Supervisor', N'SystemsSpecialist',
                   N'Supervisor role removed: kept its abilities as user-level grants; assign them as shift supervisor where needed'
              FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE r.normalized_name = N'SUPERVISOR';
            INSERT INTO user_permissions (user_id, permission_id, effect, reason, granted_at)
            SELECT DISTINCT ur.user_id, p.id, N'Grant', N'ترحيل الأدوار: كان مشرف وردية', @now
              FROM user_roles ur JOIN roles r ON r.id = ur.role_id CROSS JOIN permissions p
             WHERE r.normalized_name = N'SUPERVISOR' AND p.code IN (N'Tickets.Oversee', N'Tickets.Cancel', N'Tickets.ChangePriority', N'Shifts.ManageSchedule', N'Shifts.CallStandby', N'Handovers.Approve', N'Reports.Dashboard', N'Reports.View', N'Reports.Export', N'Ratings.View', N'Alerts.SlaEscalation', N'Alerts.LowRatings')
               AND NOT EXISTS (SELECT 1 FROM user_permissions x WHERE x.user_id = ur.user_id AND x.permission_id = p.id);
            INSERT INTO user_roles (user_id, role_id)
            SELECT DISTINCT ur.user_id, @specialist FROM user_roles ur JOIN roles r ON r.id = ur.role_id
             WHERE r.normalized_name = N'SUPERVISOR'
               AND NOT EXISTS (SELECT 1 FROM user_roles x WHERE x.user_id = ur.user_id AND x.role_id = @specialist);

            -- 5. Quality coordinators: normal users who keep reading reports, ratings and the board (center-wide).
            INSERT #review SELECT DISTINCT ur.user_id, N'QualityCoordinator', N'NormalUser',
                   N'QualityCoordinator role removed: kept reports, ratings and ticket board read access as grants (scope Center)'
              FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE r.normalized_name = N'QUALITYCOORDINATOR';
            INSERT INTO user_permissions (user_id, permission_id, effect, reason, granted_at)
            SELECT DISTINCT ur.user_id, p.id, N'Grant', N'ترحيل الأدوار: كان منسق الجودة والتقارير', @now
              FROM user_roles ur JOIN roles r ON r.id = ur.role_id CROSS JOIN permissions p
             WHERE r.normalized_name = N'QUALITYCOORDINATOR' AND p.code IN (N'Tickets.View', N'Reports.Dashboard', N'Reports.View', N'Reports.Export', N'Ratings.View', N'Alerts.LowRatings')
               AND NOT EXISTS (SELECT 1 FROM user_permissions x WHERE x.user_id = ur.user_id AND x.permission_id = p.id);
            UPDATE u SET data_scope_override = N'Center' FROM users u
             WHERE EXISTS (SELECT 1 FROM user_roles ur JOIN roles r ON r.id = ur.role_id
                           WHERE ur.user_id = u.id AND r.normalized_name = N'QUALITYCOORDINATOR');
            INSERT INTO user_roles (user_id, role_id)
            SELECT DISTINCT ur.user_id, @normal FROM user_roles ur JOIN roles r ON r.id = ur.role_id
             WHERE r.normalized_name = N'QUALITYCOORDINATOR'
               AND NOT EXISTS (SELECT 1 FROM user_roles x WHERE x.user_id = ur.user_id AND x.role_id = @normal);

            -- 6. External requesters are normal users; user_type keeps them External.
            INSERT INTO user_roles (user_id, role_id)
            SELECT DISTINCT ur.user_id, @normal FROM user_roles ur JOIN roles r ON r.id = ur.role_id
             WHERE r.normalized_name = N'EXTERNALREQUESTER'
               AND NOT EXISTS (SELECT 1 FROM user_roles x WHERE x.user_id = ur.user_id AND x.role_id = @normal);

            -- 7. The removed roles go (their users were moved above).
            DELETE ur FROM user_roles ur JOIN roles r ON r.id = ur.role_id
             WHERE r.normalized_name IN (N'SUPERVISOR', N'QUALITYCOORDINATOR', N'EXTERNALREQUESTER');
            DELETE rc FROM role_claims rc JOIN roles r ON r.id = rc.role_id
             WHERE r.normalized_name IN (N'SUPERVISOR', N'QUALITYCOORDINATOR', N'EXTERNALREQUESTER');
            DELETE FROM roles WHERE normalized_name IN (N'SUPERVISOR', N'QUALITYCOORDINATOR', N'EXTERNALREQUESTER');

            -- 8. One protected super admin: the "admin" account if it holds the role, else the oldest. Others → center manager.
            DECLARE @primary uniqueidentifier = (
                SELECT TOP 1 u.id FROM users u JOIN user_roles ur ON ur.user_id = u.id
                 WHERE ur.role_id = @superAdmin
                 ORDER BY CASE WHEN u.normalized_user_name = N'ADMIN' THEN 0 ELSE 1 END, u.created_at);
            IF @primary IS NOT NULL
            BEGIN
                UPDATE users SET is_protected = 1 WHERE id = @primary;
                INSERT #review SELECT ur.user_id, N'Admin', N'CenterManager',
                       N'Only one super admin is kept: moved to CenterManager (grant extra permissions if needed)'
                  FROM user_roles ur WHERE ur.role_id = @superAdmin AND ur.user_id <> @primary;
                INSERT INTO user_roles (user_id, role_id)
                SELECT ur.user_id, @center FROM user_roles ur
                 WHERE ur.role_id = @superAdmin AND ur.user_id <> @primary
                   AND NOT EXISTS (SELECT 1 FROM user_roles x WHERE x.user_id = ur.user_id AND x.role_id = @center);
                DELETE FROM user_roles WHERE role_id = @superAdmin AND user_id <> @primary;
            END;

            -- 9. One role per user: keep the highest rank.
            INSERT #review SELECT ur.user_id, r.name, NULL, N'Had several roles: kept the highest-ranked one'
              FROM user_roles ur JOIN roles r ON r.id = ur.role_id
             WHERE EXISTS (SELECT 1 FROM user_roles ur2 JOIN roles r2 ON r2.id = ur2.role_id
                           WHERE ur2.user_id = ur.user_id AND (r2.rank > r.rank OR (r2.rank = r.rank AND r2.id < r.id)));
            DELETE ur FROM user_roles ur JOIN roles r ON r.id = ur.role_id
             WHERE EXISTS (SELECT 1 FROM user_roles ur2 JOIN roles r2 ON r2.id = ur2.role_id
                           WHERE ur2.user_id = ur.user_id AND (r2.rank > r.rank OR (r2.rank = r.rank AND r2.id < r.id)));

            -- 10. External accounts are normal users only.
            INSERT #review SELECT ur.user_id, r.name, N'NormalUser', N'External account held a staff role: moved to NormalUser'
              FROM user_roles ur JOIN roles r ON r.id = ur.role_id JOIN users u ON u.id = ur.user_id
             WHERE u.user_type = N'External' AND ur.role_id <> @normal;
            DELETE ur FROM user_roles ur JOIN users u ON u.id = ur.user_id
             WHERE u.user_type = N'External' AND ur.role_id <> @normal;
            INSERT INTO user_roles (user_id, role_id)
            SELECT u.id, @normal FROM users u
             WHERE u.user_type = N'External' AND NOT EXISTS (SELECT 1 FROM user_roles ur WHERE ur.user_id = u.id);

            -- 11. Anyone left without a role becomes a normal user (least privilege).
            INSERT #review SELECT u.id, NULL, N'NormalUser', N'Had no role: given NormalUser'
              FROM users u WHERE NOT EXISTS (SELECT 1 FROM user_roles ur WHERE ur.user_id = u.id);
            INSERT INTO user_roles (user_id, role_id)
            SELECT u.id, @normal FROM users u WHERE NOT EXISTS (SELECT 1 FROM user_roles ur WHERE ur.user_id = u.id);

            -- 12. The decisions to review, in the audit log.
            INSERT INTO audit_logs (id, user_id, entity, entity_id, action, details, ip_address, created_at)
            SELECT NEWID(), NULL, N'RoleMigration', CONVERT(nvarchar(50), rv.user_id), N'NeedsReview',
                   (SELECT rv.old_role AS [from], rv.new_role AS [to], rv.note AS note FOR JSON PATH, WITHOUT_ARRAY_WRAPPER),
                   NULL, @now
              FROM #review rv;
            DROP TABLE #review;

            -- 13. Tokens issued under the old roles stop at once (clients refresh and get the new access).
            UPDATE users SET security_stamp = CONVERT(nvarchar(36), NEWID());
            """;

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Best effort: the renamed roles get their old codes back. The removed roles (Supervisor,
            // QualityCoordinator, ExternalRequester) and who held them are not restored — use the pre-migration backup.
            migrationBuilder.Sql("""
                UPDATE roles SET name = N'Admin', normalized_name = N'ADMIN' WHERE normalized_name = N'SUPERADMIN';
                UPDATE roles SET name = N'Manager', normalized_name = N'MANAGER' WHERE normalized_name = N'CENTERMANAGER';
                UPDATE roles SET name = N'Requester', normalized_name = N'REQUESTER' WHERE normalized_name = N'NORMALUSER';
                UPDATE roles SET name = N'Tier3', normalized_name = N'TIER3' WHERE normalized_name = N'SYSTEMSSPECIALIST';
                UPDATE roles SET name = N'FieldTech', normalized_name = N'FIELDTECH' WHERE normalized_name = N'FIELDTECHNICIAN';
                """);

            migrationBuilder.DropTable(
                name: "role_permissions");

            migrationBuilder.DropTable(
                name: "shift_supervisors");

            migrationBuilder.DropTable(
                name: "user_permissions");

            migrationBuilder.DropTable(
                name: "permissions");

            migrationBuilder.DropIndex(
                name: "ux_users_protected",
                table: "users");

            migrationBuilder.DropColumn(
                name: "data_scope_override",
                table: "users");

            migrationBuilder.DropColumn(
                name: "is_protected",
                table: "users");

            migrationBuilder.DropColumn(
                name: "default_data_scope",
                table: "roles");

            migrationBuilder.DropColumn(
                name: "description",
                table: "roles");

            migrationBuilder.DropColumn(
                name: "is_system",
                table: "roles");

            migrationBuilder.DropColumn(
                name: "permissions_seeded_at",
                table: "roles");

            migrationBuilder.DropColumn(
                name: "rank",
                table: "roles");
        }
    }
}
