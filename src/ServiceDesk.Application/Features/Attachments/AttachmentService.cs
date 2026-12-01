using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServiceDesk.Application.Common;
using ServiceDesk.Application.Features.Audit;
using ServiceDesk.Application.Features.Tickets;
using ServiceDesk.Domain.Constants;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Attachments;

public class AttachmentOptions
{
    public const string Section = "Attachments";
    public int MaxFileSizeMb { get; set; } = 10;
    public long MaxBytes => MaxFileSizeMb * 1024L * 1024L;

    /// <summary>Per-ticket ceilings, so no single ticket can fill the attachments disk.</summary>
    public int MaxFilesPerTicket { get; set; } = 20;
    public int MaxTotalMbPerTicket { get; set; } = 100;
    public long MaxTotalBytesPerTicket => MaxTotalMbPerTicket * 1024L * 1024L;
}

public record UploadFile(Stream Content, string FileName, long Length);

public record FileDownload(Stream Content, string FileName, string MimeType);

public interface IAttachmentService
{
    /// <summary>Staff upload, only by those working the ticket (owner, assignee, overseer).
    /// Internal attachments (visibleToRequester=false) are hidden from the requester.</summary>
    Task<AttachmentDto> UploadAsStaffAsync(Guid ticketId, UploadFile file, string? note, bool visibleToRequester, CancellationToken ct);
    Task<AttachmentDto> UploadAsRequesterAsync(Guid ticketId, UploadFile file, string? note, CancellationToken ct);
    Task<FileDownload> DownloadAsStaffAsync(Guid ticketId, Guid attachmentId, CancellationToken ct);
    Task<FileDownload> DownloadAsRequesterAsync(Guid ticketId, Guid attachmentId, CancellationToken ct);
}

