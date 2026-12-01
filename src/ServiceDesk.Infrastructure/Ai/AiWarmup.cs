using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ServiceDesk.Application.Features.Ai;
using ServiceDesk.Application.Features.Knowledge;
using ServiceDesk.Domain.Entities;

namespace ServiceDesk.Infrastructure.Ai;

/// <summary>
/// Loads the model (~1 s), runs one embedding (JIT + ONNX graph) and reads the vectors into memory right after start,
/// in the background, so the first question a user asks is answered at normal speed.
/// </summary>
public sealed class AiWarmup(IServiceScopeFactory scopes, ILogger<AiWarmup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield(); // don't hold up the host start
        try
        {
            var started = TimeProvider.System.GetTimestamp();
            using var scope = scopes.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<EmbeddingStore>();
            store.Embedder.Embed("الطابعة لا تطبع", TextRole.Query);
            scope.ServiceProvider.GetRequiredService<ITextReranker>().Score("الطابعة لا تطبع", ["الطابعة لا تطبع والمستندات عالقة"]);
            var articles = (await store.LoadAsync(EmbeddingSource.KbArticle, stoppingToken)).Count;
            var tickets = (await store.LoadAsync(EmbeddingSource.Ticket, stoppingToken)).Count;
            // One real suggestion: compiles its queries and fills the in-memory copy of the published articles.
            await scope.ServiceProvider.GetRequiredService<IKnowledgeService>()
                .SuggestAsync(new KbSuggestRequest("الطابعة لا تطبع"), stoppingToken);
            logger.LogInformation("Smart features warm: {Model}, {Articles} article and {Tickets} ticket vectors in memory ({Ms} ms).",
                store.Embedder.Model, articles, tickets, (int)TimeProvider.System.GetElapsedTime(started).TotalMilliseconds);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Not fatal: the same work happens on the first request instead.
            logger.LogWarning(ex, "Smart features warm-up failed; the first request will load the model.");
        }
    }
}
