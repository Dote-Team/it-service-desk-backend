using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;
using ServiceDesk.Domain.Services;

namespace ServiceDesk.Application.Features.Ai;

public record KbAskRequest(string Question);

public class KbAskRequestValidator : AbstractValidator<KbAskRequest>
{
    public KbAskRequestValidator() => RuleFor(x => x.Question).NotEmpty().WithMessage("اكتب سؤالك.").MaximumLength(2000);
}

/// <param name="SuggestionId">Send it back to /resolved or /not-helpful to say whether the answer helped.</param>
public record KbAssistantAnswer(Guid SuggestionId, Guid ArticleId, string Title, string Excerpt, string? SourceTicketNumber, double Confidence);

/// <param name="Semantic">True when answers were found by meaning (the local model); false with the statistical fallback.</param>
public record KbAssistantResponse(IReadOnlyList<KbAssistantAnswer> Answers, bool Semantic);

public interface IKnowledgeAssistant
{
    /// <summary>"المساعد الذكي — اسأل قبل أن تفتح بلاغاً": answers from approved articles, with their source ticket.</summary>
    Task<KbAssistantResponse> AskAsync(KbAskRequest request, CancellationToken ct);

    /// <summary>"حُلّت المشكلة — لا حاجة للبلاغ".</summary>
    Task MarkResolvedAsync(Guid suggestionId, CancellationToken ct);

    Task MarkNotHelpfulAsync(Guid suggestionId, CancellationToken ct);

    /// <summary>
    /// Published articles that answer the text, best first, each with its confidence (0–1). Used by the assistant, the
    /// "before you submit" suggestions, search and the technician's article suggestions.
    /// </summary>
    /// <param name="precise">Re-read the closest candidates with the reranker (when installed): more accurate, ~1 s on the
    /// CPU. For an explicit question or background analysis — never for search-as-you-type.</param>
    Task<IReadOnlyList<(Guid ArticleId, double Score)>> RankArticlesAsync(string text, int take, CancellationToken ct, bool precise = false);

    /// <summary>What ranked them, recorded with the suggestions ("embedder" or "embedder+reranker").</summary>
    string ModelName { get; }
}

