using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ServiceDesk.Application.Features.Ai;

namespace ServiceDesk.Infrastructure.Ai;

/// <summary>Analyses tickets queued by <see cref="TicketAnalysisQueue"/>, one at a time, each in its own scope.</summary>
public sealed class TicketAnalysisWorker(TicketAnalysisQueue queue, IServiceScopeFactory scopes, ILogger<TicketAnalysisWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var ticketId in queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ITicketAssistant>().AnalyzeNewTicketAsync(ticketId, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Background analysis failed for ticket {TicketId}", ticketId);
            }
        }
    }
}
