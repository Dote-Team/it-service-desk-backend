using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServiceDesk.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TypicalPriority : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "priority_id",
                table: "kb_articles",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "priority_id",
                table: "common_issues",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_kb_articles_priority_id",
                table: "kb_articles",
                column: "priority_id");

            migrationBuilder.CreateIndex(
                name: "ix_common_issues_priority_id",
                table: "common_issues",
                column: "priority_id");

            migrationBuilder.AddForeignKey(
                name: "fk_common_issues_priorities_priority_id",
                table: "common_issues",
                column: "priority_id",
                principalTable: "priorities",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_kb_articles_priorities_priority_id",
                table: "kb_articles",
                column: "priority_id",
                principalTable: "priorities",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_common_issues_priorities_priority_id",
                table: "common_issues");

            migrationBuilder.DropForeignKey(
                name: "fk_kb_articles_priorities_priority_id",
                table: "kb_articles");

            migrationBuilder.DropIndex(
                name: "ix_kb_articles_priority_id",
                table: "kb_articles");

            migrationBuilder.DropIndex(
                name: "ix_common_issues_priority_id",
                table: "common_issues");

            migrationBuilder.DropColumn(
                name: "priority_id",
                table: "kb_articles");

            migrationBuilder.DropColumn(
                name: "priority_id",
                table: "common_issues");
        }
    }
}
