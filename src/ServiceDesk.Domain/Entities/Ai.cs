using ServiceDesk.Domain.Common;

namespace ServiceDesk.Domain.Entities;

public enum EmbeddingSource { Ticket, KbArticle }

/// <summary>
/// Table "text_embeddings": the meaning vector of a ticket's problem text or a published article, computed on the
/// company server by the local model (or the statistical fallback). One row per source and model, so changing the
/// model simply re-indexes. Supports the smart features of phase one (similar tickets, solutions, duplicates, search).
/// </summary>
public class TextEmbedding : Entity
{
    public EmbeddingSource SourceType { get; set; }
    public Guid SourceId { get; set; }
    public string Model { get; set; } = default!;
    /// <summary>float32 little-endian.</summary>
    public byte[] Vector { get; set; } = default!;
    public DateTime UpdatedAt { get; set; }
}
