using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using P = ServiceDesk.Domain.Constants.Permissions;
using ServiceDesk.Api.Infrastructure;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Ai;
using ServiceDesk.Application.Features.Knowledge;
using ServiceDesk.Application.Features.Ratings;
using ServiceDesk.Domain.Constants;

namespace ServiceDesk.Api.Controllers;

/// <summary>"قاعدة المعرفة": readers see published articles; staff write drafts; the center manager publishes.</summary>
[ApiController]
[Route("api/kb")]
[Authorize]
public class KnowledgeController(IKnowledgeService kb, IKnowledgeAssistant assistant, IKbDiscussionService discussion) : ControllerBase
{
    // ---------- Smart assistant (portal: "المساعد الذكي") ----------

    /// <summary>المساعد الذكي: اسأل قبل أن تفتح بلاغاً</summary>
    /// <remarks>يجاوب على سؤال المستخدم من مقالات قاعدة المعرفة المعتمدة (بحث بالمعنى عبر النموذج المحلي) ويذكر البلاغ المصدر لكل حل.<br/>الصلاحية: Kb.View.</remarks>
    [HasPermission(P.Kb.View)]
    [HttpPost("assistant")]
    public Task<KbAssistantResponse> Ask(KbAskRequest request, CancellationToken ct) => assistant.AskAsync(request, ct);

    /// <summary>المساعد: حُلّت المشكلة</summary>
    /// <remarks>المستخدم يأكد أن جواب المساعد حلّ مشكلته ولا حاجة لفتح بلاغ (فقط الشخص اللي سأل).<br/>الصلاحية: Kb.View.</remarks>
    [HasPermission(P.Kb.View)]
    [HttpPost("assistant/{suggestionId:guid}/resolved")]
    public async Task<IActionResult> AnswerResolved(Guid suggestionId, CancellationToken ct)
    {
        await assistant.MarkResolvedAsync(suggestionId, ct);
        return NoContent();
    }

    /// <summary>المساعد: الجواب ما أفاد</summary>
    /// <remarks>يسجّل أن جواب المساعد ما كان مفيد (فقط الشخص اللي سأل).<br/>الصلاحية: Kb.View.</remarks>
    [HasPermission(P.Kb.View)]
    [HttpPost("assistant/{suggestionId:guid}/not-helpful")]
    public async Task<IActionResult> AnswerNotHelpful(Guid suggestionId, CancellationToken ct)
    {
        await assistant.MarkNotHelpfulAsync(suggestionId, ct);
        return NoContent();
    }

    // ---------- Readers (requesters and staff) ----------

    /// <summary>البحث في قاعدة المعرفة</summary>
    /// <remarks>يبحث في المقالات المنشورة مع تطبيع النص العربي (الهمزات، ة/ه، ى/ي، التشكيل، ال التعريف).<br/>الصلاحية: Kb.View.</remarks>
    [HasPermission(P.Kb.View)]
    [HttpGet]
    public Task<PagedResult<KbArticleListItem>> Search([FromQuery] KbSearchQuery query, CancellationToken ct) =>
        kb.SearchAsync(query, ct);

    /// <summary>الأكثر فائدة</summary>
    /// <remarks>المشاكل الأكثر شيوعاً: التقييم + تكرار المشكلة + النقاش (take = العدد، الافتراضي 5).<br/>الصلاحية: Kb.View.</remarks>
    [HasPermission(P.Kb.View)]
    [HttpGet("popular")]
    public Task<IReadOnlyList<KbArticleListItem>> Popular([FromQuery] int take = 5, CancellationToken ct = default) =>
        kb.PopularAsync(take, ct);

    /// <summary>تصنيفات قاعدة المعرفة</summary>
    /// <remarks>التصنيفات مع عدد المقالات المنشورة بكل تصنيف.<br/>الصلاحية: Kb.View.</remarks>
    [HasPermission(P.Kb.View)]
    [HttpGet("categories")]
    public Task<IReadOnlyList<KbCategorySummary>> Categories(CancellationToken ct) => kb.CategoriesAsync(ct);

    /// <summary>قبل أن ترسل: جرّب هذه الحلول</summary>
    /// <remarks>يقترح مقالات تطابق المشكلة اللي المستخدم دا يكتبها بنموذج البلاغ.<br/>الصلاحية: Kb.View.</remarks>
    [HasPermission(P.Kb.View)]
    [HttpPost("suggest")]
    public Task<IReadOnlyList<KbArticleListItem>> Suggest(KbSuggestRequest request, CancellationToken ct) =>
        kb.SuggestAsync(request, ct);

