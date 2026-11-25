using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServiceDesk.Infrastructure.Persistence.Migrations
{
    /// <summary>Departments become units (الكور، الفني، التقني), account type is dropped, and roles take the new structure.</summary>
    public partial class UnitsAndFixedRoles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_categories_departments_default_department_id",
                table: "categories");

            migrationBuilder.DropForeignKey(
                name: "fk_escalations_departments_to_department_id",
                table: "escalations");

            migrationBuilder.DropForeignKey(
                name: "fk_tickets_departments_assigned_department_id",
                table: "tickets");

            migrationBuilder.DropForeignKey(
                name: "fk_users_departments_department_id",
                table: "users");

            // departments -> units: renamed in place, so every row and reference is kept.
            migrationBuilder.RenameTable(name: "departments", newName: "units");
            migrationBuilder.Sql("EXEC sp_rename N'pk_departments', N'pk_units', N'OBJECT';");
            migrationBuilder.Sql("EXEC sp_rename N'fk_departments_departments_parent_id', N'fk_units_units_parent_id', N'OBJECT';");
            migrationBuilder.RenameIndex(name: "ix_departments_parent_id", table: "units", newName: "ix_units_parent_id");

            migrationBuilder.DropIndex(
                name: "ix_users_user_type_status",
                table: "users");

            migrationBuilder.DropCheckConstraint(
                name: "ck_escalations_target",
                table: "escalations");

            // Account type is gone: an external beneficiary is now simply a user who belongs to an organization.
            migrationBuilder.DropColumn(
                name: "user_type",
                table: "users");

            migrationBuilder.RenameColumn(
                name: "department_id",
                table: "users",
                newName: "unit_id");

            migrationBuilder.RenameIndex(
                name: "ix_users_department_id",
                table: "users",
                newName: "ix_users_unit_id");

            migrationBuilder.RenameColumn(
                name: "assigned_department_id",
                table: "tickets",
                newName: "assigned_unit_id");

            migrationBuilder.RenameIndex(
                name: "ix_tickets_assigned_department_id",
                table: "tickets",
                newName: "ix_tickets_assigned_unit_id");

            migrationBuilder.RenameColumn(
                name: "to_department_id",
                table: "escalations",
                newName: "to_unit_id");

            migrationBuilder.RenameIndex(
                name: "ix_escalations_to_department_id",
                table: "escalations",
                newName: "ix_escalations_to_unit_id");

            migrationBuilder.RenameColumn(
                name: "default_department_id",
                table: "categories",
                newName: "default_unit_id");

            migrationBuilder.RenameIndex(
                name: "ix_categories_default_department_id",
                table: "categories",
                newName: "ix_categories_default_unit_id");

            migrationBuilder.CreateIndex(
                name: "ix_users_status",
                table: "users",
                column: "status");

            migrationBuilder.AddCheckConstraint(
                name: "ck_escalations_target",
                table: "escalations",
                sql: "[to_user_id] IS NOT NULL OR [to_unit_id] IS NOT NULL OR [to_tier] > [from_tier]");

            migrationBuilder.AddForeignKey(
                name: "fk_categories_units_default_unit_id",
                table: "categories",
                column: "default_unit_id",
                principalTable: "units",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_escalations_units_to_unit_id",
                table: "escalations",
                column: "to_unit_id",
                principalTable: "units",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_tickets_units_assigned_unit_id",
                table: "tickets",
                column: "assigned_unit_id",
                principalTable: "units",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_users_units_unit_id",
                table: "users",
                column: "unit_id",
                principalTable: "units",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // EXEC: in the idempotent deployment script everything is one batch; the renamed objects must exist first.
            migrationBuilder.Sql("EXEC(N'" + MigrateDataSql.Replace("'", "''") + "');");
        }

        /// <summary>
        /// Data moves: permission code and scope names, the new role structure and the three units.
        /// Fixed roles get their exact permissions from the seeder on the next start.
        /// </summary>
        private const string MigrateDataSql = """
            SET NOCOUNT ON;
            DECLARE @now datetime2 = SYSUTCDATETIME();

            -- 1. Codes and enum names that carried "Department".
            UPDATE permissions SET code = N'Units.Manage', name = N'إدارة الوحدات', description = N'إضافة الوحدات وتعديلها وتفعيلها.'
             WHERE code = N'Departments.Manage';
            UPDATE roles SET default_data_scope = N'Unit' WHERE default_data_scope = N'Department';
            UPDATE users SET data_scope_override = N'Unit' WHERE data_scope_override = N'Department';

            -- 2. مسؤول القسم becomes مسؤول الوحدة (same role, same permissions).
            UPDATE roles SET name = N'UnitManager', normalized_name = N'UNITMANAGER', display_name = N'مسؤول الوحدة',
                   description = N'يتابع بلاغات وحدته وموظفيها؛ صلاحياته يحددها مدير النظام.'
             WHERE normalized_name = N'DEPARTMENTMANAGER';

            -- 3. المستخدم التقني (its default permissions are added by the seeder, once).
            IF NOT EXISTS (SELECT 1 FROM roles WHERE normalized_name = N'TECHNICALUSER')
                INSERT INTO roles (id, name, normalized_name, concurrency_stamp, display_name, description, tier_level, rank,
                                   is_system, default_data_scope, permissions_seeded_at)
                VALUES (NEWID(), N'TechnicalUser', N'TECHNICALUSER', CONVERT(nvarchar(36), NEWID()), N'المستخدم التقني',
                        N'يستلم البلاغات ويعالجها ضمن وحدته؛ صلاحياته يحددها مدير النظام.', NULL, 10, 1, N'Unit', NULL);
            DECLARE @unitUser uniqueidentifier = (SELECT id FROM roles WHERE normalized_name = N'TECHNICALUSER');

            -- 4. The former support-team starter roles become المستخدم التقني; field technicians keep field work as a
            --    personal grant, so nobody loses what they did before.
            DECLARE @perform uniqueidentifier = (SELECT id FROM permissions WHERE code = N'FieldVisits.Perform');
            IF @perform IS NOT NULL
                INSERT INTO user_permissions (user_id, permission_id, effect, reason, granted_by_id, granted_at)
                SELECT ur.user_id, @perform, N'Grant', N'كان فنياً ميدانياً قبل إعادة هيكلة الأدوار', NULL, @now
                  FROM user_roles ur JOIN roles r ON r.id = ur.role_id
                 WHERE r.normalized_name = N'FIELDTECHNICIAN'
                   AND NOT EXISTS (SELECT 1 FROM user_permissions up WHERE up.user_id = ur.user_id AND up.permission_id = @perform);

            INSERT INTO audit_logs (id, user_id, entity, entity_id, action, details, ip_address, created_at)
            SELECT NEWID(), NULL, N'RoleMigration', CONVERT(nvarchar(50), ur.user_id), N'MovedToTechnicalUser',
                   (SELECT r.name AS [from], N'TechnicalUser' AS [to] FOR JSON PATH, WITHOUT_ARRAY_WRAPPER), NULL, @now
              FROM user_roles ur JOIN roles r ON r.id = ur.role_id
             WHERE r.normalized_name IN (N'SYSTEMSSPECIALIST', N'FIELDTECHNICIAN');

            INSERT INTO user_roles (user_id, role_id)
            SELECT DISTINCT ur.user_id, @unitUser
              FROM user_roles ur JOIN roles r ON r.id = ur.role_id
             WHERE r.normalized_name IN (N'SYSTEMSSPECIALIST', N'FIELDTECHNICIAN')
               AND NOT EXISTS (SELECT 1 FROM user_roles x WHERE x.user_id = ur.user_id AND x.role_id = @unitUser);
            DELETE ur FROM user_roles ur JOIN roles r ON r.id = ur.role_id
             WHERE r.normalized_name IN (N'SYSTEMSSPECIALIST', N'FIELDTECHNICIAN');
            DELETE rp FROM role_permissions rp JOIN roles r ON r.id = rp.role_id
             WHERE r.normalized_name IN (N'SYSTEMSSPECIALIST', N'FIELDTECHNICIAN');
            DELETE FROM roles WHERE normalized_name IN (N'SYSTEMSSPECIALIST', N'FIELDTECHNICIAN');

            -- 5. The three units of the center; any other unit stays for history but is switched off.
            INSERT INTO units (id, name, parent_id, is_specialist, location, is_active)
            SELECT NEWID(), v.name, NULL, 1, NULL, 1
              FROM (VALUES (N'الكور'), (N'الفني'), (N'التقني')) v(name)
             WHERE NOT EXISTS (SELECT 1 FROM units u WHERE u.name = v.name);
            UPDATE units SET is_active = 0, parent_id = NULL WHERE name NOT IN (N'الكور', N'الفني', N'التقني');

            -- 6. Tokens issued under the old roles stop at once (clients refresh and get the new access).
            UPDATE users SET security_stamp = CONVERT(nvarchar(36), NEWID());
            """;

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Restores the schema and names; the role moves of step 4 are listed in audit_logs (RoleMigration) to undo by hand.
            migrationBuilder.Sql("EXEC(N'" + """
                UPDATE permissions SET code = N'Departments.Manage' WHERE code = N'Units.Manage';
                UPDATE roles SET default_data_scope = N'Department' WHERE default_data_scope = N'Unit';
                UPDATE users SET data_scope_override = N'Department' WHERE data_scope_override = N'Unit';
                UPDATE roles SET name = N'DepartmentManager', normalized_name = N'DEPARTMENTMANAGER' WHERE normalized_name = N'UNITMANAGER';
                """.Replace("'", "''") + "');");

            migrationBuilder.DropForeignKey(name: "fk_categories_units_default_unit_id", table: "categories");
            migrationBuilder.DropForeignKey(name: "fk_escalations_units_to_unit_id", table: "escalations");
            migrationBuilder.DropForeignKey(name: "fk_tickets_units_assigned_unit_id", table: "tickets");
            migrationBuilder.DropForeignKey(name: "fk_users_units_unit_id", table: "users");
            migrationBuilder.DropIndex(name: "ix_users_status", table: "users");
            migrationBuilder.DropCheckConstraint(name: "ck_escalations_target", table: "escalations");

            migrationBuilder.RenameIndex(name: "ix_units_parent_id", table: "units", newName: "ix_departments_parent_id");
            migrationBuilder.Sql("EXEC sp_rename N'fk_units_units_parent_id', N'fk_departments_departments_parent_id', N'OBJECT';");
            migrationBuilder.Sql("EXEC sp_rename N'pk_units', N'pk_departments', N'OBJECT';");
            migrationBuilder.RenameTable(name: "units", newName: "departments");

            migrationBuilder.RenameColumn(name: "unit_id", table: "users", newName: "department_id");
            migrationBuilder.RenameIndex(name: "ix_users_unit_id", table: "users", newName: "ix_users_department_id");
            migrationBuilder.RenameColumn(name: "assigned_unit_id", table: "tickets", newName: "assigned_department_id");
            migrationBuilder.RenameIndex(name: "ix_tickets_assigned_unit_id", table: "tickets", newName: "ix_tickets_assigned_department_id");
            migrationBuilder.RenameColumn(name: "to_unit_id", table: "escalations", newName: "to_department_id");
            migrationBuilder.RenameIndex(name: "ix_escalations_to_unit_id", table: "escalations", newName: "ix_escalations_to_department_id");
            migrationBuilder.RenameColumn(name: "default_unit_id", table: "categories", newName: "default_department_id");
            migrationBuilder.RenameIndex(name: "ix_categories_default_unit_id", table: "categories", newName: "ix_categories_default_department_id");

            migrationBuilder.AddColumn<string>(
                name: "user_type", table: "users", type: "nvarchar(40)", maxLength: 40, nullable: false, defaultValue: "Internal");
            migrationBuilder.Sql("EXEC(N'UPDATE users SET user_type = N''External'' WHERE organization_id IS NOT NULL;');");
            migrationBuilder.CreateIndex(name: "ix_users_user_type_status", table: "users", columns: new[] { "user_type", "status" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_escalations_target", table: "escalations",
                sql: "[to_user_id] IS NOT NULL OR [to_department_id] IS NOT NULL OR [to_tier] > [from_tier]");

            migrationBuilder.AddForeignKey(name: "fk_categories_departments_default_department_id", table: "categories",
                column: "default_department_id", principalTable: "departments", principalColumn: "id", onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(name: "fk_escalations_departments_to_department_id", table: "escalations",
                column: "to_department_id", principalTable: "departments", principalColumn: "id", onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(name: "fk_tickets_departments_assigned_department_id", table: "tickets",
                column: "assigned_department_id", principalTable: "departments", principalColumn: "id", onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(name: "fk_users_departments_department_id", table: "users",
                column: "department_id", principalTable: "departments", principalColumn: "id", onDelete: ReferentialAction.Restrict);
        }
    }
}
