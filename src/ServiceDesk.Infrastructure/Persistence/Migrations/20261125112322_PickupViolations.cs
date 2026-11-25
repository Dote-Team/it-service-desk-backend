using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServiceDesk.Infrastructure.Persistence.Migrations
{
    /// <summary>مخالفات الاستلام (pickup_violations), and the unit manager's new default permissions.</summary>
    public partial class PickupViolations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "pickup_violations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ticket_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    unit_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ticket_created_at = table.Column<DateTime>(type: "datetime2", nullable: false),
                    due_at = table.Column<DateTime>(type: "datetime2", nullable: false),
                    status = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    raised_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    cleared_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    on_duty_count = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pickup_violations", x => x.id);
                    table.ForeignKey(
                        name: "fk_pickup_violations_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalTable: "tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pickup_violations_units_unit_id",
                        column: x => x.unit_id,
                        principalTable: "units",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pickup_violations_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_pickup_violations_status_due_at",
                table: "pickup_violations",
                columns: new[] { "status", "due_at" });

            migrationBuilder.CreateIndex(
                name: "ix_pickup_violations_ticket_id_user_id",
                table: "pickup_violations",
                columns: new[] { "ticket_id", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pickup_violations_unit_id",
                table: "pickup_violations",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ix_pickup_violations_user_id_status",
                table: "pickup_violations",
                columns: new[] { "user_id", "status" });

            // The unit manager changes the level the AI sets, and sees the pickup violations of the unit. The role was
            // seeded before these defaults existed, so they are added once here (the system admin may remove them later).
            migrationBuilder.Sql("EXEC(N'" + """
                IF NOT EXISTS (SELECT 1 FROM permissions WHERE code = N'Violations.View')
                    INSERT INTO permissions (id, code, module, name, description, is_active, is_sensitive, sort_order)
                    VALUES (NEWID(), N'Violations.View', N'المخالفات', N'عرض مخالفات الاستلام',
                            N'من كان متاحاً في الوردية ولم يستلم تذكرة جديدة خلال المهلة (ضمن نطاق وحدته).', 1, 0, 0);
                INSERT INTO role_permissions (role_id, permission_id, granted_by_id, granted_at)
                SELECT r.id, p.id, NULL, SYSUTCDATETIME()
                  FROM roles r CROSS JOIN permissions p
                 WHERE r.normalized_name = N'UNITMANAGER' AND p.code IN (N'Tickets.ChangePriority', N'Violations.View')
                   AND NOT EXISTS (SELECT 1 FROM role_permissions x WHERE x.role_id = r.id AND x.permission_id = p.id);
                """.Replace("'", "''") + "');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pickup_violations");
        }
    }
}
