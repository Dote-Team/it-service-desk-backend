using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;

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

    /// <summary>Published articles ranked by meaning (for search and "before you submit" suggestions).</summary>
    Task<IReadOnlyList<(Guid ArticleId, double Score)>> RankArticlesAsync(string text, int take, CancellationToken ct);
}

/// <summary>
/// Requester-facing answers come only from published (manager-approved) articles — never from other people's
/// tickets — so nothing personal leaks. Every answer shown is recorded in ai_suggestions with its outcome
/// (resolved without a ticket, not helpful, or a ticket was opened anyway).
/// </summary>
public class KnowledgeAssistant(IAppDbContext db, ICurrentUser me, EmbeddingStore store, IOptions<AiOptions> options, TimeProvider clock)
    : IKnowledgeAssistant
{
    private const int MaxAnswers = 3;

    /// <summary>Question→article level: the embedder's (0.85 for the local model) unless Ai:AnswerThreshold overrides it.</summary>
    private double AnswerThreshold => store.Embedder.IsSemantic
        ? options.Value.AnswerThreshold ?? store.Embedder.Scale.Answer
        : store.Embedder.Scale.Answer;

    public async Task<KbAssistantResponse> AskAsync(KbAskRequest request, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var question = request.Question.Trim();
        var ranked = await RankArticlesAsync(question, MaxAnswers, ct);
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
            var confidence = store.Embedder.Scale.Confidence(score);
            var suggestion = new AiSuggestion
            {
                UserId = userId,
                QueryText = question.Length > 2000 ? question[..2000] : question,
                SuggestionType = AiSuggestionType.KnowledgeAnswer,
                SuggestedValue = JsonSerializer.Serialize(new SuggestionPayload(article.Title, null)),
                SourceArticleId = article.Id,
                Confidence = Math.Round((decimal)confidence, 4),
                ModelName = store.Embedder.Model,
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

    public async Task<IReadOnlyList<(Guid ArticleId, double Score)>> RankArticlesAsync(string text, int take, CancellationToken ct)
    {
        await store.IndexMissingInlineAsync(EmbeddingSource.KbArticle, ct);
        var query = store.EmbedQuestion(text);
        var threshold = AnswerThreshold;
        return (await store.LoadAsync(EmbeddingSource.KbArticle, ct))
            .Select(kv => (ArticleId: kv.Key, Score: VectorMath.Cosine(query, kv.Value)))
            .Where(x => x.Score >= threshold)
            .OrderByDescending(x => x.Score).Take(take).ToList();
    }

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
    }
}