    /// <summary>عرض مقال</summary>
    /// <remarks>صفحة المقال (يحسب مشاهدة). المقالات غير المنشورة تظهر لفريق الدعم فقط.<br/>الصلاحية: Kb.View.</remarks>
    [HasPermission(P.Kb.View)]
    [HttpGet("{id:guid}")]
    public Task<KbArticleDetail> Get(Guid id, CancellationToken ct) => kb.GetAsync(id, ct);

    /// <summary>هل أفادك؟</summary>
    /// <remarks>تصويت المستخدم على فائدة المقال؛ صوت واحد لكل مستخدم والتصويت مرة ثانية يغيّره.<br/>الصلاحية: Kb.View.</remarks>
    [HasPermission(P.Kb.View)]
    [HttpPost("{id:guid}/vote")]
    public Task<KbArticleDetail> Vote(Guid id, KbVoteRequest request, CancellationToken ct) => kb.VoteAsync(id, request, ct);

    // ---------- Discussion (Stack Overflow style): solutions, votes, comments ----------

    /// <summary>نقاش المقالة</summary>
    /// <remarks>الحلول الإضافية (الأعلى تقييماً أولاً) والتعليقات تحت المقالة المنشورة.<br/>الصلاحية: Kb.View.</remarks>
    [HasPermission(P.Kb.View)]
    [HttpGet("{id:guid}/discussion")]
    public Task<KbDiscussion> Discussion(Guid id, CancellationToken ct) => discussion.GetAsync(id, ct);

    /// <summary>إضافة حل آخر للمشكلة</summary>
    /// <remarks>فريق الدعم يضيف طريقة حل أخرى تحت المقالة المنشورة، ويقيّمها القرّاء.<br/>الصلاحية: Kb.Author أو Kb.Approve.</remarks>
    [HasPermission(P.Kb.Author, P.Kb.Approve)]
    [HttpPost("{id:guid}/solutions")]
    public async Task<ActionResult<KbSolutionDto>> AddSolution(Guid id, AddKbSolutionRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await discussion.AddSolutionAsync(id, request, ct));

    /// <summary>تقييم حل</summary>
    /// <remarks>up=true نفعني، up=false ما نفعني، up=null يسحب التقييم. صوت واحد لكل مستخدم.<br/>الصلاحية: Kb.View.</remarks>
    [HasPermission(P.Kb.View)]
    [HttpPost("solutions/{solutionId:guid}/vote")]
    public Task<KbSolutionDto> VoteSolution(Guid solutionId, KbSolutionVoteRequest request, CancellationToken ct) =>
        discussion.VoteSolutionAsync(solutionId, request, ct);

    /// <summary>حذف حل</summary>
    /// <remarks>لكاتب الحل أو لمراجع قاعدة المعرفة؛ تُحذف تعليقاته معه.<br/>الصلاحية: Kb.Author أو Kb.Approve.</remarks>
    [HasPermission(P.Kb.Author, P.Kb.Approve)]
    [HttpDelete("solutions/{solutionId:guid}")]
    public async Task<IActionResult> DeleteSolution(Guid solutionId, CancellationToken ct)
    {
        await discussion.DeleteSolutionAsync(solutionId, ct);
        return NoContent();
    }

    /// <summary>إضافة تعليق</summary>
    /// <remarks>تعليق على المقالة، أو على أحد حلولها (solutionId).<br/>الصلاحية: Kb.View.</remarks>
    [HasPermission(P.Kb.View)]
    [HttpPost("{id:guid}/comments")]
    public async Task<ActionResult<KbCommentDto>> AddComment(Guid id, AddKbCommentRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await discussion.AddCommentAsync(id, request, ct));

    /// <summary>حذف تعليق</summary>
    /// <remarks>لكاتب التعليق أو لمراجع قاعدة المعرفة.<br/>الصلاحية: Kb.View.</remarks>
    [HasPermission(P.Kb.View)]
    [HttpDelete("comments/{commentId:guid}")]
    public async Task<IActionResult> DeleteComment(Guid commentId, CancellationToken ct)
    {
        await discussion.DeleteCommentAsync(commentId, ct);
        return NoContent();
    }

    // ---------- Authors ----------

    /// <summary>إدارة المقالات</summary>
    /// <remarks>كل المقالات حسب الحالة (بانتظار المراجعة أولاً) للكتّاب والمراجعين.<br/>الصلاحية: Kb.Author أو Kb.Approve.</remarks>
    [HasPermission(P.Kb.Author, P.Kb.Approve)]
    [HttpGet("manage")]
    public Task<IReadOnlyList<KbArticleListItem>> Manage([FromQuery] KbManageQuery query, CancellationToken ct) =>
        kb.ManageListAsync(query, ct);

