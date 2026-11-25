using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServiceDesk.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Data only: removes the Tier1 ("فني خدمة أول") and Tier2 ("فني متقدم") roles. Their users move to
    /// Tier3 ("أخصائي الأنظمة"), which now handles every support level; open tickets drop back to level 1.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261027120000_MergeTiersIntoSystemsSpecialist")]
    public partial class MergeTiersIntoSystemsSpecialist : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DECLARE @tier3 uniqueidentifier = (SELECT id FROM roles WHERE normalized_name = N'TIER3');
                IF @tier3 IS NOT NULL
                BEGIN
                    INSERT INTO user_roles (user_id, role_id)
                    SELECT DISTINCT ur.user_id, @tier3
                    FROM user_roles ur
                    JOIN roles r ON r.id = ur.role_id
                    WHERE r.normalized_name IN (N'TIER1', N'TIER2')
                      AND NOT EXISTS (SELECT 1 FROM user_roles x WHERE x.user_id = ur.user_id AND x.role_id = @tier3);
                END;

                DELETE ur FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE r.normalized_name IN (N'TIER1', N'TIER2');
                DELETE rc FROM role_claims rc JOIN roles r ON r.id = rc.role_id WHERE r.normalized_name IN (N'TIER1', N'TIER2');
                DELETE FROM roles WHERE normalized_name IN (N'TIER1', N'TIER2');

                UPDATE t SET current_tier = 1
                FROM tickets t JOIN ticket_statuses s ON s.id = t.status_id
                WHERE s.is_closed = 0 AND t.current_tier <> 1;

                UPDATE escalation_reasons SET name = N'يحتاج فريقاً مختصاً'
                WHERE name = N'خارج نطاق المستوى الأول'
                  AND NOT EXISTS (SELECT 1 FROM escalation_reasons WHERE name = N'يحتاج فريقاً مختصاً');

                UPDATE system_settings SET description = N'أقصى زمن لمحاولة الحل قبل التصعيد (دقائق)'
                WHERE [key] = N'Sla.Tier1MaxMinutes';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Not reversible: which users were Tier1 or Tier2 is not kept.
        }
    }
}