/// <summary>
/// Requester-facing answers come only from published (manager-approved) articles — never from other people's
/// tickets — so nothing personal leaks. Every answer shown is recorded in ai_suggestions with its outcome
/// (resolved without a ticket, not helpful, or a ticket was opened anyway).
/// </summary>
public class KnowledgeAssistant(IAppDbContext db, ICurrentUser me, EmbeddingStore store, IOptions<AiOptions> options, TimeProvider clock,
    ServiceDesk.Application.Features.Knowledge.KbStats stats, ITextReranker reranker, IMemoryCache cache, EmbeddingIndexState index)
    : IKnowledgeAssistant
{
    private const int MaxAnswers = 3;
    private static readonly TimeSpan RerankedFor = TimeSpan.FromMinutes(10);
    private static SemaphoreSlim? _rerankSlots;

    public string ModelName => reranker.IsEnabled ? $"{store.Embedder.Model}+{reranker.Model}" : store.Embedder.Model;

    /// <summary>Question→article level: the embedder's (0.85 for the local model) unless Ai:AnswerThreshold overrides it.</summary>
    private double AnswerThreshold => store.Embedder.IsSemantic
        ? options.Value.AnswerThreshold ?? store.Embedder.Scale.Answer
        : store.Embedder.Scale.Answer;

    public async Task<KbAssistantResponse> AskAsync(KbAskRequest request, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var question = request.Question.Trim();
        var ranked = await RankArticlesAsync(question, MaxAnswers, ct, precise: true);
        var ids = ranked.Select(r => r.ArticleId).ToList();
        var articles = await db.KbArticles.AsNoTracking()
            .Where(a => ids.Contains(a.Id) && a.Status == KbArticleStatus.Published)
            .Select(a => new { a.Id, a.Title, a.Body, Source = a.SourceTicket != null ? a.SourceTicket.TicketNumber : null })
            .ToDictionaryAsync(a => a.Id, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        var answers = new List<KbAssistantAnswer>();
        foreach (var (articleId, score) in ranked)
        {
            if (!articles.TryGetValue(articleId, out var article)) continue;
            var confidence = score;
            var suggestion = new AiSuggestion
            {
                UserId = userId,
                QueryText = question.Length > 2000 ? question[..2000] : question,
                SuggestionType = AiSuggestionType.KnowledgeAnswer,
                SuggestedValue = JsonSerializer.Serialize(new SuggestionPayload(article.Title, null)),
                SourceArticleId = article.Id,
                Confidence = Math.Round((decimal)confidence, 4),
                ModelName = ModelName,
                Outcome = AiSuggestionOutcome.Pending,
                CreatedAt = now,
            };
            db.AiSuggestions.Add(suggestion);
            answers.Add(new KbAssistantAnswer(suggestion.Id, article.Id, article.Title,
                article.Body.Length > 300 ? article.Body[..300] + "…" : article.Body, article.Source, Math.Round(confidence, 3)));
        }
        await db.SaveChangesAsync(ct);
        return new KbAssistantResponse(answers, store.Embedder.IsSemantic);
    }

    public Task MarkResolvedAsync(Guid suggestionId, CancellationToken ct) => DecideAsync(suggestionId, AiSuggestionOutcome.Deflected, ct);

    public Task MarkNotHelpfulAsync(Guid suggestionId, CancellationToken ct) => DecideAsync(suggestionId, AiSuggestionOutcome.Rejected, ct);

    public async Task<IReadOnlyList<(Guid ArticleId, double Score)>> RankArticlesAsync(string text, int take, CancellationToken ct,
        bool precise = false)
    {
        await store.IndexMissingInlineAsync(EmbeddingSource.KbArticle, ct);
        var query = store.EmbedQuestion(text);
        var scale = store.Embedder.Scale;
        var byVector = (await store.LoadAsync(EmbeddingSource.KbArticle, ct))
            .Select(kv => (ArticleId: kv.Key, Cosine: VectorMath.Cosine(query, kv.Value)));

        if (!precise || !reranker.IsEnabled)
        {
            var threshold = AnswerThreshold;
            return byVector.Where(x => x.Cosine >= threshold)
                .OrderByDescending(x => x.Cosine).Take(take)
                .Select(x => (x.ArticleId, scale.Confidence(x.Cosine))).ToList();
        }

        // Two stages: the vectors pick the few closest articles (fast, over all of them), then the reranker reads the
        // question with each one and decides which really answer it (slower, so only those few — even when a search asks
        // for more: the rest of its list comes from word matching).
        var candidates = byVector.Where(x => x.Cosine >= scale.Floor)
            .OrderByDescending(x => x.Cosine).Take(Math.Max(1, options.Value.RerankCandidates))
            .Select(x => x.ArticleId).ToList();
        var texts = await ArticleTextsAsync(ct);
        candidates = candidates.Where(texts.ContainsKey).ToList();
        if (candidates.Count == 0) return [];

        var question = IraqiDialect.Normalize(text);
        var key = $"rerank:{reranker.Model}:{index.ArticlesVersion}:{string.Join(',', candidates)}:{question}";
        if (!cache.TryGetValue(key, out float[]? scores))
        {
            // A few rerankings at a time (each uses several cores); when the server is busy, answer from the vectors.
            var slots = LazyInitializer.EnsureInitialized(ref _rerankSlots, () => new SemaphoreSlim(Math.Max(1, options.Value.RerankConcurrency)));
            if (!await slots.WaitAsync(options.Value.RerankWaitMs, ct))
                return await RankArticlesAsync(text, take, ct, precise: false);
            try
            {
                scores = reranker.Score(question, candidates.Select(id => texts[id]).ToList());
            }
            finally
            {
                slots.Release();
            }
            cache.Set(key, scores, new MemoryCacheEntryOptions { SlidingExpiration = RerankedFor });
        }
        return candidates.Select((id, i) => (ArticleId: id, Raw: (double)scores![i]))
            .Where(x => x.Raw >= reranker.AnswerLevel)
            .OrderByDescending(x => x.Raw).Take(take)
            .Select(x => (x.ArticleId, reranker.Confidence(x.Raw))).ToList();
    }

    /// <summary>What the reranker reads of each published article: its title and the start of its body.</summary>
    private async Task<IReadOnlyDictionary<Guid, string>> ArticleTextsAsync(CancellationToken ct) =>
        (await cache.GetOrCreateAsync($"kb:rerank-texts:{index.ArticlesVersion}", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
            var rows = await db.KbArticles.AsNoTracking().Where(a => a.Status == KbArticleStatus.Published)
                .Select(a => new { a.Id, a.Title, Body = a.Body.Length > 1000 ? a.Body.Substring(0, 1000) : a.Body })
                .ToListAsync(ct);
            return (IReadOnlyDictionary<Guid, string>)rows.ToDictionary(a => a.Id, a => a.Title + "\n" + a.Body);
        }))!;

    /// <summary>Only the person who asked can say whether the answer helped.</summary>
    private async Task DecideAsync(Guid suggestionId, AiSuggestionOutcome outcome, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var suggestion = await db.AiSuggestions.FirstOrDefaultAsync(s => s.Id == suggestionId && s.UserId == userId
                && s.SuggestionType == AiSuggestionType.KnowledgeAnswer, ct)
            ?? throw new NotFoundException("الاقتراح", suggestionId);
        if (suggestion.Outcome != AiSuggestionOutcome.Pending)
            throw new ConflictException("سُجّلت نتيجة هذه الإجابة مسبقاً.", "already_decided");
        suggestion.Outcome = outcome;
        suggestion.DecidedById = userId;
        await db.SaveChangesAsync(ct);
        // Solved by the article without a ticket: one more occurrence of its problem.
        if (outcome == AiSuggestionOutcome.Deflected && suggestion.SourceArticleId is { } articleId)
            await stats.RefreshAsync([articleId], ct);
    }
}
