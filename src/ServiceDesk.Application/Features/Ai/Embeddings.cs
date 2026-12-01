using System.Buffers.Binary;
using System.Numerics;
using ServiceDesk.Domain.Services;

namespace ServiceDesk.Application.Features.Ai;

/// <summary>E5-style models embed questions and stored documents slightly differently.</summary>
public enum TextRole { Query, Passage }

/// <summary>
/// Similarity levels on an embedder's own cosine scale. <see cref="Floor"/> maps to confidence 0,
/// <see cref="Related"/> is "worth suggesting" between tickets, <see cref="Duplicate"/> is "probably the same problem",
/// <see cref="Answer"/> is "this article answers the question" (question vs article; defaults to Related).
/// </summary>
public sealed record SimilarityScale(double Floor, double Related, double Duplicate, double? AnswerLevel = null)
{
    public double Answer => AnswerLevel ?? Related;

    public double Confidence(double cosine) => Math.Clamp((cosine - Floor) / (1 - Floor), 0, 1);
}

/// <summary>Turns text into a unit-length meaning vector, entirely on the company server.</summary>
public interface ITextEmbedder
{
    /// <summary>Stored with every vector; a different model re-indexes.</summary>
    string Model { get; }

    /// <summary>True for the local language model ("يبحث بالمعنى"); false for the statistical fallback.</summary>
    bool IsSemantic { get; }

    SimilarityScale Scale { get; }

    float[] Embed(string text, TextRole role);
}

public class AiOptions
{
    public const string Section = "Ai";

    /// <summary>Folder with model.onnx and sentencepiece.bpe.model (tools\download-ai-model.ps1). Empty = statistical fallback.
    /// Relative paths are resolved against the API's content root.</summary>
    public string ModelPath { get; set; } = "App_Data/models/multilingual-e5-small";

    /// <summary>Overrides of the model's similarity levels (null = the embedder's defaults).</summary>
    public double? RelatedThreshold { get; set; }
    public double? DuplicateThreshold { get; set; }

    /// <summary>How far back an open ticket can be the original of a new duplicate.</summary>
    public int DuplicateWindowHours { get; set; } = 72;

    /// <summary>Vectors computed inline when a search finds unindexed items; the rest waits for the index job.</summary>
    public int InlineIndexLimit { get; set; } = 300;

    /// <summary>Override of the question→article level (null = the embedder's default).</summary>
    public double? AnswerThreshold { get; set; }

    /// <summary>Threads one embedding may use. 4 measured best on a 24-core server: ~2.5 ms per question alone and
    /// twice the throughput of 12 threads under concurrent load. 0 = min(4, half the cores).</summary>
    public int IntraOpThreads { get; set; }

    /// <summary>Request paths look for unindexed items at most this often (changes made through the API are indexed at once).</summary>
    public int InlineIndexEverySeconds { get; set; } = 30;

    /// <summary>Folder with a cross-encoder reranker (tools\download-reranker.ps1 -Model large). Empty or missing = no
    /// reranking (vectors only). Relative paths are resolved against the API's content root.
    /// Measured on tools/ai_eval_set.json (72 dialect questions + 15 unrelated): right first answer 67% → 86%, wrong first
    /// answer 12% → 8%, unrelated questions answered 7% → 0%, for ~0.9 s per question on the CPU — so it serves the
    /// assistant's "اسأل" and the background ticket analysis, never search-as-you-type.</summary>
    public string RerankerPath { get; set; } = "App_Data/models/reranker-bge-m3";

    /// <summary>How many of the closest articles (by vector) the reranker reads again for each question
    /// (the right one is among the vectors' first 3 in 96% of the measured questions).</summary>
    public int RerankCandidates { get; set; } = 6;

    /// <summary>Tokens the reranker reads per question+article pair (title and opening; cost grows with it).</summary>
    public int RerankMaxTokens { get; set; } = 96;

    /// <summary>Threads one reranking may use; 0 = min(12, half the cores) (measured: 12 threads ≈ 0.9 s, 4 ≈ 1.4 s).</summary>
    public int RerankThreads { get; set; }