public class AttachmentService(
    IAppDbContext db,
    ICurrentUser me,
    IFileStorage storage,
    INotifier notifier,
    IOptions<AttachmentOptions> options,
    TimeProvider clock,
    TicketWorkbench w,
    ISecurityEvents events) : IAttachmentService
{
    /// <summary>Size of ticket_updates.body; a longer note would fail in the database instead of validation.</summary>
    private const int MaxNoteLength = 4000;

    public async Task<AttachmentDto> UploadAsStaffAsync(Guid ticketId, UploadFile file, string? note, bool visibleToRequester,
        CancellationToken ct)
    {
        var ticket = await db.Tickets.Include(t => t.Status).FirstOrDefaultAsync(t => t.Id == ticketId, ct)
            ?? throw new NotFoundException("التذكرة", ticketId);
        await w.EnsureInScopeAsync(ticketId, ct);
        // A file (and its note) is content on the ticket: like replies, it comes from those working it.
        w.EnsureCanWork(ticket);
        var dto = await SaveAsync(ticket, file, note, visibleToRequester, ct);
        if (visibleToRequester)
            notifier.Notify(ticket.RequesterId, NotificationType.TicketUpdated,
                $"مرفق جديد على بلاغك #{ticket.TicketNumber}: {dto.FileName} {NotificationText.Quote(note)}", ticket.Id);
        w.NotifyWorkers(ticket, $"أرفق {await w.UserNameAsync(me.RequireUserId(), ct)} ملفاً"
                                + (visibleToRequester ? " (ظاهر للمستفيد)" : " داخلياً")
                                + $" على التذكرة #{ticket.TicketNumber}: {dto.FileName}");
        await db.SaveChangesAsync(ct);
        return dto;
    }

    public async Task<AttachmentDto> UploadAsRequesterAsync(Guid ticketId, UploadFile file, string? note, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var ticket = await db.Tickets.Include(t => t.Status)
            .FirstOrDefaultAsync(t => t.Id == ticketId && t.RequesterId == userId, ct)
            ?? throw new NotFoundException("التذكرة", ticketId);
        var dto = await SaveAsync(ticket, file, note, visibleToRequester: true, ct);
        await w.NotifyWorkersOrTeamAsync(ticket,
            $"أرفق المستفيد ملفاً على التذكرة #{ticket.TicketNumber}: {dto.FileName} {NotificationText.Quote(note)}", ct);
        await db.SaveChangesAsync(ct);
        return dto;
    }

    public async Task<FileDownload> DownloadAsStaffAsync(Guid ticketId, Guid attachmentId, CancellationToken ct)
    {
        await w.EnsureInScopeAsync(ticketId, ct);
        var attachment = await db.TicketAttachments.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.TicketId == ticketId, ct)
            ?? throw new NotFoundException("المرفق", attachmentId);
        return await OpenAndRecordAsync(attachment, ct);
    }

    public async Task<FileDownload> DownloadAsRequesterAsync(Guid ticketId, Guid attachmentId, CancellationToken ct)
    {
        var userId = me.RequireUserId();
        var attachment = await db.TicketAttachments.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.TicketId == ticketId
                                      && a.Ticket.RequesterId == userId
                                      && (a.Update == null || a.Update.VisibleToRequester), ct)
            ?? throw new NotFoundException("المرفق", attachmentId);
        return await OpenAndRecordAsync(attachment, ct);
    }

    /// <summary>Who read which file, and when (ticket files can hold personal or internal data).</summary>
    private async Task<FileDownload> OpenAndRecordAsync(TicketAttachment attachment, CancellationToken ct)
    {
        var file = Open(attachment);
        events.Record(nameof(TicketAttachment), attachment.Id.ToString(), SecurityEventNames.Downloaded,
            new { ticketId = attachment.TicketId, attachment.FileName });
        await db.SaveChangesAsync(ct);
        return file;
    }

    private async Task<AttachmentDto> SaveAsync(Ticket ticket, UploadFile file, string? note, bool visibleToRequester,
        CancellationToken ct)
    {
        if (ticket.Status.IsClosed)
            throw new ConflictException("لا يمكن الإرفاق على تذكرة مغلقة.", "ticket_closed");
        if (note is { Length: > MaxNoteLength })
            throw RequestValidationException.For("note", $"الملاحظة أطول من {MaxNoteLength} حرف.");

        var limit = options.Value;
        if (file.Length <= 0)
            throw RequestValidationException.For("file", "الملف فارغ.");
        if (file.Length > limit.MaxBytes)
            throw RequestValidationException.For("file", $"حجم الملف يتجاوز {limit.MaxFileSizeMb} ميغابايت.");

        var used = await db.TicketAttachments.Where(a => a.TicketId == ticket.Id)
            .GroupBy(_ => 1).Select(g => new { Count = g.Count(), Bytes = g.Sum(a => a.SizeBytes) }).FirstOrDefaultAsync(ct);
        if (used is not null && used.Count >= limit.MaxFilesPerTicket)
            throw RequestValidationException.For("file", $"وصلت التذكرة إلى الحد الأقصى للمرفقات ({limit.MaxFilesPerTicket}).");
        if (used is not null && used.Bytes + file.Length > limit.MaxTotalBytesPerTicket)
            throw RequestValidationException.For("file", $"تجاوزت مرفقات التذكرة الحجم الكلي المسموح ({limit.MaxTotalMbPerTicket} ميغابايت).");

        // Buffer once: we need the header for type sniffing and the full content for the checksum.
        await using var buffer = new MemoryStream();
        await file.Content.CopyToAsync(buffer, ct);
        if (buffer.Length > limit.MaxBytes)
            throw RequestValidationException.For("file", $"حجم الملف يتجاوز {limit.MaxFileSizeMb} ميغابايت.");

        var bytes = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
        var header = bytes[..Math.Min(bytes.Length, FileRules.HeaderLength)];
        var fileName = FileRules.SafeFileName(file.FileName);
        var mime = FileRules.Validate(fileName, header)
            ?? throw RequestValidationException.For("file",
                "نوع الملف غير مسموح. المسموح: " + string.Join("، ", FileRules.AllowedExtensions));

        var checksum = Convert.ToHexString(SHA256.HashData(bytes));
        buffer.Position = 0;
        var key = await storage.SaveAsync(buffer, Path.GetExtension(fileName).ToLowerInvariant(), ct);

        var userId = me.RequireUserId();
        var now = clock.GetUtcNow().UtcDateTime;
        var update = new TicketUpdate
        {
            Ticket = ticket,
            AuthorId = userId,
            UpdateType = TicketUpdateType.Comment,
            Body = string.IsNullOrWhiteSpace(note) ? $"أُرفق ملف: {fileName}" : note.Trim(),
            VisibleToRequester = visibleToRequester,
            CreatedAt = now,
        };
        var attachment = new TicketAttachment
        {
            Ticket = ticket,
            Update = update,
            UploadedById = userId,
            FileName = fileName,
            FilePath = key,
            MimeType = mime,
            SizeBytes = buffer.Length,
            Checksum = checksum,
            CreatedAt = now,
        };
        db.TicketUpdates.Add(update);
        db.TicketAttachments.Add(attachment);
        ticket.LastActivityAt = now;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            storage.Delete(key); // don't leave orphan files behind
            throw;
        }

        var uploader = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.FullName).FirstAsync(ct);
        return new AttachmentDto(attachment.Id, fileName, mime, attachment.SizeBytes, now, new UserRef(userId, uploader, null));
    }

    private FileDownload Open(TicketAttachment a) => new(storage.OpenRead(a.FilePath), a.FileName, a.MimeType);
}
