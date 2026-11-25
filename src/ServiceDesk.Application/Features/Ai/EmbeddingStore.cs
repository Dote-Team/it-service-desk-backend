using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;
using ServiceDesk.Domain.Services;

namespace ServiceDesk.Application.Features.Ai;

/// <summary>
/// Process-wide bookkeeping for <see cref="EmbeddingStore"/> (singleton): one loader at a time for the in-memory
/// vectors, and when request paths last looked for unindexed items.
/// </summary>
public sealed class EmbeddingIndexState
{
    private readonly ConcurrentDictionary<EmbeddingSource, long> _lastCheck = new();
    private long _articlesVersion;

    public SemaphoreSlim LoadLock { get; } = new(1, 1);

    /// <summary>Bumped whenever published articles change, so in-memory copies of them are rebuilt.</summary>
    public long ArticlesVersion => Interlocked.Read(ref _articlesVersion);

    /// <summary>True when the inline check is due (and claims it); <see cref="Changed"/> makes it due at once.</summary>
    public bool TryClaimCheck(EmbeddingSource source, TimeSpan every, long nowTicks)
    {
        var last = _lastCheck.GetOrAdd(source, long.MinValue);
        return (last == long.MinValue || nowTicks - last >= every.Ticks) && _lastCheck.TryUpdate(source, nowTicks, last);
    }

    /// <summary>Something was published, edited or archived through the API: the next search indexes it straight away.</summary>
    public void Changed(EmbeddingSource source)
    {
        _lastCheck[source] = long.MinValue;
        if (source == EmbeddingSource.KbArticle) Interlocked.Increment(ref _articlesVersion);
    }
}

