using Microsoft.Extensions.Logging;
using ServiceDesk.Domain.Entities;

namespace ServiceDesk.Application.Features.Ai;

public record IndexResult(int Tickets, int Articles);

public interface IEmbeddingIndexer
{
    Task<IndexResult> RunAsync(CancellationToken ct);
}

/// <summary>
/// Background catch-up (Hangfire "ai-index"): vectors for tickets created before the feature or by bulk imports,
/// for articles published or edited since the last run, and removal for articles no longer published.
/// New tickets are indexed the moment they are created.
/// </summary>
public class EmbeddingIndexer(EmbeddingStore store, ILogger<EmbeddingIndexer> logger) : IEmbeddingIndexer
{
    /// <summary>~5 ms per text with the local model, so one run stays within a few seconds.</summary>
    public const int BatchSize = 2000;

    public async Task<IndexResult> RunAsync(CancellationToken ct)
    {
        var result = new IndexResult(
            await store.IndexMissingAsync(EmbeddingSource.Ticket, BatchSize, ct),
            await store.IndexMissingAsync(EmbeddingSource.KbArticle, BatchSize, ct));
        if (result.Tickets + result.Articles > 0)
            logger.LogInformation("AI index ({Model}): {Tickets} tickets, {Articles} articles", store.Embedder.Model, result.Tickets, result.Articles);
        return result;
    }
}
