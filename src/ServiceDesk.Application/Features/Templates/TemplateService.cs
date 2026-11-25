using System.Text.RegularExpressions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Application.Common;
using ServiceDesk.Domain.Entities;
using ServiceDesk.Domain.Enums;

namespace ServiceDesk.Application.Features.Templates;

public record TemplateDto(Guid Id, TemplateType Type, string Name, string Body, bool IsActive);

public record SaveTemplateRequest(TemplateType Type, string Name, string Body, bool IsActive = true);

public class SaveTemplateRequestValidator : AbstractValidator<SaveTemplateRequest>
{
    public SaveTemplateRequestValidator()
    {
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Body).NotEmpty().MaximumLength(4000);
    }
}

/// <summary>Fills {placeholder} tokens; unknown placeholders are left as-is so missing data is visible.</summary>
public static partial class TemplateRenderer
{
    public static string Render(string body, IReadOnlyDictionary<string, string?> values) =>
        Placeholder().Replace(body, m => values.TryGetValue(m.Groups[1].Value, out var v) && v is not null ? v : m.Value);

    [GeneratedRegex(@"\{([a-z_]+)\}")]
    private static partial Regex Placeholder();
}

public interface ITemplateService
{
    Task<IReadOnlyList<TemplateDto>> GetAsync(TemplateType? type, bool includeInactive, CancellationToken ct);
    Task<TemplateDto> CreateAsync(SaveTemplateRequest request, CancellationToken ct);
    Task<TemplateDto> UpdateAsync(Guid id, SaveTemplateRequest request, CancellationToken ct);
}

public class TemplateService(IAppDbContext db) : ITemplateService
{
    public async Task<IReadOnlyList<TemplateDto>> GetAsync(TemplateType? type, bool includeInactive, CancellationToken ct) =>
        await db.Templates.AsNoTracking()
            .Where(t => (type == null || t.Type == type) && (includeInactive || t.IsActive))
            .OrderBy(t => t.Type).ThenBy(t => t.Name)
            .Select(t => new TemplateDto(t.Id, t.Type, t.Name, t.Body, t.IsActive))
            .ToListAsync(ct);

    public async Task<TemplateDto> CreateAsync(SaveTemplateRequest r, CancellationToken ct)
    {
        var t = new Template { Type = r.Type, Name = r.Name.Trim(), Body = r.Body.Trim(), IsActive = r.IsActive };
        db.Templates.Add(t);
        await db.SaveChangesAsync(ct);
        return new TemplateDto(t.Id, t.Type, t.Name, t.Body, t.IsActive);
    }

    public async Task<TemplateDto> UpdateAsync(Guid id, SaveTemplateRequest r, CancellationToken ct)
    {
        var t = await db.Templates.FindAsync([id], ct) ?? throw new NotFoundException("القالب", id);
        t.Type = r.Type;
        t.Name = r.Name.Trim();
        t.Body = r.Body.Trim();
        t.IsActive = r.IsActive;
        await db.SaveChangesAsync(ct);
        return new TemplateDto(t.Id, t.Type, t.Name, t.Body, t.IsActive);
    }
}