    /// <summary>Rerankings running at once; a question that can't start within <see cref="RerankWaitMs"/> is answered
    /// from the vectors instead, so a busy server never makes people wait.</summary>
    public int RerankConcurrency { get; set; } = 2;
    public int RerankWaitMs { get; set; } = 1500;

    /// <summary>Override of the reranker's "this article answers the question" level (null = the reranker's default).</summary>
    public double? RerankThreshold { get; set; }
}

/// <summary>
/// A cross-encoder: reads the question and each candidate together and scores how well the candidate answers it (0–1).
/// Slower than vectors, so it only re-orders the few closest candidates the embedder found.
/// </summary>
public interface ITextReranker
{
    /// <summary>Recorded with the suggestions it produced ("embedder+reranker").</summary>
    string Model { get; }

    bool IsEnabled { get; }

    /// <summary>Score from which an article is shown as an answer (measured with tools/ai_eval.py).</summary>
    double AnswerLevel { get; }

    /// <summary>The score as the confidence people see (0–1).</summary>
    double Confidence(double score);

    /// <summary>One score per passage, in order.</summary>
    float[] Score(string query, IReadOnlyList<string> passages);
}

/// <summary>No reranker installed: answers come from the vectors alone.</summary>
public sealed class NoReranker : ITextReranker
{
    public string Model => "";
    public bool IsEnabled => false;
    public double AnswerLevel => 0;
    public double Confidence(double score) => score;
    public float[] Score(string query, IReadOnlyList<string> passages) => new float[passages.Count];
}

public static class VectorMath
{
    public static byte[] ToBytes(float[] vector)
    {
        var bytes = new byte[vector.Length * sizeof(float)];
        for (var i = 0; i < vector.Length; i++)
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * sizeof(float)), vector[i]);
        return bytes;
    }

    public static float[] FromBytes(byte[] bytes)
    {
        var vector = new float[bytes.Length / sizeof(float)];
        for (var i = 0; i < vector.Length; i++)
            vector[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(i * sizeof(float)));
        return vector;
    }

    /// <summary>Cosine of two unit vectors (their dot product, SIMD); 0 when the dimensions differ.</summary>
    public static double Cosine(float[] a, float[] b)
    {
        if (a.Length != b.Length) return 0;
        var width = Vector<float>.Count;
        var acc = Vector<float>.Zero;
        var i = 0;
        for (; i <= a.Length - width; i += width) acc += new Vector<float>(a, i) * new Vector<float>(b, i);
        var sum = Vector.Sum(acc);
        for (; i < a.Length; i++) sum += a[i] * b[i];
        return sum;
    }

    public static float[] Normalize(float[] vector)
    {
        double norm = 0;
        foreach (var x in vector) norm += x * x;
        norm = Math.Sqrt(norm);
        if (norm == 0) return vector;
        for (var i = 0; i < vector.Length; i++) vector[i] = (float)(vector[i] / norm);
        return vector;
    }
}

/// <summary>
/// Statistical fallback when the language model isn't installed: hashed Arabic-normalized words plus character
/// trigrams (so "طابعة / الطابعات / طابعه" still meet). Deterministic across processes (FNV-1a, not string.GetHashCode).
/// </summary>
public sealed class LexicalEmbedder : ITextEmbedder
{
    public const int Dimensions = 512;

    public string Model => "lexical-hash-v1";
    public bool IsSemantic => false;
    public SimilarityScale Scale { get; } = new(Floor: 0.05, Related: 0.2, Duplicate: 0.6);

    public float[] Embed(string text, TextRole role)
    {
        var vector = new float[Dimensions];
        foreach (var term in ArabicText.AllTerms(text))
        {
            Add(vector, term, 1f);
            var padded = "^" + term + "$";
            for (var i = 0; i + 3 <= padded.Length; i++) Add(vector, padded.Substring(i, 3), 0.3f);
        }
        return VectorMath.Normalize(vector);
    }

    private static void Add(float[] vector, string feature, float weight)
    {
        var hash = 2166136261u;
        foreach (var c in feature) { hash ^= c; hash *= 16777619u; }
        // The top bit decides the sign so collisions tend to cancel instead of piling up.
        vector[(int)(hash % Dimensions)] += (hash & 0x80000000) == 0 ? weight : -weight;
    }
}
