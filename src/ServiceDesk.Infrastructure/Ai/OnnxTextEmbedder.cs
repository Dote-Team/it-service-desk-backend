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
/// multilingual-e5-small (int8, ONNX) running in-process on the company server: no data leaves it.
/// XLM-R tokenisation via SentencePiece, mean pooling over the last hidden state, unit-length 384-d vectors.
/// Thread-safe (ONNX Runtime sessions allow concurrent Run calls).
/// </summary>
public sealed class OnnxTextEmbedder : ITextEmbedder, IDisposable
{
    public const string ModelFile = "model.onnx";
    public const string TokenizerFile = "sentencepiece.bpe.model";
    private const int MaxTokens = 512;

    // XLM-R ids as the model was trained (fairseq): <s>=0 <pad>=1 </s>=2 <unk>=3; SentencePiece ids are shifted by one.
    private const long Bos = 0, Eos = 2, Unk = 3;

    private readonly InferenceSession _session;
    private readonly SentencePieceTokenizer _tokenizer;
    private readonly bool _needsTokenTypes;

    public string Model => "multilingual-e5-small-int8";
    public bool IsSemantic => true;

    /// <summary>E5 cosines sit high: unrelated Arabic texts ≈0.83–0.85, same problem reworded ≈0.89–0.91, near copies above.
    /// Question→article: measured on 62 dialect questions + 10 unrelated ones (after <c>IraqiDialect</c>), 0.85 keeps 92% of
    /// right answers and shows nothing for unrelated questions; 0.86 kept 82%.</summary>
    public SimilarityScale Scale { get; } = new(Floor: 0.80, Related: 0.86, Duplicate: 0.91, AnswerLevel: 0.85);

    /// <param name="intraOpThreads">Threads one embedding may use; 0 = min(4, half the cores) — see AiOptions.IntraOpThreads.</param>
    public OnnxTextEmbedder(string folder, int intraOpThreads = 0)
    {
        using (var spm = File.OpenRead(Path.Combine(folder, TokenizerFile)))
            _tokenizer = SentencePieceTokenizer.Create(spm, false, false);
        var sessionOptions = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = intraOpThreads > 0 ? intraOpThreads : Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
        };
        _session = new InferenceSession(Path.Combine(folder, ModelFile), sessionOptions);
        _needsTokenTypes = _session.InputMetadata.ContainsKey("token_type_ids");
    }

    public float[] Embed(string text, TextRole role)
    {
        var prefixed = (role == TextRole.Query ? "query: " : "passage: ") + text;
        var pieces = _tokenizer.EncodeToIds(prefixed, false, false);
        var length = Math.Min(pieces.Count, MaxTokens - 2) + 2;

        var ids = new long[length];
        ids[0] = Bos;
        for (var i = 0; i < length - 2; i++) ids[i + 1] = pieces[i] == 0 ? Unk : pieces[i] + 1L;
        ids[length - 1] = Eos;

        var shape = new[] { 1, length };
        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(ids, shape)),
            NamedOnnxValue.CreateFromTensor("attention_mask", new DenseTensor<long>(Enumerable.Repeat(1L, length).ToArray(), shape)),
        };
        if (_needsTokenTypes)
            inputs.Add(NamedOnnxValue.CreateFromTensor("token_type_ids", new DenseTensor<long>(new long[length], shape)));

        using var results = _session.Run(inputs);
        var hidden = results[0].AsTensor<float>();
        var dimensions = hidden.Dimensions[2];
        var vector = new float[dimensions];
        // [1, tokens, dims] laid out row by row: sum the token rows straight from the buffer.
        var data = hidden is DenseTensor<float> dense ? dense.Buffer.Span : hidden.ToArray();
        for (var t = 0; t < length; t++)
        {
            var row = data.Slice(t * dimensions, dimensions);
            for (var d = 0; d < dimensions; d++) vector[d] += row[d];
        }
        return VectorMath.Normalize(vector); // mean pooling then L2: the 1/length factor cancels out
    }

    public void Dispose() => _session.Dispose();
}

/// <summary>Picks the local model when its files are installed and load; otherwise the statistical fallback.</summary>
public static class TextEmbedderFactory
{
    public static ITextEmbedder Create(IServiceProvider sp)
    {
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("ServiceDesk.Ai");
        var configured = sp.GetRequiredService<IOptions<AiOptions>>().Value.ModelPath;
        if (string.IsNullOrWhiteSpace(configured))
        {
            logger.LogInformation("Smart features: statistical fallback (Ai:ModelPath is empty).");
            return new LexicalEmbedder();
        }

        var folder = Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(sp.GetRequiredService<IHostEnvironment>().ContentRootPath, configured);
        if (!File.Exists(Path.Combine(folder, OnnxTextEmbedder.ModelFile)) || !File.Exists(Path.Combine(folder, OnnxTextEmbedder.TokenizerFile)))
        {
            logger.LogWarning("Smart features: model not found in {Folder}; using the statistical fallback. Run tools\\download-ai-model.ps1.", folder);
            return new LexicalEmbedder();
        }

        try
        {
            var embedder = new OnnxTextEmbedder(folder, sp.GetRequiredService<IOptions<AiOptions>>().Value.IntraOpThreads);
            logger.LogInformation("Smart features: local model {Model} loaded from {Folder}.", embedder.Model, folder);
            return embedder;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Smart features: the model in {Folder} could not be loaded; using the statistical fallback.", folder);
            return new LexicalEmbedder();
        }
    }
}
