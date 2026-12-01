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
    IDataScope scope,
    ILogger<TicketAssistant> logger,
    ServiceDesk.Application.Features.Knowledge.KbStats kbStats,
    IKnowledgeAssistant articles) : ITicketAssistant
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
            await AnalyzeAsync(ticketId, applyLevel: true, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // The ticket is already saved; suggestions are a help, never a reason to fail its creation.
            logger.LogWarning(ex, "Smart suggestions failed for ticket {TicketId}", ticketId);
        }
    }

    public async Task<IReadOnlyList<AiSuggestionDto>> GetForTicketAsync(Guid ticketId, CancellationToken ct)
    {
        await w.EnsureInScopeAsync(ticketId, ct);
        // Tickets from before the feature (or whose analysis failed) are analysed on first view.
        // Viewing never changes the ticket: the level is applied only when a new ticket is analysed.
        if (!await HasSuggestionsAsync(ticketId, ct)) await AnalyzeAsync(ticketId, applyLevel: false, ct);

        var rows = await TicketSuggestions(ticketId).AsNoTracking()
            .OrderBy(s => s.SuggestionType).ThenByDescending(s => s.Confidence)
            .ToListAsync(ct);
        // Suggestions come from all similar tickets; the viewer only gets those whose source ticket they may see
        // (a solution or duplicate from another unit's ticket would leak its text and number).
        var sources = rows.Select(r => r.SourceTicketId).OfType<Guid>().Distinct().ToList();
        var visible = sources.Count == 0 ? [] : await scope.Tickets(db.Tickets.AsNoTracking())
            .Where(t => sources.Contains(t.Id)).Select(t => t.Id).ToListAsync(ct);
        rows = rows.Where(r => r.SourceTicketId is not { } s || visible.Contains(s)).ToList();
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
    private async Task AnalyzeAsync(Guid ticketId, bool applyLevel, CancellationToken ct)
    {
        var gate = Analysing.GetOrAdd(ticketId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            await AnalyzeOnceAsync(ticketId, applyLevel, ct);
        }
        finally
        {
            gate.Release();
            Analysing.TryRemove(KeyValuePair.Create(ticketId, gate));
        }
    }

    private async Task AnalyzeOnceAsync(Guid ticketId, bool applyLevel, CancellationToken ct)
    {
        var ticket = await db.Tickets.AsNoTracking().Include(t => t.Priority)
            .FirstOrDefaultAsync(t => t.Id == ticketId, ct);
        if (ticket is null) return;
        if (await HasSuggestionsAsync(ticketId, ct))
        {
            // Already analysed: when someone opened the suggestions before the background analysis got to the ticket,
            // the level was suggested but not applied (viewing never changes a ticket). The new-ticket path applies it now.
            if (applyLevel) await ApplyPendingLevelAsync(ticketId, ct);
            return;
        }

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
                // classified by a person (the model's own level is not a vote: it would learn from itself)
                db.TicketUpdates.Any(u => u.TicketId == t.Id && u.UpdateType == TicketUpdateType.PriorityChange && u.AuthorId != null)))
            .ToDictionaryAsync(n => n.Id, ct);
        var similar = neighbours.Where(n => meta.ContainsKey(n.Id)).Select(n => (Ticket: meta[n.Id], n.Score)).ToList();

        var suggestions = new List<AiSuggestion>();
        if (ticket.CategoryId is null && await SuggestCategoryAsync(ticket.Id, vector, similar, scale, ct) is { } category)
            suggestions.Add(category);
        // Articles first: the best matching one gives the problem's typical level.
        var articleSuggestions = (await SuggestArticlesAsync(ticket.Id, text, ct)).ToList();
        if (await SuggestPriorityAsync(ticket, text, articleSuggestions, similar, scale, ct) is { } priority)
            suggestions.Add(priority);
        if (SuggestDuplicate(ticket, similar, scale) is { } duplicate)
            suggestions.Add(duplicate);
        suggestions.AddRange(SuggestSolutions(ticket.Id, similar, scale));
        suggestions.AddRange(articleSuggestions);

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
        var level = applyLevel ? suggestions.FirstOrDefault(s => s.SuggestionType == AiSuggestionType.Priority) : null;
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

    /// <summary>Least similar tickets classified by a person, and the share of them agreeing, before their level is a vote.</summary>
    private const int MinPriorityVotes = 3;
    private const double MinPriorityAgreement = 0.6;

    /// <summary>
    /// The level (slide 9 definitions), from the strongest evidence available:
    /// 1. the wording when it settles it (security risk or a whole unit → P1, a request → P4, a workaround → P3,
    ///    an employee stopped → P2; never below a problem typically P1);
    /// 2. the problem's typical level ("المستوى المعتاد"): the article or common issue the ticket was opened from, else the
    ///    knowledge-base article it matches (reranked);
    /// 3. how people classified clearly similar tickets (only with enough agreeing votes: one past mistake isn't repeated).
    /// Otherwise nothing: the ticket keeps its default level.
    /// </summary>
    private async Task<AiSuggestion?> SuggestPriorityAsync(Ticket ticket, string text, IReadOnlyList<AiSuggestion> articles,
        List<(Neighbour Ticket, double Score)> similar, SimilarityScale scale, CancellationToken ct)
    {
        var priorities = await db.Priorities.AsNoTracking().ToListAsync(ct);
        var typical = await TypicalLevelAsync(ticket, articles, ct);
        var typicalPriority = typical is null ? null : priorities.FirstOrDefault(p => p.Id == typical.PriorityId);

        AiSuggestion? Suggest(Priority p, string reason, double confidence, Guid? sourceTicketId = null, Guid? sourceArticleId = null) =>
            p.Id == ticket.PriorityId ? null
            : New(ticket.Id, AiSuggestionType.Priority, p.Id.ToString(), reason, confidence, sourceTicketId, sourceArticleId);

        if (UrgencyRules.Detect(text, typicalPriority?.Code) is { } cue && priorities.FirstOrDefault(p => p.Code == cue.PriorityCode) is { } byWords)
            return Suggest(byWords, $"{cue.Reason} («{cue.MatchedPhrase}»)", 0.85);

        if (typical is not null && typicalPriority is not null)
            return Suggest(typicalPriority, typical.Reason, typical.Confidence, sourceArticleId: typical.ArticleId);

        var classified = similar.Where(s => s.Ticket.Classified).ToList();
        if (classified.Count < MinPriorityVotes) return null;
        var votes = classified.GroupBy(s => s.Ticket.PriorityId)
            .Select(g => (PriorityId: g.Key, Weight: g.Sum(x => scale.Confidence(x.Score)), Best: g.Max(x => x.Score), Source: g.MaxBy(x => x.Score).Ticket.Id))
            .OrderByDescending(v => v.Weight).ToList();
        var total = votes.Sum(v => v.Weight);
        if (total == 0 || votes[0].Weight / total < MinPriorityAgreement) return null;
        return priorities.FirstOrDefault(p => p.Id == votes[0].PriorityId) is { } voted
            ? Suggest(voted, "صنّف الموظفون بلاغات مشابهة بهذه الأولوية", votes[0].Weight / total * scale.Confidence(votes[0].Best),
                sourceTicketId: votes[0].Source)
            : null;
    }

    private sealed record TypicalLevel(Guid PriorityId, string Reason, double Confidence, Guid? ArticleId);

    /// <summary>"المستوى المعتاد" of the ticket's problem: what it was opened from, else the best matching article.</summary>
    private async Task<TypicalLevel?> TypicalLevelAsync(Ticket ticket, IReadOnlyList<AiSuggestion> articles, CancellationToken ct)
    {
        if (ticket.KbArticleId is { } linked && await db.KbArticles.AsNoTracking().Where(a => a.Id == linked && a.PriorityId != null)
                .Select(a => new { PriorityId = a.PriorityId!.Value, a.Title }).FirstOrDefaultAsync(ct) is { } fromArticle)
            return new(fromArticle.PriorityId, $"المستوى المعتاد لمشكلة «{fromArticle.Title}» التي فُتح منها البلاغ", 0.8, linked);

        if (ticket.CommonIssueId is { } issueId && await db.CommonIssues.AsNoTracking().Where(i => i.Id == issueId && i.PriorityId != null)
                .Select(i => new { PriorityId = i.PriorityId!.Value, i.Title }).FirstOrDefaultAsync(ct) is { } fromIssue)
            return new(fromIssue.PriorityId, $"المستوى المعتاد للمشكلة الشائعة «{fromIssue.Title}»", 0.8, null);

        var best = articles.Where(a => a.SourceArticleId is not null).OrderByDescending(a => a.Confidence).FirstOrDefault();
        if (best is null) return null;
        var matched = await db.KbArticles.AsNoTracking().Where(a => a.Id == best.SourceArticleId && a.PriorityId != null)
            .Select(a => new { PriorityId = a.PriorityId!.Value, a.Title }).FirstOrDefaultAsync(ct);
        return matched is null
            ? null
            : new(matched.PriorityId, $"المستوى المعتاد لمشكلة «{matched.Title}» المطابقة للوصف", (double)(best.Confidence ?? 0.5m) * 0.9,
                best.SourceArticleId);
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
        // Background analysis: nobody waits, so the articles are reranked (precise).
        var top = await articles.RankArticlesAsync(text, MaxArticles, ct, precise: true);
        var ids = top.Select(t => t.ArticleId).ToList();
        var titles = await db.KbArticles.AsNoTracking().Where(a => ids.Contains(a.Id) && a.Status == KbArticleStatus.Published)
            .ToDictionaryAsync(a => a.Id, a => a.Title, ct);
        return top.Where(t => titles.ContainsKey(t.ArticleId))
            .Select(t => New(ticketId, AiSuggestionType.Solution, titles[t.ArticleId], "مقالة معرفة معتمدة تعالج مشكلة مشابهة",
                t.Score, sourceArticleId: t.ArticleId, model: articles.ModelName));
    }

    private AiSuggestion New(Guid ticketId, AiSuggestionType type, string value, string reason, double confidence,
        Guid? sourceTicketId = null, Guid? sourceArticleId = null, string? model = null) => new()
    {
        TicketId = ticketId,
        SuggestionType = type,
        SuggestedValue = JsonSerializer.Serialize(new SuggestionPayload(value, reason), Json),
        SourceTicketId = sourceTicketId,
        SourceArticleId = sourceArticleId,
        Confidence = Math.Round((decimal)Math.Clamp(confidence, 0, 1), 4),
        ModelName = model ?? Embedder.Model,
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
                    // The level stays as it is (a technician may not change it; null keeps the current one).
                    await commands.ClassifyAsync(ticketId, new ClassifyTicketRequest(null, Guid.Parse(value), note), ct);
                    break;
                case AiSuggestionType.Priority:
                    await commands.ClassifyAsync(ticketId, new ClassifyTicketRequest(Guid.Parse(value), ticket.CategoryId, note), ct);
                    break;
                case AiSuggestionType.Duplicate when suggestion.SourceTicketId is { } original:
                    await commands.MarkDuplicateAsync(ticketId, new MarkDuplicateRequest(original, note), ct);
                    break;
                // A solution is used by the technician in the resolution they write; accepting records that it helped.
                // An article's solution also links the ticket to that problem (one more occurrence on the board).
                case AiSuggestionType.Solution when suggestion.SourceArticleId is { } articleId:
                    await db.Tickets.Where(t => t.Id == ticketId && t.KbArticleId == null)
                        .ExecuteUpdateAsync(s => s.SetProperty(t => t.KbArticleId, articleId), ct);
                    await kbStats.RefreshAsync([articleId], ct);
                    break;
            }
        }

        // The command may have rerun after a conflict (clearing the tracked entities): work on a tracked copy.
        suggestion = await db.AiSuggestions.FirstAsync(s => s.Id == suggestionId, ct);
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

    private async Task ApplyPendingLevelAsync(Guid ticketId, CancellationToken ct)
    {
        var level = await TicketSuggestions(ticketId)
            .FirstOrDefaultAsync(s => s.SuggestionType == AiSuggestionType.Priority && s.Outcome == AiSuggestionOutcome.Pending, ct);
        if (level is null) return;
        level.Outcome = AiSuggestionOutcome.Accepted;
        await db.SaveChangesAsync(ct);
        var payload = Payload(level);
        await commands.ApplyAiPriorityAsync(ticketId, Guid.Parse(payload.Value), payload.Reason ?? "تقدير النموذج", ct);
    }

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
