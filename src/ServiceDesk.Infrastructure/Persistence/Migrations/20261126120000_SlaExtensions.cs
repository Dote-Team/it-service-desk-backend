using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServiceDesk.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SlaExtensions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "sla_extended_minutes",
                table: "tickets",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "sla_extension_late",
                table: "tickets",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "sla_extensions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ticket_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    unit_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    shift_name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    minutes = table.Column<int>(type: "int", nullable: false),
                    reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    elapsed_minutes = table.Column<int>(type: "int", nullable: false),
                    minutes_since_taken = table.Column<int>(type: "int", nullable: true),
                    previous_due_at = table.Column<DateTime>(type: "datetime2", nullable: false),
                    new_due_at = table.Column<DateTime>(type: "datetime2", nullable: false),
                    was_late = table.Column<bool>(type: "bit", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sla_extensions", x => x.id);
                    table.CheckConstraint("ck_sla_extensions_minutes", "[minutes] BETWEEN 1 AND 240");
                    table.ForeignKey(
                        name: "fk_sla_extensions_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sla_extensions_units_unit_id",
                        column: x => x.unit_id,
                        principalTable: "units",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sla_extensions_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sla_extensions_created_at",
                table: "sla_extensions",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_sla_extensions_ticket_id",
                table: "sla_extensions",
                column: "ticket_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sla_extensions_unit_id",
                table: "sla_extensions",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ix_sla_extensions_user_id_created_at",
                table: "sla_extensions",
                columns: new[] { "user_id", "created_at" });
        
            // The report's permission: unit managers are told of extensions, so they see them (their unit's).
            migrationBuilder.Sql("EXEC(N'" + """
                IF NOT EXISTS (SELECT 1 FROM permissions WHERE code = N'SlaExtensions.View')
                    INSERT INTO permissions (id, code, module, name, description, is_active, is_sensitive, sort_order)
                    VALUES (NEWID(), N'SlaExtensions.View', N'المخالفات', N'عرض تمديدات وقت الحل',
                            N'من مدّد وقت حل تذكرة، وكم، ولماذا (ضمن نطاق وحدته).', 1, 0, 0);
                INSERT INTO role_permissions (role_id, permission_id, granted_by_id, granted_at)
                SELECT r.id, p.id, NULL, SYSUTCDATETIME()
                  FROM roles r CROSS JOIN permissions p
                 WHERE r.normalized_name = N'UNITMANAGER' AND p.code = N'SlaExtensions.View'
                   AND NOT EXISTS (SELECT 1 FROM role_permissions x WHERE x.role_id = r.id AND x.permission_id = p.id);
                """.Replace("'", "''") + "');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sla_extensions");

            migrationBuilder.DropColumn(
                name: "sla_extended_minutes",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "sla_extension_late",
                table: "tickets");
        }
    }
}
