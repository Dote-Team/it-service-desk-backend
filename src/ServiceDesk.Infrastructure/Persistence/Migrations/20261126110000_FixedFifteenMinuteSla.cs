using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServiceDesk.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Owner's decision: the resolution time is a fixed 15 minutes for every level, and the first response fits inside it
    /// (never longer than 15 minutes; the two may now be equal). Applies to tickets opened from now on.
    /// </summary>
    public partial class FixedFifteenMinuteSla : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_priorities_resolution",
                table: "priorities");

            migrationBuilder.AddCheckConstraint(
                name: "ck_priorities_resolution",
                table: "priorities",
                sql: "[resolution_minutes] >= [first_response_minutes]");

            migrationBuilder.Sql("""
                UPDATE priorities
                   SET resolution_minutes = 15,
                       first_response_minutes = CASE WHEN first_response_minutes > 15 THEN 15 ELSE first_response_minutes END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE priorities SET first_response_minutes = 15,   resolution_minutes = 240  WHERE code = 'P1';
                UPDATE priorities SET first_response_minutes = 30,   resolution_minutes = 480  WHERE code = 'P2';
                UPDATE priorities SET first_response_minutes = 120,  resolution_minutes = 4320 WHERE code = 'P3';
                UPDATE priorities SET first_response_minutes = 1440, resolution_minutes = 7200 WHERE code = 'P4';
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_priorities_resolution",
                table: "priorities");

            migrationBuilder.AddCheckConstraint(
                name: "ck_priorities_resolution",
                table: "priorities",
                sql: "[resolution_minutes] > [first_response_minutes]");
        }
    }
}
