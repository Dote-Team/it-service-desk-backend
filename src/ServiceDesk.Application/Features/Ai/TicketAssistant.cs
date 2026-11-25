using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Auth;
using ServiceDesk.Application.Features.Tickets;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;
using ServiceDesk.Domain.Services;

namespace ServiceDesk.Application.Features.Ai;

/// <summary>
/// A suggestion shown to the technician. <see cref="Value"/> is what accepting applies (category / priority id,
/// original ticket number, or solution text); <see cref="Label"/> is how to show it.
/// </summary>
public record AiSuggestionDto(
    Guid Id,
    AiSuggestionType Type,
    string Value,
    string Label,
    double? Confidence,
    string? Reason,
    TicketRef? SourceTicket,
    NamedRef? SourceArticle,
    AiSuggestionOutcome Outcome,
    string? Model,
    DateTime CreatedAt);

/// <summary>Stored in ai_suggestions.suggested_value.</summary>
internal sealed record SuggestionPayload(string Value, string? Reason);

public interface ITicketAssistant
{
    /// <summary>Indexes a new ticket and records its suggestions. Never fails the caller: problems are logged.</summary>
    Task AnalyzeNewTicketAsync(Guid ticketId, CancellationToken ct);

    Task<IReadOnlyList<AiSuggestionDto>> GetForTicketAsync(Guid ticketId, CancellationToken ct);

    /// <summary>"القرار للفني": the technician accepts — category / priority / duplicate are applied with the usual rules.</summary>
    Task<AiSuggestionDto> AcceptAsync(Guid ticketId, Guid suggestionId, CancellationToken ct);

    Task<AiSuggestionDto> RejectAsync(Guid ticketId, Guid suggestionId, CancellationToken ct);
}