    /// <summary>كتابة مقال جديد</summary>
    /// <remarks>ينشئ مقال كمسودة.<br/>الصلاحية: Kb.Author.</remarks>
    [HasPermission(P.Kb.Author)]
    [HttpPost]
    public async Task<ActionResult<KbArticleDetail>> Create(SaveKbArticleRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await kb.CreateAsync(request, ct));

    /// <summary>تحويل بلاغ محلول إلى مقال</summary>
    /// <remarks>ينشئ مسودة مقال من بلاغ محلول (المشكلة + الحل المطبّق) مربوطة بالبلاغ المصدر.<br/>الصلاحية: Kb.Author.</remarks>
    [HasPermission(P.Kb.Author)]
    [HttpPost("from-ticket/{ticketId:guid}")]
    public async Task<ActionResult<KbArticleDetail>> FromTicket(Guid ticketId, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await kb.CreateFromTicketAsync(ticketId, ct));

    /// <summary>تعديل مقال</summary>
    /// <remarks>يعدّل عنوان / محتوى / تصنيف المقال.<br/>الصلاحية: Kb.Author أو Kb.Approve.</remarks>
    [HasPermission(P.Kb.Author, P.Kb.Approve)]
    [HttpPut("{id:guid}")]
    public Task<KbArticleDetail> Update(Guid id, SaveKbArticleRequest request, CancellationToken ct) =>
        kb.UpdateAsync(id, request, ct);

    /// <summary>إرسال المقال للمراجعة</summary>
    /// <remarks>ينقل المسودة إلى حالة بانتظار مراجعة مدير المركز.<br/>الصلاحية: Kb.Author.</remarks>
    [HasPermission(P.Kb.Author)]
    [HttpPost("{id:guid}/submit")]
    public Task<KbArticleDetail> Submit(Guid id, CancellationToken ct) => kb.SubmitAsync(id, ct);

    // ---------- Review (center manager) ----------

    /// <summary>اعتماد ونشر مقال</summary>
    /// <remarks>مدير المركز يعتمد المقال فيصير منشور للجميع ويستخدمه المساعد الذكي.<br/>الصلاحية: Kb.Approve.</remarks>
    [HasPermission(P.Kb.Approve)]
    [HttpPost("{id:guid}/approve")]
    public Task<KbArticleDetail> Approve(Guid id, CancellationToken ct) => kb.ApproveAsync(id, ct);

    /// <summary>إرجاع المقال للتعديل</summary>
    /// <remarks>يرجع المقال للكاتب مع ملاحظات المراجعة.<br/>الصلاحية: Kb.Approve.</remarks>
    [HasPermission(P.Kb.Approve)]
    [HttpPost("{id:guid}/send-back")]
    public Task<KbArticleDetail> SendBack(Guid id, KbReviewRequest request, CancellationToken ct) => kb.SendBackAsync(id, request, ct);

    /// <summary>أرشفة مقال</summary>
    /// <remarks>يخفي المقال من النشر بدون حذفه.<br/>الصلاحية: Kb.Approve.</remarks>
    [HasPermission(P.Kb.Approve)]
    [HttpPost("{id:guid}/archive")]
    public Task<KbArticleDetail> Archive(Guid id, CancellationToken ct) => kb.ArchiveAsync(id, ct);
}

/// <summary>"رضا المستفيدين بعد الإغلاق" — for managers and the quality coordinator.</summary>
[ApiController]
[Route("api/ratings")]
[Authorize]
public class RatingsController(IRatingService ratings) : ControllerBase
{
    /// <summary>ملخص رضا المستفيدين</summary>
    /// <remarks>المعدل، توزيع التقييمات 1-5، نسبة البلاغات المغلقة المقيّمة، ومعدل كل موظف (الافتراضي آخر 30 يوم، أو from/to).<br/>الصلاحية: Ratings.View.</remarks>
    [HasPermission(P.Ratings.View)]
    [HttpGet("summary")]
    public Task<RatingSummary> Summary([FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct) =>
        ratings.SummaryAsync(from, to, ct);

    /// <summary>قائمة التقييمات</summary>
    /// <remarks>التقييمات مع التعليقات من الأقل للأعلى. maxScore=2 يعرض اللي تحتاج متابعة.<br/>الصلاحية: Ratings.View.</remarks>
    [HasPermission(P.Ratings.View)]
    [HttpGet]
    public Task<PagedResult<RatingItem>> List([FromQuery] RatingQuery query, CancellationToken ct) => ratings.ListAsync(query, ct);
}
