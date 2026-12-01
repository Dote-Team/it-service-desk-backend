using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServiceDesk.Infrastructure.Persistence.Migrations
{
    /// <summary>Account lockout is switched off (owner's decision): every account is unlocked and no longer lockable.</summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261126090000_DisableAccountLockout")]
    public partial class DisableAccountLockout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE users SET lockout_enabled = 0, lockout_end = NULL, access_failed_count = 0;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE users SET lockout_enabled = 1;");
        }
    }
}
