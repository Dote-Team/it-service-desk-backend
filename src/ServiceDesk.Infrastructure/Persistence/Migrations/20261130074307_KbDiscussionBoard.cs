using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServiceDesk.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class KbDiscussionBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "kb_article_id",
                table: "tickets",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "comment_count",
                table: "kb_articles",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "common_issue_id",
                table: "kb_articles",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "occurrence_count",
                table: "kb_articles",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "solution_count",
                table: "kb_articles",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "kb_solutions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    article_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    body = table.Column<string>(type: "nvarchar(max)", maxLength: 8000, nullable: false),
                    author_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    up_count = table.Column<int>(type: "int", nullable: false),
                    down_count = table.Column<int>(type: "int", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: false),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_kb_solutions", x => x.id);
                    table.ForeignKey(
                        name: "fk_kb_solutions_kb_articles_article_id",
                        column: x => x.article_id,
                        principalTable: "kb_articles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_kb_solutions_users_author_id",
                        column: x => x.author_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "kb_comments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    article_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    solution_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    body = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_kb_comments", x => x.id);
                    table.ForeignKey(
                        name: "fk_kb_comments_kb_articles_article_id",
                        column: x => x.article_id,
                        principalTable: "kb_articles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_kb_comments_kb_solutions_solution_id",
                        column: x => x.solution_id,
                        principalTable: "kb_solutions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_kb_comments_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "kb_solution_votes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    solution_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    is_up = table.Column<bool>(type: "bit", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_kb_solution_votes", x => x.id);
                    table.ForeignKey(
                        name: "fk_kb_solution_votes_kb_solutions_solution_id",
                        column: x => x.solution_id,
                        principalTable: "kb_solutions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_kb_solution_votes_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_tickets_kb_article_id",
                table: "tickets",
                column: "kb_article_id",
                filter: "[kb_article_id] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_kb_articles_common_issue_id",
                table: "kb_articles",
                column: "common_issue_id");

            migrationBuilder.CreateIndex(
                name: "ix_kb_comments_article_id_created_at",
                table: "kb_comments",
                columns: new[] { "article_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_kb_comments_solution_id",
                table: "kb_comments",
                column: "solution_id");

            migrationBuilder.CreateIndex(
                name: "ix_kb_comments_user_id_created_at",
                table: "kb_comments",
                columns: new[] { "user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_kb_solution_votes_solution_id_user_id",
                table: "kb_solution_votes",
                columns: new[] { "solution_id", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_kb_solution_votes_user_id",
                table: "kb_solution_votes",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_kb_solutions_article_id",
                table: "kb_solutions",
                column: "article_id");

            migrationBuilder.CreateIndex(
                name: "ix_kb_solutions_author_id",
                table: "kb_solutions",
                column: "author_id");

            migrationBuilder.AddForeignKey(
                name: "fk_kb_articles_common_issues_common_issue_id",
                table: "kb_articles",
                column: "common_issue_id",
                principalTable: "common_issues",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_tickets_kb_articles_kb_article_id",
                table: "tickets",
                column: "kb_article_id",
                principalTable: "kb_articles",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_kb_articles_common_issues_common_issue_id",
                table: "kb_articles");

            migrationBuilder.DropForeignKey(
                name: "fk_tickets_kb_articles_kb_article_id",
                table: "tickets");

            migrationBuilder.DropTable(
                name: "kb_comments");

            migrationBuilder.DropTable(
                name: "kb_solution_votes");

            migrationBuilder.DropTable(
                name: "kb_solutions");

            migrationBuilder.DropIndex(
                name: "ix_tickets_kb_article_id",
                table: "tickets");

            migrationBuilder.DropIndex(
                name: "ix_kb_articles_common_issue_id",
                table: "kb_articles");

            migrationBuilder.DropColumn(
                name: "kb_article_id",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "comment_count",
                table: "kb_articles");

            migrationBuilder.DropColumn(
                name: "common_issue_id",
                table: "kb_articles");

            migrationBuilder.DropColumn(
                name: "occurrence_count",
                table: "kb_articles");

            migrationBuilder.DropColumn(
                name: "solution_count",
                table: "kb_articles");
        }
    }
}