/// <summary>
/// Meaning vectors of tickets and published articles: computed with <see cref="ITextEmbedder"/>, stored in
/// text_embeddings, and kept resident in memory per kind (~1.5 KB each: 75 MB for 50,000 tickets). Every write in this
/// process updates the in-memory copy, so it is read once instead of again every few minutes (~1–2 s at 50k).
/// </summary>
public class EmbeddingStore(
    IAppDbContext db, ITextEmbedder embedder, IMemoryCache cache, IOptions<AiOptions> options, EmbeddingIndexState state, TimeProvider clock)
{
    private static readonly TimeSpan QuestionVectorFor = TimeSpan.FromMinutes(10);

    public ITextEmbedder Embedder => embedder;

    /// <summary>The problem as the requester described it (what similar tickets are matched on).</summary>
    public static string TicketText(string title, string description) =>
        string.Join('\n', new[] { title, description }.Where(s => !string.IsNullOrWhiteSpace(s)));

    public static string ArticleText(string title, string body) => title + "\n" + (body.Length > 2000 ? body[..2000] : body);

    /// <summary>Tickets are compared with tickets (symmetric: query/query); articles are documents (passages).</summary>
    private static TextRole RoleOf(EmbeddingSource source) => source == EmbeddingSource.KbArticle ? TextRole.Passage : TextRole.Query;

    /// <summary>
    /// A requester's question as a vector: Iraqi wording is mapped to standard words first (<see cref="IraqiDialect"/>),
    /// and a repeated question (search-as-you-type) reuses its vector.
    /// </summary>
    public float[] EmbedQuestion(string text)
    {
        var normalized = IraqiDialect.Normalize(text);
        return cache.GetOrCreate($"question-vector:{embedder.Model}:{normalized}", e =>
        {
            e.SlidingExpiration = QuestionVectorFor;
            return embedder.Embed(normalized, TextRole.Query);
        })!;
    }

    public async Task<IReadOnlyDictionary<Guid, float[]>> LoadAsync(EmbeddingSource source, CancellationToken ct) =>
        await CachedAsync(source, ct);

    /// <summary>Computes and saves the vector of one item (insert or replace).</summary>
    public async Task<float[]> UpsertAsync(EmbeddingSource source, Guid id, string text, CancellationToken ct)
    {
        var vector = embedder.Embed(text, RoleOf(source));
        var model = embedder.Model;
        var row = await db.TextEmbeddings.FirstOrDefaultAsync(e => e.SourceType == source && e.SourceId == id && e.Model == model, ct);
        if (row is null) db.TextEmbeddings.Add(row = new TextEmbedding { SourceType = source, SourceId = id, Model = model });
        row.Vector = VectorMath.ToBytes(vector);
        row.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);

        if (cache.TryGetValue(Key(source), out ConcurrentDictionary<Guid, float[]>? cached)) cached![id] = vector;
        return vector;
    }

    /// <summary>
    /// Indexes items that have no (or an outdated) vector, newest first, up to <paramref name="limit"/>; drops vectors
    /// of articles that are no longer published. Returns how many vectors were written.
    /// </summary>
    public async Task<int> IndexMissingAsync(EmbeddingSource source, int limit, CancellationToken ct)
    {
        var model = embedder.Model;
        List<(Guid Id, string Text)> work;
        if (source == EmbeddingSource.Ticket)
        {
            work = (await db.Tickets.AsNoTracking()
                    .Where(t => !db.TextEmbeddings.Any(e => e.SourceType == EmbeddingSource.Ticket && e.SourceId == t.Id && e.Model == model))
                    .OrderByDescending(t => t.CreatedAt).Take(limit)
                    .Select(t => new { t.Id, t.Title, t.Description })
                    .ToListAsync(ct))
                .Select(t => (t.Id, TicketText(t.Title, t.Description))).ToList();
        }
        else
        {
            var stale = await db.TextEmbeddings
                .Where(e => e.SourceType == EmbeddingSource.KbArticle && e.Model == model
                            && !db.KbArticles.Any(a => a.Id == e.SourceId && a.Status == KbArticleStatus.Published))
                .Select(e => e.SourceId).ToListAsync(ct);
            if (stale.Count > 0)
            {
                await db.TextEmbeddings.Where(e => e.SourceType == EmbeddingSource.KbArticle && stale.Contains(e.SourceId)).ExecuteDeleteAsync(ct);
                if (cache.TryGetValue(Key(source), out ConcurrentDictionary<Guid, float[]>? cachedArticles))
                    foreach (var id in stale) cachedArticles!.TryRemove(id, out _);
            }

            work = (await db.KbArticles.AsNoTracking()
                    .Where(a => a.Status == KbArticleStatus.Published && !db.TextEmbeddings.Any(e =>
                        e.SourceType == EmbeddingSource.KbArticle && e.SourceId == a.Id && e.Model == model
                        && e.UpdatedAt >= (a.UpdatedAt ?? a.CreatedAt)))
                    .OrderByDescending(a => a.UpdatedAt ?? a.CreatedAt).Take(limit)
                    .Select(a => new { a.Id, a.Title, a.Body })
                    .ToListAsync(ct))
                .Select(a => (a.Id, ArticleText(a.Title, a.Body))).ToList();
        }
        if (work.Count == 0) return 0;

        var ids = work.Select(w => w.Id).ToList();
        var existing = await db.TextEmbeddings.Where(e => e.SourceType == source && e.Model == model && ids.Contains(e.SourceId))
            .ToDictionaryAsync(e => e.SourceId, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var computed = new List<(Guid Id, float[] Vector)>(work.Count);
        foreach (var (id, text) in work)
        {
            var vector = embedder.Embed(text, RoleOf(source));
            if (!existing.TryGetValue(id, out var row))
                db.TextEmbeddings.Add(row = new TextEmbedding { SourceType = source, SourceId = id, Model = model });
            row.Vector = VectorMath.ToBytes(vector);
            row.UpdatedAt = now;
            computed.Add((id, vector));
        }
        await db.SaveChangesAsync(ct);

        if (cache.TryGetValue(Key(source), out ConcurrentDictionary<Guid, float[]>? cached))
            foreach (var (id, vector) in computed) cached![id] = vector;
        return computed.Count;
    }

    /// <summary>
    /// Inline indexing bound used by request paths, at most every <see cref="AiOptions.InlineIndexEverySeconds"/>, so a busy
    /// search box doesn't run the "what is unindexed" queries on every keystroke (the index job does the rest).
    /// </summary>
    public Task<int> IndexMissingInlineAsync(EmbeddingSource source, CancellationToken ct) =>
        state.TryClaimCheck(source, TimeSpan.FromSeconds(options.Value.InlineIndexEverySeconds), clock.GetUtcNow().UtcTicks)
            ? IndexMissingAsync(source, options.Value.InlineIndexLimit, ct)
            : Task.FromResult(0);

    private async Task<ConcurrentDictionary<Guid, float[]>> CachedAsync(EmbeddingSource source, CancellationToken ct)
    {
        var key = Key(source);
        if (cache.TryGetValue(key, out ConcurrentDictionary<Guid, float[]>? hit)) return hit!;

        // One loader at a time: concurrent first requests wait for it instead of each reading the whole table.
        await state.LoadLock.WaitAsync(ct);
        try
        {
            if (cache.TryGetValue(key, out hit)) return hit!;
            var model = embedder.Model;
            var rows = await db.TextEmbeddings.AsNoTracking()
                .Where(e => e.SourceType == source && e.Model == model)
                .Select(e => new { e.SourceId, e.Vector })
                .ToListAsync(ct);
            var loaded = new ConcurrentDictionary<Guid, float[]>(rows.Select(r =>
                new KeyValuePair<Guid, float[]>(r.SourceId, VectorMath.FromBytes(r.Vector))));
            cache.Set(key, loaded, new MemoryCacheEntryOptions { Priority = CacheItemPriority.NeverRemove });
            return loaded;
        }
        finally
        {
            state.LoadLock.Release();
        }
    }

    private string Key(EmbeddingSource source) => $"vectors:{source}:{embedder.Model}";
}
