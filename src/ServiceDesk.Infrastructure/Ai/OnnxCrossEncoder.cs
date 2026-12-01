using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Microsoft.ML.Tokenizers;
using ServiceDesk.Application.Features.Ai;

namespace ServiceDesk.Infrastructure.Ai;

/// <summary>
/// An XLM-R cross-encoder (tools\download-reranker.ps1) running in-process: "&lt;s&gt; question &lt;/s&gt;&lt;/s&gt; article &lt;/s&gt;"
/// for every candidate in one padded batch, sigmoid of the single logit. Thread-safe (concurrent ONNX Run calls).
/// </summary>
public sealed class OnnxCrossEncoder : ITextReranker, IDisposable
{
    public const string ModelFile = "model.onnx";
    public const string TokenizerFile = "sentencepiece.bpe.model";

    /// <summary>The question keeps up to <see cref="MaxQueryTokens"/>; the article fills the rest of Ai:RerankMaxTokens
    /// (its title and opening, where the problem is described). Shorter = faster.</summary>
    private const int MaxQueryTokens = 64;
    private readonly int _maxTokens;
    private const long Bos = 0, Pad = 1, Eos = 2, Unk = 3;

    /// <summary>Answer levels measured on tools/ai_eval_set.json (best right-first-answer rate with ≤ 1 unrelated question
    /// answered in 15); other models start at 0.5 until measured.</summary>
    private static readonly Dictionary<string, double> MeasuredLevels = new(StringComparer.OrdinalIgnoreCase)
    {
        // bge-reranker-v2-m3: every unrelated question scored ≤ 0.001, right answers mostly far above; 0.003 → right first
        // answer 86%, wrong first 8%, unrelated answered 0% (6 candidates, 96 tokens).
        ["reranker-bge-m3"] = 0.003,
        // mMiniLMv2: little better than the vectors alone in Iraqi dialect (78% vs 76% first answers).
        ["reranker-mminilm"] = 0.023,
    };

    private readonly InferenceSession _session;
    private readonly SentencePieceTokenizer _tokenizer;
    private readonly bool _needsTokenTypes;

    public string Model { get; }
    public bool IsEnabled => true;
    public double AnswerLevel { get; }

    /// <summary>Cross-encoder scores spread over orders of magnitude (0.003 is already a fair match): shown on a log scale,
    /// 0.001 → 0%, 0.01 → 33%, 0.1 → 67%, 1 → 100%.</summary>
    public double Confidence(double score) => Math.Clamp((Math.Log10(Math.Max(score, 1e-6)) + 3) / 3, 0, 1);

    public OnnxCrossEncoder(string folder, int intraOpThreads = 0, double? answerLevel = null, int maxTokens = 160)
    {
        _maxTokens = Math.Clamp(maxTokens, 64, 512);
        Model = new DirectoryInfo(folder).Name;
        AnswerLevel = answerLevel ?? MeasuredLevels.GetValueOrDefault(Model, 0.5);
        using (var spm = File.OpenRead(Path.Combine(folder, TokenizerFile)))
            _tokenizer = SentencePieceTokenizer.Create(spm, false, false);
        _session = new InferenceSession(Path.Combine(folder, ModelFile), new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = intraOpThreads > 0 ? intraOpThreads : Math.Clamp(Environment.ProcessorCount / 2, 1, 12),
        });
        _needsTokenTypes = _session.InputMetadata.ContainsKey("token_type_ids");
    }

    private long[] Pieces(string text, int max)
    {
        var ids = _tokenizer.EncodeToIds(text, false, false);
        var n = Math.Min(ids.Count, max);
        var result = new long[n];
        // SentencePiece ids are shifted by one in the fairseq vocabulary (0 = unknown).
        for (var i = 0; i < n; i++) result[i] = ids[i] == 0 ? Unk : ids[i] + 1L;
        return result;
    }

    public float[] Score(string query, IReadOnlyList<string> passages)
    {
        if (passages.Count == 0) return [];
        var q = Pieces(query, MaxQueryTokens);
        var pairs = new long[passages.Count][];
        for (var i = 0; i < passages.Count; i++)
        {
            var p = Pieces(passages[i], _maxTokens - q.Length - 4);
            var ids = new long[q.Length + p.Length + 4];
            ids[0] = Bos;
            q.CopyTo(ids, 1);
            ids[q.Length + 1] = Eos;
            ids[q.Length + 2] = Eos;
            p.CopyTo(ids, q.Length + 3);
            ids[^1] = Eos;
            pairs[i] = ids;
        }

        var batch = passages.Count;
        var width = pairs.Max(p => p.Length);
        var inputIds = new long[batch * width];
        var mask = new long[batch * width];
        for (var i = 0; i < batch; i++)
        {
            Array.Fill(inputIds, Pad, i * width, width);
            pairs[i].CopyTo(inputIds, i * width);
            Array.Fill(mask, 1L, i * width, pairs[i].Length);
        }

        var shape = new[] { batch, width };
        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(inputIds, shape)),
            NamedOnnxValue.CreateFromTensor("attention_mask", new DenseTensor<long>(mask, shape)),
        };
        if (_needsTokenTypes)
            inputs.Add(NamedOnnxValue.CreateFromTensor("token_type_ids", new DenseTensor<long>(new long[batch * width], shape)));

        using var results = _session.Run(inputs);
        var logits = results[0].AsTensor<float>();
        var scores = new float[batch];
        for (var i = 0; i < batch; i++) scores[i] = 1f / (1f + MathF.Exp(-logits[i, 0]));
        return scores;
    }

    public void Dispose() => _session.Dispose();
}

/// <summary>Loads the reranker when Ai:RerankerPath points at an installed one; otherwise answers use the vectors alone.</summary>
public static class TextRerankerFactory
{
    public static ITextReranker Create(IServiceProvider sp)
    {
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("ServiceDesk.Ai");
        var options = sp.GetRequiredService<IOptions<AiOptions>>().Value;
        if (string.IsNullOrWhiteSpace(options.RerankerPath)) return new NoReranker();

        var folder = Path.IsPathRooted(options.RerankerPath)
            ? options.RerankerPath
            : Path.Combine(sp.GetRequiredService<IHostEnvironment>().ContentRootPath, options.RerankerPath);
        if (!File.Exists(Path.Combine(folder, OnnxCrossEncoder.ModelFile)) || !File.Exists(Path.Combine(folder, OnnxCrossEncoder.TokenizerFile)))
        {
            logger.LogWarning("Smart features: reranker not found in {Folder}; answers use the vectors alone. Run tools\\download-reranker.ps1.", folder);
            return new NoReranker();
        }
        try
        {
            var reranker = new OnnxCrossEncoder(folder, options.RerankThreads, options.RerankThreshold, options.RerankMaxTokens);
            logger.LogInformation("Smart features: reranker {Model} loaded (answer level {Level}).", reranker.Model, reranker.AnswerLevel);
            return reranker;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Smart features: the reranker in {Folder} could not be loaded; answers use the vectors alone.", folder);
            return new NoReranker();
        }
    }
}
