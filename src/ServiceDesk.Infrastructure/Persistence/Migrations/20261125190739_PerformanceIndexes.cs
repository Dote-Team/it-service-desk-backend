using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServiceDesk.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PerformanceIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The open-ticket filters now read closed_at (no join to the statuses): every closed or cancelled ticket must have it.
            migrationBuilder.Sql("EXEC(N'" + """
                UPDATE t SET closed_at = COALESCE(t.updated_at, t.last_activity_at, SYSUTCDATETIME())
                  FROM tickets t JOIN ticket_statuses s ON s.id = t.status_id
                 WHERE s.is_closed = 1 AND t.closed_at IS NULL;
                """.Replace("'", "''") + "');");

            migrationBuilder.DropIndex(
                name: "ix_ticket_updates_author_id",
                table: "ticket_updates");

            migrationBuilder.CreateIndex(
                name: "ix_tickets_assigned_unit_id1",
                table: "tickets",
                column: "assigned_unit_id",
                filter: "[closed_at] IS NULL")
                .Annotation("SqlServer:Include", new[] { "priority_id", "resolution_due_at", "sla_paused_at", "owner_id", "assignee_id", "requester_id" });

            migrationBuilder.CreateIndex(
                name: "ix_tickets_closed_at",
                table: "tickets",
                column: "closed_at",
                filter: "[closed_at] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_tickets_created_at",
                table: "tickets",
                column: "created_at")
                .Annotation("SqlServer:Include", new[] { "channel", "priority_id", "category_id", "duplicate_of_id" });

            migrationBuilder.CreateIndex(
                name: "ix_tickets_resolved_at",
                table: "tickets",
                column: "resolved_at",
                filter: "[resolved_at] IS NOT NULL")
                .Annotation("SqlServer:Include", new[] { "priority_id", "owner_id", "created_at", "response_breached", "resolution_breached", "escalation_count", "reopen_count" });

            migrationBuilder.CreateIndex(
                name: "ix_ticket_updates_author_id_update_type_created_at",
                table: "ticket_updates",
                columns: new[] { "author_id", "update_type", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_user_id_created_at",
                table: "notifications",
                columns: new[] { "user_id", "created_at" },
                descending: new[] { false, true })
                .Annotation("SqlServer:Include", new[] { "is_read", "type", "ticket_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_tickets_assigned_unit_id1",
                table: "tickets");

            migrationBuilder.DropIndex(
                name: "ix_tickets_closed_at",
                table: "tickets");

            migrationBuilder.DropIndex(
                name: "ix_tickets_created_at",
                table: "tickets");

            migrationBuilder.DropIndex(
                name: "ix_tickets_resolved_at",
                table: "tickets");

            migrationBuilder.DropIndex(
                name: "ix_ticket_updates_author_id_update_type_created_at",
                table: "ticket_updates");

            migrationBuilder.DropIndex(
                name: "ix_notifications_user_id_created_at",
                table: "notifications");

            migrationBuilder.CreateIndex(
                name: "ix_ticket_updates_author_id",
                table: "ticket_updates",
                column: "author_id");
        }
    }
}
