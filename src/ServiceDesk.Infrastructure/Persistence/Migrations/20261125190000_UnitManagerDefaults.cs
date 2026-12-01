using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServiceDesk.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The unit manager role came from an older role and missed part of its defaults (RoleCatalog): approving, submitting
    /// and receiving handovers, and managing field visits. Adds only what is missing; nothing is taken away.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261125190000_UnitManagerDefaults")]
    public partial class UnitManagerDefaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("EXEC(N'" + """
                INSERT INTO role_permissions (role_id, permission_id, granted_by_id, granted_at)
                SELECT r.id, p.id, NULL, SYSUTCDATETIME()
                  FROM roles r CROSS JOIN permissions p
                 WHERE r.normalized_name = N'UNITMANAGER'
                   AND p.code IN (N'Handovers.Approve', N'Handovers.Submit', N'Handovers.Receive', N'FieldVisits.Manage')
                   AND NOT EXISTS (SELECT 1 FROM role_permissions x WHERE x.role_id = r.id AND x.permission_id = p.id);
                """.Replace("'", "''") + "');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
