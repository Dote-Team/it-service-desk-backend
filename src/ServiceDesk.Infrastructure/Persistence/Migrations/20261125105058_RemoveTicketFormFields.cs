using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServiceDesk.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RemoveTicketFormFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "affected_item",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "error_code",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "is_recurring",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "what_changed",
                table: "tickets");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "affected_item",
                table: "tickets",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "error_code",
                table: "tickets",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_recurring",
                table: "tickets",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "what_changed",
                table: "tickets",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);
        }
    }
}
