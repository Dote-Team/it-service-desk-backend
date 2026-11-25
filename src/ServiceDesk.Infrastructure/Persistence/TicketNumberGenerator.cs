using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using ServiceDesk.Application.Common;

namespace ServiceDesk.Infrastructure.Persistence;

/// <summary>Uses a SQL Server SEQUENCE: unique and gap-tolerant even under concurrent ticket creation.</summary>
public class TicketNumberGenerator(AppDbContext db) : ITicketNumberGenerator
{
    public async Task<string> NextAsync(CancellationToken ct)
    {
        // Executed as a plain command: EF's SqlQuery wraps SQL in a sub-query, where NEXT VALUE FOR is not allowed.
        var connection = db.Database.GetDbConnection();
        var openedHere = connection.State != System.Data.ConnectionState.Open;
        if (openedHere) await connection.OpenAsync(ct);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT NEXT VALUE FOR [{AppDbContext.TicketNumberSequence}]";
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            var value = await command.ExecuteScalarAsync(ct);
            return Convert.ToInt32(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
        }
        finally
        {
            if (openedHere) await connection.CloseAsync();
        }
    }
}
