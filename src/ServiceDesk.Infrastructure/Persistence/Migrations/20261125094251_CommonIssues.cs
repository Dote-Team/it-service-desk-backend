using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServiceDesk.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CommonIssues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "common_issue_id",
                table: "tickets",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "common_issues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    solution = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    verification = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    group = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    category_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    sort_order = table.Column<int>(type: "int", nullable: false),
                    is_active = table.Column<bool>(type: "bit", nullable: false),
                    search_text = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: false),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_common_issues", x => x.id);
                    table.ForeignKey(
                        name: "fk_common_issues_categories_category_id",
                        column: x => x.category_id,
                        principalTable: "categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_tickets_common_issue_id",
                table: "tickets",
                column: "common_issue_id");

            migrationBuilder.CreateIndex(
                name: "ix_common_issues_category_id",
                table: "common_issues",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_common_issues_is_active_group_sort_order",
                table: "common_issues",
                columns: new[] { "is_active", "group", "sort_order" });

            migrationBuilder.AddForeignKey(
                name: "fk_tickets_common_issues_common_issue_id",
                table: "tickets",
                column: "common_issue_id",
                principalTable: "common_issues",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_tickets_common_issues_common_issue_id",
                table: "tickets");

            migrationBuilder.DropTable(
                name: "common_issues");

            migrationBuilder.DropIndex(
                name: "ix_tickets_common_issue_id",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "common_issue_id",
                table: "tickets");
        }
    }
}