/// <summary>
/// Phase one of "الميزات الذكية" for the support team: suggests the category and priority, solutions that worked on
/// similar tickets (with their source), and the open ticket a new one duplicates. It suggests; the technician decides.
/// </summary>
public class TicketAssistant(
    IAppDbContext db,
    ICurrentUser me,
    EmbeddingStore store,
    ITicketCommandService commands,
    TicketWorkbench w,
    IMemoryCache cache,
    IOptions<AiOptions> options,
    ILogger<TicketAssistant> logger) : ITicketAssistant
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private const int MaxSolutions = 3, MaxArticles = 2, Neighbours = 30;

    private ITextEmbedder Embedder => store.Embedder;

    private SimilarityScale Scale => Embedder.IsSemantic
        ? Embedder.Scale with
        {
            Related = options.Value.RelatedThreshold ?? Embedder.Scale.Related,
            Duplicate = options.Value.DuplicateThreshold ?? Embedder.Scale.Duplicate,
        }
        : Embedder.Scale;

    public async Task AnalyzeNewTicketAsync(Guid ticketId, CancellationToken ct)
    {
        try
        {
            await AnalyzeAsync(ticketId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The ticket is already saved; suggestions are a help, never a reason to fail its creation.
            logger.LogWarning(ex, "Smart suggestions failed for ticket {TicketId}", ticketId);
        }
    }

    public async Task<IReadOnlyList<AiSuggestionDto>> GetForTicketAsync(Guid ticketId, CancellationToken ct)
    {
        await w.EnsureInScopeAsync(ticketId, ct);
        // Tickets from before the feature (or whose analysis failed) are analysed on first view.
        if (!await HasSuggestionsAsync(ticketId, ct)) await AnalyzeAsync(ticketId, ct);

        var rows = await TicketSuggestions(ticketId).AsNoTracking()
            .OrderBy(s => s.SuggestionType).ThenByDescending(s => s.Confidence)
            .ToListAsync(ct);
        return await ToDtosAsync(rows, ct);
    }

    public Task<AiSuggestionDto> AcceptAsync(Guid ticketId, Guid suggestionId, CancellationToken ct) =>
        DecideAsync(ticketId, suggestionId, accept: true, ct);

    public Task<AiSuggestionDto> RejectAsync(Guid ticketId, Guid suggestionId, CancellationToken ct) =>
        DecideAsync(ticketId, suggestionId, accept: false, ct);

    // =====================================================================
    // Analysis
    // =====================================================================

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, SemaphoreSlim> Analysing = new();

    /// <summary>The background worker and a technician opening the suggestions may meet: one analyses, the other waits.</summary>
    private async Task AnalyzeAsync(Guid ticketId, CancellationToken ct)
    {
        var gate = Analysing.GetOrAdd(ticketId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            await AnalyzeOnceAsync(ticketId, ct);
        }
        finally
        {
            gate.Release();
            Analysing.TryRemove(KeyValuePair.Create(ticketId, gate));
        }
    }

    private async Task AnalyzeOnceAsync(Guid ticketId, CancellationToken ct)
    {
        var ticket = await db.Tickets.AsNoTracking().Include(t => t.Priority)
            .FirstOrDefaultAsync(t => t.Id == ticketId, ct);
        if (ticket is null || await HasSuggestionsAsync(ticketId, ct)) return;

        var text = EmbeddingStore.TicketText(ticket.Title, ticket.Description);
        var vector = await store.UpsertAsync(EmbeddingSource.Ticket, ticket.Id, text, ct);
        await store.IndexMissingInlineAsync(EmbeddingSource.Ticket, ct);
        await store.IndexMissingInlineAsync(EmbeddingSource.KbArticle, ct);
        var scale = Scale;

        var neighbours = (await store.LoadAsync(EmbeddingSource.Ticket, ct))
            .Where(kv => kv.Key != ticket.Id)
            .Select(kv => (Id: kv.Key, Score: VectorMath.Cosine(vector, kv.Value)))
            .Where(x => x.Score >= scale.Related)
            .OrderByDescending(x => x.Score).Take(Neighbours).ToList();
        var ids = neighbours.Select(n => n.Id).ToList();
        var meta = await db.Tickets.AsNoTracking().Where(t => ids.Contains(t.Id))
            .Select(t => new Neighbour(t.Id, t.TicketNumber, t.CategoryId, t.PriorityId, t.ResolutionSummary, t.CreatedAt,
                t.DuplicateOfId, t.Status.IsClosed,
                db.TicketUpdates.Any(u => u.TicketId == t.Id && u.UpdateType == TicketUpdateType.PriorityChange)))
            .ToDictionaryAsync(n => n.Id, ct);
        var similar = neighbours.Where(n => meta.ContainsKey(n.Id)).Select(n => (Ticket: meta[n.Id], n.Score)).ToList();

        var suggestions = new List<AiSuggestion>();
        if (ticket.CategoryId is null && await SuggestCategoryAsync(ticket.Id, vector, similar, scale, ct) is { } category)
            suggestions.Add(category);
        if (await SuggestPriorityAsync(ticket, text, similar, scale, ct) is { } priority)
            suggestions.Add(priority);
        if (SuggestDuplicate(ticket, similar, scale) is { } duplicate)
            suggestions.Add(duplicate);
        suggestions.AddRange(SuggestSolutions(ticket.Id, similar, scale));
        suggestions.AddRange(await SuggestArticlesAsync(ticket.Id, text, ct));

        // The requester asked the assistant first and still opened a ticket: those answers didn't deflect it.
        var since = w.Now.AddHours(-2);
        var asked = await db.AiSuggestions.Where(s => s.UserId == ticket.RequesterId && s.TicketId == null
                && s.SuggestionType == AiSuggestionType.KnowledgeAnswer && s.Outcome == AiSuggestionOutcome.Pending && s.CreatedAt >= since)
            .ToListAsync(ct);
        foreach (var answer in asked)
        {
            answer.Outcome = AiSuggestionOutcome.TicketOpened;
            answer.TicketId = ticket.Id;
        }

        // "مستوى المشكلة يحدده نموذج الذكاء": the level is applied at once; the unit manager may change it afterwards.
        var level = suggestions.FirstOrDefault(s => s.SuggestionType == AiSuggestionType.Priority);
        if (level is not null) level.Outcome = AiSuggestionOutcome.Accepted;

        db.AiSuggestions.AddRange(suggestions);
        await db.SaveChangesAsync(ct);

        if (level is not null)
        {
            var payload = Payload(level);
            await commands.ApplyAiPriorityAsync(ticket.Id, Guid.Parse(payload.Value), payload.Reason ?? "تقدير النموذج", ct);
        }
    }

    private sealed record Neighbour(Guid Id, string Number, Guid? CategoryId, Guid PriorityId, string? Resolution, DateTime CreatedAt,
        Guid? DuplicateOfId, bool IsClosed, bool Classified);

    /// <summary>Categories of similar tickets, weighted by similarity; otherwise the closest category name.</summary>
    private async Task<AiSuggestion?> SuggestCategoryAsync(Guid ticketId, float[] vector,
        List<(Neighbour Ticket, double Score)> similar, SimilarityScale scale, CancellationToken ct)
    {
        var votes = similar.Where(s => s.Ticket.CategoryId is not null)
            .GroupBy(s => s.Ticket.CategoryId!.Value)
            .Select(g => (CategoryId: g.Key, Weight: g.Sum(x => scale.Confidence(x.Score)), Best: g.Max(x => x.Score), Source: g.MaxBy(x => x.Score).Ticket.Id))
            .OrderByDescending(v => v.Weight).ToList();
        var active = await db.Categories.AsNoTracking().Where(c => c.IsActive).Select(c => new { c.Id, c.Name }).ToListAsync(ct);

        if (votes.Count > 0 && active.Any(c => c.Id == votes[0].CategoryId))
        {
            var total = votes.Sum(v => v.Weight);
            var top = votes[0];
            var confidence = total == 0 ? 0 : top.Weight / total * scale.Confidence(top.Best);
            return New(ticketId, AiSuggestionType.Category, top.CategoryId.ToString(),
                "صُنّفت بلاغات مشابهة في هذه الفئة", confidence, sourceTicketId: top.Source);
        }

        // No classified history yet: compare the problem with the category names themselves.
        var names = active.Select(c => (c.Id, Score: VectorMath.Cosine(vector, CategoryVector(c.Id, c.Name)))).OrderByDescending(x => x.Score).ToList();
        return names.Count > 0 && names[0].Score >= scale.Related
            ? New(ticketId, AiSuggestionType.Category, names[0].Id.ToString(), "وصف المشكلة قريب من اسم هذه الفئة",
                scale.Confidence(names[0].Score) / 2)
            : null;
    }

    private float[] CategoryVector(Guid id, string name) =>
        cache.GetOrCreate($"category-vector:{Embedder.Model}:{id:N}:{name}", e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            return Embedder.Embed(name, TextRole.Passage);
        })!;

    /// <summary>The wording's urgency (P1/P2 cues) first; otherwise how similar classified tickets were prioritised.</summary>
    private async Task<AiSuggestion?> SuggestPriorityAsync(Ticket ticket, string text,
        List<(Neighbour Ticket, double Score)> similar, SimilarityScale scale, CancellationToken ct)
    {
        var priorities = await db.Priorities.AsNoTracking().ToListAsync(ct);
        if (UrgencyRules.Detect(text) is { } cue && priorities.FirstOrDefault(p => p.Code == cue.PriorityCode) is { } urgent
            && urgent.Level < ticket.Priority.Level)
        {
            return New(ticket.Id, AiSuggestionType.Priority, urgent.Id.ToString(), $"{cue.Reason} («{cue.MatchedPhrase}»)", 0.8);
        }

        var votes = similar.Where(s => s.Ticket.Classified)
            .GroupBy(s => s.Ticket.PriorityId)
            .Select(g => (PriorityId: g.Key, Weight: g.Sum(x => scale.Confidence(x.Score)), Best: g.Max(x => x.Score), Source: g.MaxBy(x => x.Score).Ticket.Id))
            .OrderByDescending(v => v.Weight).ToList();
        if (votes.Count == 0 || votes[0].PriorityId == ticket.PriorityId) return null;
        var total = votes.Sum(v => v.Weight);
        return New(ticket.Id, AiSuggestionType.Priority, votes[0].PriorityId.ToString(), "صُنّفت بلاغات مشابهة بهذه الأولوية",
            total == 0 ? 0 : votes[0].Weight / total * scale.Confidence(votes[0].Best), sourceTicketId: votes[0].Source);
    }

    /// <summary>"يربط البلاغات المكررة ببلاغ واحد": a very similar ticket still open and recent.</summary>
    private AiSuggestion? SuggestDuplicate(Ticket ticket, List<(Neighbour Ticket, double Score)> similar, SimilarityScale scale)
    {
        var since = ticket.CreatedAt.AddHours(-options.Value.DuplicateWindowHours);
        var original = similar
            .Where(s => !s.Ticket.IsClosed && s.Ticket.DuplicateOfId is null && s.Ticket.CreatedAt >= since
                        && s.Ticket.CreatedAt <= ticket.CreatedAt && s.Score >= scale.Duplicate)
            .OrderByDescending(s => s.Score).FirstOrDefault();
        return original.Ticket is null
            ? null
            : New(ticket.Id, AiSuggestionType.Duplicate, original.Ticket.Number, "بلاغ مفتوح مشابه جداً سُجّل قبله",
                scale.Confidence(original.Score), sourceTicketId: original.Ticket.Id);
    }

    /// <summary>"يقترح على الفني حلولاً نجحت سابقاً" — with the source ticket (slide 18: "المصدر: التذكرة #10307").</summary>
    private IEnumerable<AiSuggestion> SuggestSolutions(Guid ticketId, List<(Neighbour Ticket, double Score)> similar, SimilarityScale scale) =>
        similar.Where(s => !string.IsNullOrWhiteSpace(s.Ticket.Resolution))
            .OrderByDescending(s => s.Score)
            // The same fix applied on several tickets is one suggestion (from the most similar ticket), not several.
            .DistinctBy(s => ArabicText.Normalize(s.Ticket.Resolution))
            .Take(MaxSolutions)
            .Select(s => New(ticketId, AiSuggestionType.Solution, Excerpt(s.Ticket.Resolution!, 1000),
                $"الحل المطبّق على التذكرة المشابهة #{s.Ticket.Number}", scale.Confidence(s.Score), sourceTicketId: s.Ticket.Id));

    /// <summary>Articles are matched like a requester's question (Iraqi wording mapped, question→article level).</summary>
    private async Task<IEnumerable<AiSuggestion>> SuggestArticlesAsync(Guid ticketId, string text, CancellationToken ct)
    {
        var scale = Scale;
        var threshold = Embedder.IsSemantic ? options.Value.AnswerThreshold ?? Embedder.Scale.Answer : Embedder.Scale.Answer;
        var vector = store.EmbedQuestion(text);
        var top = (await store.LoadAsync(EmbeddingSource.KbArticle, ct))
            .Select(kv => (Id: kv.Key, Score: VectorMath.Cosine(vector, kv.Value)))
            .Where(x => x.Score >= threshold)
            .OrderByDescending(x => x.Score).Take(MaxArticles).ToList();
        var ids = top.Select(t => t.Id).ToList();
        var titles = await db.KbArticles.AsNoTracking().Where(a => ids.Contains(a.Id) && a.Status == KbArticleStatus.Published)
            .ToDictionaryAsync(a => a.Id, a => a.Title, ct);
        return top.Where(t => titles.ContainsKey(t.Id))
            .Select(t => New(ticketId, AiSuggestionType.Solution, titles[t.Id], "مقالة معرفة معتمدة تعالج مشكلة مشابهة",
                scale.Confidence(t.Score), sourceArticleId: t.Id));
    }

    private AiSuggestion New(Guid ticketId, AiSuggestionType type, string value, string reason, double confidence,
        Guid? sourceTicketId = null, Guid? sourceArticleId = null) => new()
    {
        TicketId = ticketId,
        SuggestionType = type,
        SuggestedValue = JsonSerializer.Serialize(new SuggestionPayload(value, reason), Json),
        SourceTicketId = sourceTicketId,
        SourceArticleId = sourceArticleId,
        Confidence = Math.Round((decimal)Math.Clamp(confidence, 0, 1), 4),
        ModelName = Embedder.Model,
        Outcome = AiSuggestionOutcome.Pending,
        CreatedAt = w.Now,
    };

    // =====================================================================
    // Decisions
    // =====================================================================

    private async Task<AiSuggestionDto> DecideAsync(Guid ticketId, Guid suggestionId, bool accept, CancellationToken ct)
    {
        var ticket = await w.LoadAsync(ticketId, ct);
        w.EnsureCanWork(ticket);
        var suggestion = await TicketSuggestions(ticketId).FirstOrDefaultAsync(s => s.Id == suggestionId, ct)
            ?? throw new NotFoundException("الاقتراح", suggestionId);
        if (suggestion.Outcome != AiSuggestionOutcome.Pending)
            throw new ConflictException("اتُّخذ قرار بشأن هذا الاقتراح مسبقاً.", "already_decided");

        if (accept)
        {
            var value = Payload(suggestion).Value;
            const string note = "اعتمد الفني اقتراح المساعد الذكي.";
            switch (suggestion.SuggestionType)
            {
                case AiSuggestionType.Category:
                    await commands.ClassifyAsync(ticketId, new ClassifyTicketRequest(ticket.PriorityId, Guid.Parse(value), note), ct);
                    break;
                case AiSuggestionType.Priority:
                    await commands.ClassifyAsync(ticketId, new ClassifyTicketRequest(Guid.Parse(value), ticket.CategoryId, note), ct);
                    break;
                case AiSuggestionType.Duplicate when suggestion.SourceTicketId is { } original:
                    await commands.MarkDuplicateAsync(ticketId, new MarkDuplicateRequest(original, note), ct);
                    break;
                // A solution is used by the technician in the resolution they write; accepting records that it helped.
            }
        }

        suggestion.Outcome = accept ? AiSuggestionOutcome.Accepted : AiSuggestionOutcome.Rejected;
        suggestion.DecidedById = me.RequireUserId();
        await db.SaveChangesAsync(ct);
        return (await ToDtosAsync([suggestion], ct))[0];
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private IQueryable<AiSuggestion> TicketSuggestions(Guid ticketId) =>
        db.AiSuggestions.Where(s => s.TicketId == ticketId && s.SuggestionType != AiSuggestionType.KnowledgeAnswer);

    private Task<bool> HasSuggestionsAsync(Guid ticketId, CancellationToken ct) =>
        db.AiSuggestions.AnyAsync(s => s.TicketId == ticketId && s.SuggestionType != AiSuggestionType.KnowledgeAnswer, ct);

    private static SuggestionPayload Payload(AiSuggestion s)
    {
        try
        {
            return JsonSerializer.Deserialize<SuggestionPayload>(s.SuggestedValue) ?? new SuggestionPayload(s.SuggestedValue, null);
        }
        catch (JsonException)
        {
            return new SuggestionPayload(s.SuggestedValue, null);
        }
    }

    private async Task<IReadOnlyList<AiSuggestionDto>> ToDtosAsync(IReadOnlyList<AiSuggestion> rows, CancellationToken ct)
    {
        var categories = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id.ToString(), c => c.Name, ct);
        var priorities = await db.Priorities.AsNoTracking().ToDictionaryAsync(p => p.Id.ToString(), p => $"{p.Code} {p.Name}", ct);
        var ticketIds = rows.Select(r => r.SourceTicketId).OfType<Guid>().Distinct().ToList();
        var tickets = await db.Tickets.AsNoTracking().Where(t => ticketIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => new TicketRef(t.Id, t.TicketNumber, t.Title), ct);
        var articleIds = rows.Select(r => r.SourceArticleId).OfType<Guid>().Distinct().ToList();
        var articles = await db.KbArticles.AsNoTracking().Where(a => articleIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => new NamedRef(a.Id, a.Title), ct);

        return rows.Select(r =>
        {
            var p = Payload(r);
            var label = r.SuggestionType switch
            {
                AiSuggestionType.Category => categories.GetValueOrDefault(p.Value) ?? p.Value,
                AiSuggestionType.Priority => priorities.GetValueOrDefault(p.Value) ?? p.Value,
                AiSuggestionType.Duplicate => "#" + p.Value,
                _ => p.Value,
            };
            return new AiSuggestionDto(r.Id, r.SuggestionType, p.Value, label, (double?)r.Confidence, p.Reason,
                r.SourceTicketId is { } t ? tickets.GetValueOrDefault(t) : null,
                r.SourceArticleId is { } a ? articles.GetValueOrDefault(a) : null,
                r.Outcome, r.ModelName, r.CreatedAt);
        }).ToList();
    }

    private static string Excerpt(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
