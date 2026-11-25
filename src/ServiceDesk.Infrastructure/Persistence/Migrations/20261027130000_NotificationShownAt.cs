using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServiceDesk.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// notifications.shown_at: whether the pop-up was seen. Notifications that existed before are treated as seen,
    /// except unread ones from the last 3 days, which pop up at the user's next sign-in.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261027130000_NotificationShownAt")]
    public partial class NotificationShownAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "shown_at",
                table: "notifications",
                type: "datetime2",
                nullable: true);

            // EXEC: the idempotent deployment script runs as one batch, where the new column isn't known yet at compile time.
            migrationBuilder.Sql("""
                EXEC(N'UPDATE notifications SET shown_at = created_at
                WHERE is_read = 1 OR created_at < DATEADD(day, -3, SYSUTCDATETIME());');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "shown_at",
                table: "notifications");
        }
    }
}
