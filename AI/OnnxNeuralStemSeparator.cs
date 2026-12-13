#nullable enable
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using NAudio.Dsp;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Dr_Edit.AI;

public enum StemOutputFormat
{
    Pcm16,
    Pcm24,
    Float32
}

public enum ExecutionProviderPreference
{
    Auto,
    Cuda,
    DirectML,
    Cpu
}

public sealed record StemSeparationOptions
{
    public static StemSeparationOptions Default { get; } = new();

    /// <summary>Overlap ratio between consecutive ONNX chunks (0.0 to 0.75). Default 0.25 (25%).</summary>
    public float OverlapRatio { get; init; } = 0.25f;

    /// <summary>Shift equivariance passes ("shift trick"). 1 = fastest; 2–4 = cleaner separation with reduced bleed.</summary>
    public int Shifts { get; init; } = 1;

    /// <summary>Maximum random shift duration in seconds when Shifts &gt; 1.</summary>
    public float MaxShiftSeconds { get; init; } = 0.5f;

    /// <summary>Default chunk duration in seconds for models with dynamic sequence length.</summary>
    public int DefaultChunkSeconds { get; init; } = 6;

    /// <summary>Output WAV bit depth / encoding. Default is 24-bit studio PCM.</summary>
    public StemOutputFormat OutputFormat { get; init; } = StemOutputFormat.Pcm24;

    /// <summary>Preferred ONNX Runtime execution provider.</summary>
    public ExecutionProviderPreference ProviderPreference { get; init; } = ExecutionProviderPreference.Auto;

    /// <summary>Exports all discrete stems exposed by 4-stem or 6-stem models (Drums, Other, Guitar, Piano) in addition to Vocals/Instrumental/Bass.</summary>
    public bool ExportAllModelStems { get; init; } = true;

    /// <summary>When true, falls back to STFT spectral isolation if an ONNX model fails to load or execute.</summary>
    public bool AllowFallbackOnOnnxError { get; init; } = true;

    /// <summary>Optional explicit CPU intra-op thread count. Null reserves 1 core for UI responsiveness.</summary>
    public int? CpuIntraOpThreads { get; init; }

    /// <summary>Optional custom output directory. Defaults to a sibling folder next to the source audio file.</summary>
    public string? OutputDirectory { get; init; }
}

/// <summary>
/// Optional sidecar metadata profile (&lt;modelname&gt;.json) or ONNX CustomMetadataMap descriptor.
/// </summary>
public sealed record StemModelProfile
{
    public int SampleRate { get; init; } = 44100;
    public int? ChunkFrames { get; init; }
    public string[]? StemOrder { get; init; }
    public bool NormalizeInput { get; init; } = true;
}

public sealed record StemSeparationProgress(
    int Percent,
    string Stage,
    string ActiveProvider,
    int CurrentChunk = 0,
    int TotalChunks = 0
);

/// <summary>
/// Result of stem separation. Preserves the original 4 positional properties for backward compatibility
/// while exposing additional discrete stems and execution telemetry.
/// </summary>
public sealed record SeparatedStemsResult(
    string VocalsPath,
    string InstrumentalPath,
    string BassPath,
    bool UsedOnnxModel,
    string? DrumsPath = null,
    string? OtherPath = null,
    string? GuitarPath = null,
    string? PianoPath = null,
    IReadOnlyDictionary<string, string>? AllStems = null,
    string ExecutionProvider = "SpectralSTFT",
    string? ModelFileName = null,
    TimeSpan Elapsed = default,
    string? FallbackReason = null
);

public interface INeuralStemSeparator : IDisposable
{
    string ModelsDirectory { get; }

    IReadOnlyList<string> GetAvailableModels();

    string? FindAvailableOnnxModel();

    Task<SeparatedStemsResult> SeparateStemsAsync(
        string inputAudioPath,
        string? customOnnxModelPath = null,
        StemSeparationOptions? options = null,
        IProgress<StemSeparationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    void ClearSessionCache();
}

/// <summary>
/// Backward-compatible static facade delegating to a shared <see cref="NeuralStemSeparatorService"/>.
/// Call <see cref="ReleaseCachedSessions"/> on application shutdown (e.g., Form1_FormClosing) to free native GPU/CPU memory.
/// </summary>
public static class OnnxNeuralStemSeparator
{
    private static readonly Lazy<NeuralStemSeparatorService> SharedService =
        new(() => new NeuralStemSeparatorService(), LazyThreadSafetyMode.ExecutionAndPublication);

    public static string DefaultModelsDirectory =>
        Path.Combine(AppContext.BaseDirectory, "Models");

    public static IReadOnlyList<string> GetAvailableModels() =>
        SharedService.Value.GetAvailableModels();

    public static string? FindAvailableOnnxModel() =>
        SharedService.Value.FindAvailableOnnxModel();

    /// <summary>
    /// Backward-compatible overload accepting <see cref="IProgress{Int32}"/>.
    /// </summary>
    public static Task<SeparatedStemsResult> SeparateStemsAsync(
        string inputAudioPath,
        string? customOnnxModelPath = null,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        IProgress<StemSeparationProgress>? adaptedProgress = progress is null
            ? null
            : new Progress<StemSeparationProgress>(p => progress.Report(p.Percent));

        return SharedService.Value.SeparateStemsAsync(
            inputAudioPath,
            customOnnxModelPath,
            StemSeparationOptions.Default,
            adaptedProgress,
            cancellationToken);
    }

    /// <summary>
    /// Full-featured overload with enterprise options and structured progress reporting.
    /// </summary>
    public static Task<SeparatedStemsResult> SeparateStemsAsync(
        string inputAudioPath,
        string? customOnnxModelPath,
        StemSeparationOptions? options,
        IProgress<StemSeparationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return SharedService.Value.SeparateStemsAsync(
            inputAudioPath,
            customOnnxModelPath,
            options,
            progress,
            cancellationToken);
    }

    public static void ReleaseCachedSessions()
    {
        if (SharedService.IsValueCreated)
            SharedService.Value.ClearSessionCache();
    }
}

public sealed class NeuralStemSeparatorService(string? modelsDirectory = null) : INeuralStemSeparator
{
    private static readonly JsonSerializerOptions ProfileJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly ConcurrentDictionary<SessionCacheKey, CachedOnnxSession> _sessionCache = new();
    private int _disposed;

    public string ModelsDirectory { get; } = string.IsNullOrWhiteSpace(modelsDirectory)
        ? OnnxNeuralStemSeparator.DefaultModelsDirectory
        : modelsDirectory;

    public IReadOnlyList<string> GetAvailableModels()
    {
        if (!Directory.Exists(ModelsDirectory))
            return [];

        // Prefer .ort pre-optimized graphs first, then .onnx, deterministically sorted by filename.
        return
        [
            .. Directory.EnumerateFiles(ModelsDirectory)
                .Where(f => f.EndsWith(".ort", StringComparison.OrdinalIgnoreCase)
                         || f.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f.EndsWith(".ort", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
        ];
    }

    public string? FindAvailableOnnxModel()
    {
        IReadOnlyList<string> models = GetAvailableModels();
        return models.Count > 0 ? models[0] : null;
    }

    public async Task<SeparatedStemsResult> SeparateStemsAsync(
        string inputAudioPath,
        string? customOnnxModelPath = null,
        StemSeparationOptions? options = null,
        IProgress<StemSeparationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(inputAudioPath);

        if (!File.Exists(inputAudioPath))
            throw new FileNotFoundException("Input audio file was not found.", inputAudioPath);

        var opts = ValidateAndNormalizeOptions(options ?? StemSeparationOptions.Default);

        return await Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            cancellationToken.ThrowIfCancellationRequested();

            string baseOutDir = string.IsNullOrWhiteSpace(opts.OutputDirectory)
                ? Path.Combine(
                    Path.GetDirectoryName(inputAudioPath) ?? Path.GetTempPath(),
                    $"{Path.GetFileNameWithoutExtension(inputAudioPath)}_NeuralStems")
                : opts.OutputDirectory;

            Directory.CreateDirectory(baseOutDir);

            string? modelPath = string.IsNullOrWhiteSpace(customOnnxModelPath)
                ? FindAvailableOnnxModel()
                : customOnnxModelPath;

            string? fallbackReason = null;

            if (!string.IsNullOrEmpty(modelPath) && File.Exists(modelPath))
            {
                try
                {
                    return RunOnnxSeparationWithRecovery(
                        inputAudioPath, modelPath, baseOutDir, opts, progress, sw, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex) when (opts.AllowFallbackOnOnnxError)
                {
                    fallbackReason = $"ONNX inference failed ({ex.GetType().Name}: {ex.Message}); fell back to STFT spectral masking.";
                }
            }
            else if (!string.IsNullOrWhiteSpace(customOnnxModelPath))
            {
                if (!opts.AllowFallbackOnOnnxError)
                    throw new FileNotFoundException("Specified ONNX model file was not found.", customOnnxModelPath);

                fallbackReason = $"Custom ONNX model not found at '{customOnnxModelPath}'; fell back to STFT spectral masking.";
            }

            return RunStftSpectralFallback(
                inputAudioPath, baseOutDir, opts, progress, sw, fallbackReason, cancellationToken);
        }, cancellationToken).ConfigureAwait(false);
    }

    public void ClearSessionCache()
    {
        SessionCacheKey[] keys = [.. _sessionCache.Keys];
        foreach (var key in keys)
        {
            if (_sessionCache.TryRemove(key, out var cached))
                cached.Dispose();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        ClearSessionCache();
    }

    private static StemSeparationOptions ValidateAndNormalizeOptions(StemSeparationOptions opts)
    {
        return opts with
        {
            OverlapRatio = Math.Clamp(opts.OverlapRatio, 0f, 0.75f),
            Shifts = Math.Clamp(opts.Shifts, 1, 8),
            MaxShiftSeconds = Math.Clamp(opts.MaxShiftSeconds, 0.05f, 2.0f),
            DefaultChunkSeconds = Math.Clamp(opts.DefaultChunkSeconds, 2, 30)
        };
    }

    // =========================================================================
    // ONNX INFERENCE PIPELINE (GPU/CPU, STREAMING OVERLAP-ADD, SHIFTS, FP16)
    // =========================================================================

    private SeparatedStemsResult RunOnnxSeparationWithRecovery(
        string inputPath,
        string modelPath,
        string baseOutDir,
        StemSeparationOptions opts,
        IProgress<StemSeparationProgress>? progress,
        Stopwatch sw,
        CancellationToken ct)
    {
        var preferred = opts.ProviderPreference;

        try
        {
            var cached = GetOrCreateSession(modelPath, preferred, opts.CpuIntraOpThreads);
            return ExecuteOnnxPipeline(inputPath, cached, baseOutDir, opts, progress, sw, ct);
        }
        catch (OnnxNumericalInstabilityException) when (preferred != ExecutionProviderPreference.Cpu)
        {
            // GPU/FP16 numerical overflow (NaN/Inf): evict GPU session and retry once cleanly on CPU.
            EvictSessionsForModel(modelPath);
            progress?.Report(new StemSeparationProgress(5, "GPU numerical overflow detected — retrying on CPU...", "CPU"));
            var cpuSession = GetOrCreateSession(modelPath, ExecutionProviderPreference.Cpu, opts.CpuIntraOpThreads);
            return ExecuteOnnxPipeline(inputPath, cpuSession, baseOutDir, opts, progress, sw, ct);
        }
    }

    private static SeparatedStemsResult ExecuteOnnxPipeline(
        string inputPath,
        CachedOnnxSession cached,
        string baseOutDir,
        StemSeparationOptions opts,
        IProgress<StemSeparationProgress>? progress,
        Stopwatch sw,
        CancellationToken ct)
    {
        var arch = cached.Architecture;
        int sr = arch.SampleRate;
        int chunkFrames = arch.FixedChunkFrames ?? (sr * opts.DefaultChunkSeconds);
        int overlapFrames = Math.Clamp((int)(chunkFrames * opts.OverlapRatio), 0, (chunkFrames * 3) / 4);
        int hopFrames = Math.Max(1, chunkFrames - overlapFrames);
        int shifts = opts.Shifts;
        int maxShiftFrames = shifts > 1 ? Math.Min((int)(sr * opts.MaxShiftSeconds), Math.Max(1, hopFrames / 2)) : 0;

        progress?.Report(new StemSeparationProgress(2, $"Initialized {Path.GetFileName(cached.ModelPath)} ({cached.ActiveProvider})", cached.ActiveProvider));

        // Precompute crossfade window (raised-cosine ramp on overlap edges, unity in center, small epsilon at exact ends).
        float[] window = BuildOverlapWindow(chunkFrames, overlapFrames);

        // Determine logical output stems to materialize.
        var stemKeys = BuildOutputStemLayout(arch, opts.ExportAllModelStems);
        long estimatedTotalFrames = EstimateTotalFrames(inputPath, sr);
        int estimatedChunksPerPass = Math.Max(1, (int)Math.Ceiling((double)Math.Max(1, estimatedTotalFrames) / hopFrames));
        int totalChunksAllPasses = estimatedChunksPerPass * shifts;

        // Reusable zero-copy tensor input buffers (allocated once per separation run, reused across all chunks).
        int inputElementCount = 2 * chunkFrames;
        float[] inputFloatBuffer = new float[inputElementCount];
        Float16[]? inputFp16Buffer = arch.InputIsFloat16 ? new Float16[inputElementCount] : null;
        int[] inputDims = [1, 2, chunkFrames];

        using var atomicOutput = new AtomicStemOutputManager(baseOutDir, stemKeys, sr, opts.OutputFormat, useMultiPassFloatTemp: shifts > 1);
        long verifiedRealFrames = 0;

        cached.ExecutionLock.Wait(ct);
        try
        {
            using var runOptions = new RunOptions();
            using var cancelReg = ct.Register(() =>
            {
                try { runOptions.Terminate = true; } catch { /* Best-effort native terminate */ }
            });

            string[] outputNames = [arch.OutputName];
            int globalChunkCounter = 0;

            for (int pass = 0; pass < shifts; pass++)
            {
                ct.ThrowIfCancellationRequested();

                int shiftFrames = pass == 0 ? 0 : Random.Shared.Next(1, Math.Max(2, maxShiftFrames + 1));
                int leftPadFrames = (overlapFrames / 2) + shiftFrames;
                int rightPadFrames = (overlapFrames / 2) + (maxShiftFrames - shiftFrames) + chunkFrames;

                atomicOutput.BeginPass();

                using var reader = new AudioFileReader(inputPath);
                ISampleProvider stereoProvider = CreateNormalizedStereoProvider(reader, sr);
                var paddedStream = new ReflectedPaddedStereoStream(stereoProvider, leftPadFrames, rightPadFrames);

                // Ring buffer holds active overlap frames for every logical stem + shared weight accumulator.
                int ringSize = chunkFrames * 2;
                var stemRings = new Dictionary<string, float[]>(stemKeys.Count, StringComparer.OrdinalIgnoreCase);
                foreach (var key in stemKeys)
                    stemRings[key] = new float[ringSize * 2];
                float[] weightRing = new float[ringSize];

                // Sliding stereo chunk buffer
                float[] chunkInterleaved = new float[chunkFrames * 2];
                float[] hopInterleaved = new float[hopFrames * 2];
                float[] flushInterleaved = new float[hopFrames * 2];

                // Optional LR4 crossover for 2-stem models (extracts phase-coherent sub-bass from accompaniment)
                Lr4CrossoverStereo? twoStemBassSplitter = arch.StemCount < 4 ? new Lr4CrossoverStereo(sr, 150f) : null;

                // Prime first full chunk
                int initialRead = paddedStream.ReadFrames(chunkInterleaved, 0, chunkFrames);
                if (initialRead == 0 || (paddedStream.EndOfRealAudioReached && paddedStream.ActualRealFrames == 0))
                    throw new InvalidOperationException("Audio file contains no decodable frames.");

                long chunkStartPadded = 0;
                long nextFlushPadded = 0;
                long emittedRealFramesThisPass = 0;

                while (true)
                {
                    ct.ThrowIfCancellationRequested();

                    // 1. Segment normalization (matches Demucs training distribution)
                    float mean = 0f;
                    float std = 1f;
                    if (arch.NormalizeInput)
                        ComputeStereoNormalization(chunkInterleaved, chunkFrames, out mean, out std);

                    // 2. Fill zero-copy planar tensor [1, 2, chunkFrames]
                    FillPlanarInputBuffer(chunkInterleaved, chunkFrames, mean, std, arch.NormalizeInput, inputFloatBuffer, inputFp16Buffer);

                    NamedOnnxValue inputValue = arch.InputIsFloat16
                        ? NamedOnnxValue.CreateFromTensor(arch.InputName, new DenseTensor<Float16>(inputFp16Buffer!, inputDims))
                        : NamedOnnxValue.CreateFromTensor(arch.InputName, new DenseTensor<float>(inputFloatBuffer, inputDims));

                    // 3. Run ONNX inference with immediate cancellation support
                    using var results = cached.Session.Run([inputValue], outputNames, runOptions);
                    var firstResult = results[0];

                    // 4. Extract, validate (NaN/Inf guard), denormalize, and overlap-add into ring buffers
                    AccumulateModelOutputs(
                        firstResult,
                        arch,
                        chunkInterleaved,
                        chunkFrames,
                        chunkStartPadded,
                        ringSize,
                        window,
                        std,
                        arch.NormalizeInput,
                        stemRings,
                        weightRing,
                        twoStemBassSplitter);

                    // 5. Flush finalized frames [nextFlushPadded, chunkStartPadded + hopFrames)
                    long flushLimitPadded = chunkStartPadded + hopFrames;
                    long flushedThisStep = FlushFinalizedRingFrames(
                        stemRings,
                        weightRing,
                        ringSize,
                        nextFlushPadded,
                        flushLimitPadded,
                        leftPadFrames,
                        paddedStream.EndOfRealAudioReached ? paddedStream.ActualRealFrames : null,
                        flushInterleaved,
                        atomicOutput,
                        pass);

                    nextFlushPadded = flushLimitPadded;
                    emittedRealFramesThisPass += flushedThisStep;

                    globalChunkCounter++;
                    int pct = (int)Math.Clamp(5 + (globalChunkCounter * 88L) / Math.Max(1, totalChunksAllPasses), 5, 93);
                    string passLabel = shifts > 1 ? $"Pass {pass + 1}/{shifts} — " : string.Empty;
                    progress?.Report(new StemSeparationProgress(
                        pct,
                        $"{passLabel}Separating stems via {cached.ActiveProvider}...",
                        cached.ActiveProvider,
                        globalChunkCounter,
                        totalChunksAllPasses));

                    if (paddedStream.EndOfRealAudioReached && emittedRealFramesThisPass >= paddedStream.ActualRealFrames)
                    {
                        verifiedRealFrames = paddedStream.ActualRealFrames;
                        break;
                    }

                    // 6. Slide window forward by hopFrames
                    if (overlapFrames > 0)
                    {
                        Buffer.BlockCopy(
                            chunkInterleaved,
                            hopFrames * 2 * sizeof(float),
                            chunkInterleaved,
                            0,
                            overlapFrames * 2 * sizeof(float));
                    }

                    int readHop = paddedStream.ReadFrames(hopInterleaved, 0, hopFrames);
                    if (readHop > 0)
                    {
                        Buffer.BlockCopy(
                            hopInterleaved,
                            0,
                            chunkInterleaved,
                            overlapFrames * 2 * sizeof(float),
                            readHop * 2 * sizeof(float));
                    }
                    if (readHop < hopFrames)
                    {
                        Array.Clear(
                            chunkInterleaved,
                            (overlapFrames + readHop) * 2,
                            (hopFrames - readHop) * 2);
                    }

                    chunkStartPadded += hopFrames;

                    // Safety bound if stream exhausted completely
                    if (readHop == 0 && paddedStream.EndOfRealAudioReached)
                    {
                        long finalFlushed = FlushFinalizedRingFrames(
                            stemRings,
                            weightRing,
                            ringSize,
                            nextFlushPadded,
                            leftPadFrames + paddedStream.ActualRealFrames,
                            leftPadFrames,
                            paddedStream.ActualRealFrames,
                            flushInterleaved,
                            atomicOutput,
                            pass);
                        emittedRealFramesThisPass += finalFlushed;
                        verifiedRealFrames = paddedStream.ActualRealFrames;
                        break;
                    }
                }

                atomicOutput.EndPass();
            }
        }
        finally
        {
            cached.ExecutionLock.Release();
        }

        if (verifiedRealFrames == 0)
            throw new InvalidOperationException("No output audio frames were produced by ONNX inference.");

        progress?.Report(new StemSeparationProgress(95, "Finalizing & committing master stem WAV files...", cached.ActiveProvider));
        var committedPaths = atomicOutput.FinalizeAndCommit(shifts, ct);

        sw.Stop();
        progress?.Report(new StemSeparationProgress(100, $"Neural stem separation complete ({cached.ActiveProvider}).", cached.ActiveProvider));

        committedPaths.TryGetValue(StemKey.Drums, out string? drumsPath);
        committedPaths.TryGetValue(StemKey.Other, out string? otherPath);
        committedPaths.TryGetValue(StemKey.Guitar, out string? guitarPath);
        committedPaths.TryGetValue(StemKey.Piano, out string? pianoPath);

        return new SeparatedStemsResult(
            VocalsPath: committedPaths[StemKey.Vocals],
            InstrumentalPath: committedPaths[StemKey.Instrumental],
            BassPath: committedPaths[StemKey.Bass],
            UsedOnnxModel: true,
            DrumsPath: drumsPath,
            OtherPath: otherPath,
            GuitarPath: guitarPath,
            PianoPath: pianoPath,
            AllStems: committedPaths,
            ExecutionProvider: cached.ActiveProvider,
            ModelFileName: Path.GetFileName(cached.ModelPath),
            Elapsed: sw.Elapsed);
    }

    private static List<string> BuildOutputStemLayout(ModelArchitecture arch, bool exportAll)
    {
        List<string> keys = [StemKey.Vocals, StemKey.Instrumental, StemKey.Bass];
        if (exportAll && arch.StemCount >= 4)
        {
            keys.Add(StemKey.Drums);
            keys.Add(StemKey.Other);
            if (arch.StemCount >= 6)
            {
                keys.Add(StemKey.Guitar);
                keys.Add(StemKey.Piano);
            }
        }
        return keys;
    }

    private static float[] BuildOverlapWindow(int chunkFrames, int overlapFrames)
    {
        var w = new float[chunkFrames];
        Array.Fill(w, 1f);

        if (overlapFrames <= 0)
            return w;

        int fadeLen = Math.Min(overlapFrames, chunkFrames / 2);
        for (int i = 0; i < fadeLen; i++)
        {
            // Raised-cosine crossfade ramp with small non-zero floor so single-chunk edges never divide by zero.
            float t = (i + 0.5f) / fadeLen;
            float gain = MathF.Max(1e-4f, 0.5f * (1f - MathF.Cos(MathF.PI * t)));
            w[i] = gain;
            w[chunkFrames - 1 - i] = gain;
        }

        return w;
    }

    private static void ComputeStereoNormalization(float[] interleaved, int frames, out float mean, out float std)
    {
        double sum = 0.0;
        for (int i = 0; i < frames; i++)
        {
            float mono = 0.5f * (interleaved[i * 2] + interleaved[i * 2 + 1]);
            sum += mono;
        }
        double meanD = sum / frames;

        double varSum = 0.0;
        for (int i = 0; i < frames; i++)
        {
            double mono = 0.5 * (interleaved[i * 2] + interleaved[i * 2 + 1]) - meanD;
            varSum += mono * mono;
        }

        double stdD = Math.Sqrt(varSum / frames);
        mean = (float)meanD;
        std = stdD < 1e-5 ? 1f : (float)stdD;
    }

    private static void FillPlanarInputBuffer(
        float[] interleaved,
        int frames,
        float mean,
        float std,
        bool normalize,
        float[] floatBuf,
        Float16[]? fp16Buf)
    {
        float invStd = normalize ? (1f / std) : 1f;
        float offset = normalize ? mean : 0f;

        if (fp16Buf is null)
        {
            Span<float> left = floatBuf.AsSpan(0, frames);
            Span<float> right = floatBuf.AsSpan(frames, frames);

            for (int i = 0; i < frames; i++)
            {
                left[i] = (interleaved[i * 2] - offset) * invStd;
                right[i] = (interleaved[i * 2 + 1] - offset) * invStd;
            }
        }
        else
        {
            // Zero-overhead IEEE-754 binary16 conversion via Half <-> Float16 memory cast.
            Span<Half> halfSpan = MemoryMarshal.Cast<Float16, Half>(fp16Buf.AsSpan());
            Span<Half> left = halfSpan[..frames];
            Span<Half> right = halfSpan[frames..(frames * 2)];

            for (int i = 0; i < frames; i++)
            {
                left[i] = (Half)((interleaved[i * 2] - offset) * invStd);
                right[i] = (Half)((interleaved[i * 2 + 1] - offset) * invStd);
            }
        }
    }

    private static void AccumulateModelOutputs(
        DisposableNamedOnnxValue outputValue,
        ModelArchitecture arch,
        float[] inputInterleaved,
        int chunkFrames,
        long chunkStartPadded,
        int ringSize,
        float[] window,
        float std,
        bool denormalize,
        Dictionary<string, float[]> stemRings,
        float[] weightRing,
        Lr4CrossoverStereo? twoStemBassSplitter)
    {
        float scale = denormalize ? std : 1f;

        // Read output tensor into a flat float view (supports both Float32 and Float16 outputs).
        ReadOnlySpan<float> flatOut;
        int[] outDims;

        if (arch.OutputIsFloat16)
        {
            var fp16Tensor = outputValue.AsTensor<Float16>();
            outDims = [.. fp16Tensor.Dimensions];
            float[] fp16Scratch = new float[(int)fp16Tensor.Length];
            if (fp16Tensor is DenseTensor<Float16> denseFp16)
            {
                ReadOnlySpan<Half> halfSrc = MemoryMarshal.Cast<Float16, Half>(denseFp16.Buffer.Span);
                for (int i = 0; i < halfSrc.Length; i++)
                    fp16Scratch[i] = (float)halfSrc[i];
            }
            else
            {
                int k = 0;
                foreach (var val in fp16Tensor)
                {
                    Float16 tmp = val;
                    fp16Scratch[k++] = (float)MemoryMarshal.Cast<Float16, Half>(MemoryMarshal.CreateReadOnlySpan(ref tmp, 1))[0];
                }
            }
            flatOut = fp16Scratch;
        }
        else
        {
            var f32Tensor = outputValue.AsTensor<float>();
            outDims = [.. f32Tensor.Dimensions];
            if (f32Tensor is DenseTensor<float> denseF32)
            {
                flatOut = denseF32.Buffer.Span;
            }
            else
            {
                float[] materialized = [.. f32Tensor];
                flatOut = materialized;
            }
        }

        // NaN / Infinity guard before contaminating output audio
        for (int i = 0; i < flatOut.Length; i++)
        {
            if (!float.IsFinite(flatOut[i]))
                throw new OnnxNumericalInstabilityException("ONNX model emitted non-finite (NaN/Infinity) audio samples.");
        }

        float[] vocalsRing = stemRings[StemKey.Vocals];
        float[] instRing = stemRings[StemKey.Instrumental];
        float[] bassRing = stemRings[StemKey.Bass];
        stemRings.TryGetValue(StemKey.Drums, out float[]? drumsRing);
        stemRings.TryGetValue(StemKey.Other, out float[]? otherRing);
        stemRings.TryGetValue(StemKey.Guitar, out float[]? guitarRing);
        stemRings.TryGetValue(StemKey.Piano, out float[]? pianoRing);

        if (outDims.Length == 4 && outDims[1] >= 4)
        {
            // Layout: [1, numStems, 2, T]
            int tLen = Math.Min(chunkFrames, outDims[3]);
            int stemStride = outDims[2] * outDims[3];
            int chStride = outDims[3];

            int idxDrums = arch.GetStemIndex(StemKey.Drums, 0);
            int idxBass = arch.GetStemIndex(StemKey.Bass, 1);
            int idxOther = arch.GetStemIndex(StemKey.Other, 2);
            int idxVocals = arch.GetStemIndex(StemKey.Vocals, 3);
            int idxGuitar = outDims[1] >= 6 ? arch.GetStemIndex(StemKey.Guitar, 4) : -1;
            int idxPiano = outDims[1] >= 6 ? arch.GetStemIndex(StemKey.Piano, 5) : -1;

            for (int i = 0; i < tLen; i++)
            {
                int slot = (int)((chunkStartPadded + i) % ringSize);
                int dst = slot * 2;
                float w = window[i];
                float ws = w * scale;

                float dL = flatOut[idxDrums * stemStride + i] * ws;
                float dR = flatOut[idxDrums * stemStride + chStride + i] * ws;

                float bL = flatOut[idxBass * stemStride + i] * ws;
                float bR = flatOut[idxBass * stemStride + chStride + i] * ws;

                float oL = flatOut[idxOther * stemStride + i] * ws;
                float oR = flatOut[idxOther * stemStride + chStride + i] * ws;

                float vL = flatOut[idxVocals * stemStride + i] * ws;
                float vR = flatOut[idxVocals * stemStride + chStride + i] * ws;

                float instL = dL + oL;
                float instR = dR + oR;

                if (idxGuitar >= 0)
                {
                    float gL = flatOut[idxGuitar * stemStride + i] * ws;
                    float gR = flatOut[idxGuitar * stemStride + chStride + i] * ws;
                    instL += gL;
                    instR += gR;
                    if (guitarRing is not null) { guitarRing[dst] += gL; guitarRing[dst + 1] += gR; }
                }

                if (idxPiano >= 0)
                {
                    float pL = flatOut[idxPiano * stemStride + i] * ws;
                    float pR = flatOut[idxPiano * stemStride + chStride + i] * ws;
                    instL += pL;
                    instR += pR;
                    if (pianoRing is not null) { pianoRing[dst] += pL; pianoRing[dst + 1] += pR; }
                }

                vocalsRing[dst] += vL;
                vocalsRing[dst + 1] += vR;

                bassRing[dst] += bL;
                bassRing[dst + 1] += bR;

                instRing[dst] += instL;
                instRing[dst + 1] += instR;

                if (drumsRing is not null) { drumsRing[dst] += dL; drumsRing[dst + 1] += dR; }
                if (otherRing is not null) { otherRing[dst] += oL; otherRing[dst + 1] += oR; }

                weightRing[slot] += w;
            }
        }
        else
        {
            // 2-stem [1, 2, 2, T] or single-vocal [1, 2, T] model:
            // Extract sub-bass cleanly from accompaniment via phase-coherent LR4 crossover so Bass is never silent.
            bool is4D = outDims.Length == 4;
            int tLen = Math.Min(chunkFrames, is4D ? outDims[3] : outDims[2]);
            int chStride = is4D ? outDims[3] : outDims[2];
            int vocalStemBase = is4D ? (arch.GetStemIndex(StemKey.Vocals, Math.Min(1, outDims[1] - 1)) * outDims[2] * outDims[3]) : 0;

            for (int i = 0; i < tLen; i++)
            {
                int slot = (int)((chunkStartPadded + i) % ringSize);
                int dst = slot * 2;
                float w = window[i];

                float vL = flatOut[vocalStemBase + i] * scale;
                float vR = flatOut[vocalStemBase + chStride + i] * scale;

                float accompL = inputInterleaved[i * 2] - vL;
                float accompR = inputInterleaved[i * 2 + 1] - vR;

                float bL, bR, iL, iR;
                if (twoStemBassSplitter is not null)
                {
                    twoStemBassSplitter.Split(accompL, accompR, out bL, out bR, out iL, out iR);
                }
                else
                {
                    bL = 0f; bR = 0f; iL = accompL; iR = accompR;
                }

                vocalsRing[dst] += vL * w;
                vocalsRing[dst + 1] += vR * w;

                bassRing[dst] += bL * w;
                bassRing[dst + 1] += bR * w;

                instRing[dst] += iL * w;
                instRing[dst + 1] += iR * w;

                weightRing[slot] += w;
            }
        }
    }

    private static long FlushFinalizedRingFrames(
        Dictionary<string, float[]> stemRings,
        float[] weightRing,
        int ringSize,
        long fromPadded,
        long toPaddedExclusive,
        int leftPadFrames,
        long? actualRealFrames,
        float[] scratchInterleaved,
        AtomicStemOutputManager outputManager,
        int passIndex)
    {
        if (toPaddedExclusive <= fromPadded)
            return 0;

        long realStart = Math.Max(0, fromPadded - leftPadFrames);
        long realEndExclusive = toPaddedExclusive - leftPadFrames;
        if (actualRealFrames.HasValue)
            realEndExclusive = Math.Min(realEndExclusive, actualRealFrames.Value);

        int emitCount = realEndExclusive > realStart ? (int)(realEndExclusive - realStart) : 0;

        if (emitCount > 0)
        {
            if (scratchInterleaved.Length < emitCount * 2)
                scratchInterleaved = new float[emitCount * 2];

            foreach (var (stemKey, ring) in stemRings)
            {
                for (int i = 0; i < emitCount; i++)
                {
                    long paddedIdx = leftPadFrames + realStart + i;
                    int slot = (int)(paddedIdx % ringSize);
                    float invW = weightRing[slot] > 1e-6f ? (1f / weightRing[slot]) : 0f;

                    scratchInterleaved[i * 2] = ring[slot * 2] * invW;
                    scratchInterleaved[i * 2 + 1] = ring[slot * 2 + 1] * invW;
                }

                outputManager.WritePassFrames(stemKey, passIndex, scratchInterleaved, emitCount);
            }
        }

        // Clear all flushed slots in ring buffers
        for (long p = fromPadded; p < toPaddedExclusive; p++)
        {
            int slot = (int)(p % ringSize);
            weightRing[slot] = 0f;
            foreach (var ring in stemRings.Values)
            {
                ring[slot * 2] = 0f;
                ring[slot * 2 + 1] = 0f;
            }
        }

        return emitCount;
    }

    // =========================================================================
    // TRUE STFT SPECTRAL MASKING FALLBACK (4096-PT HANN, 75% OVERLAP, ZERO COMB)
    // =========================================================================

    private static SeparatedStemsResult RunStftSpectralFallback(
        string inputPath,
        string baseOutDir,
        StemSeparationOptions opts,
        IProgress<StemSeparationProgress>? progress,
        Stopwatch sw,
        string? fallbackReason,
        CancellationToken ct)
    {
        const int fftSize = 4096;
        const int fftLog2 = 12;
        const int hopSize = fftSize / 4; // 75% overlap (1024 frames)
        const int halfBins = (fftSize / 2) + 1;
        const int leftPadFrames = fftSize - hopSize; // Guarantees exact 4x COLA overlap starting at frame 0

        using var reader = new AudioFileReader(inputPath);
        int sr = reader.WaveFormat.SampleRate;
        bool isMonoSource = reader.WaveFormat.Channels == 1;

        string activeProvider = isMonoSource ? "SpectralSTFT-MonoHPSS" : "SpectralSTFT-StereoCoherence";
        if (isMonoSource)
        {
            const string monoNote = "Mono source detected — switched to harmonic/percussive spectral prominence masking.";
            fallbackReason = string.IsNullOrEmpty(fallbackReason) ? monoNote : $"{fallbackReason} {monoNote}";
        }

        progress?.Report(new StemSeparationProgress(2, "Running 4096-pt STFT spectral stem separation...", activeProvider));

        ISampleProvider stereoProvider = CreateNormalizedStereoProvider(reader, sr);
        var paddedStream = new ReflectedPaddedStereoStream(stereoProvider, leftPadFrames, leftPadFrames + fftSize);
        long estimatedFrames = EstimateTotalFrames(inputPath, sr);

        string[] stemKeys = [StemKey.Vocals, StemKey.Instrumental, StemKey.Bass];
        using var atomicOutput = new AtomicStemOutputManager(baseOutDir, stemKeys, sr, opts.OutputFormat, useMultiPassFloatTemp: false);
        atomicOutput.BeginPass();

        // Periodic Hann analysis & synthesis window
        float[] hann = new float[fftSize];
        for (int i = 0; i < fftSize; i++)
            hann[i] = 0.5f * (1f - MathF.Cos(2f * MathF.PI * i / fftSize));

        // Precompute smooth raised-cosine frequency band weights
        float[] bassBand = new float[halfBins];
        float[] vocalBand = new float[halfBins];
        float binHz = (float)sr / fftSize;

        for (int k = 0; k < halfBins; k++)
        {
            float hz = k * binHz;

            // Sub-bass: 1.0 below 115 Hz, smooth cosine roll-off to 0.0 at 185 Hz
            if (hz <= 115f) bassBand[k] = 1f;
            else if (hz < 185f) bassBand[k] = 0.5f * (1f + MathF.Cos(MathF.PI * (hz - 115f) / 70f));
            else bassBand[k] = 0f;

            // Vocal presence band: cosine fade-in 150–260 Hz, flat 260–5200 Hz, cosine fade-out 5200–9600 Hz
            if (hz <= 150f || hz >= 9600f) vocalBand[k] = 0f;
            else if (hz < 260f) vocalBand[k] = 0.5f * (1f - MathF.Cos(MathF.PI * (hz - 150f) / 110f));
            else if (hz <= 5200f) vocalBand[k] = 1f;
            else vocalBand[k] = 0.5f * (1f + MathF.Cos(MathF.PI * (hz - 5200f) / 4400f));
        }

        // Buffers for STFT analysis & synthesis
        float[] inWindow = new float[fftSize * 2];
        float[] hopBuf = new float[hopSize * 2];

        var fftL = new Complex[fftSize];
        var fftR = new Complex[fftSize];
        var vocFftL = new Complex[fftSize];
        var vocFftR = new Complex[fftSize];
        var basFftL = new Complex[fftSize];
        var basFftR = new Complex[fftSize];
        var insFftL = new Complex[fftSize];
        var insFftR = new Complex[fftSize];

        float[] rawMask = new float[halfBins];
        float[] freqSmoothedMask = new float[halfBins];
        float[] smoothMask = new float[halfBins];

        // Mono HPSS sliding time-magnitude ring (9 frames ~ 200ms)
        const int hpssFrames = 9;
        float[]? monoMagHistory = isMonoSource ? new float[hpssFrames * halfBins] : null;
        float[]? medianScratch = isMonoSource ? new float[hpssFrames] : null;
        int hpssWriteFrame = 0;

        // Overlap-add synthesis buffers
        float[] vocOla = new float[fftSize * 2];
        float[] basOla = new float[fftSize * 2];
        float[] insOla = new float[fftSize * 2];
        float[] weightOla = new float[fftSize];

        float[] outVocHop = new float[hopSize * 2];
        float[] outBasHop = new float[hopSize * 2];
        float[] outInsHop = new float[hopSize * 2];

        // Prime initial fftSize - hopSize frames into input window
        paddedStream.ReadFrames(inWindow, hopSize, fftSize - hopSize);

        long totalPaddedConsumed = 0;
        long realFramesEmitted = 0;
        int frameIndex = 0;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            // Shift input window left by hopSize and append next hop
            Buffer.BlockCopy(inWindow, hopSize * 2 * sizeof(float), inWindow, 0, (fftSize - hopSize) * 2 * sizeof(float));
            int read = paddedStream.ReadFrames(hopBuf, 0, hopSize);
            if (read > 0)
                Buffer.BlockCopy(hopBuf, 0, inWindow, (fftSize - hopSize) * 2 * sizeof(float), read * 2 * sizeof(float));
            if (read < hopSize)
                Array.Clear(inWindow, (fftSize - hopSize + read) * 2, (hopSize - read) * 2);

            // Window & Forward FFT
            for (int i = 0; i < fftSize; i++)
            {
                float w = hann[i];
                fftL[i].X = inWindow[i * 2] * w;
                fftL[i].Y = 0f;
                if (!isMonoSource)
                {
                    fftR[i].X = inWindow[i * 2 + 1] * w;
                    fftR[i].Y = 0f;
                }
            }

            FastFourierTransform.FFT(true, fftLog2, fftL);
            if (!isMonoSource)
                FastFourierTransform.FFT(true, fftLog2, fftR);

            // Compute raw spectral vocal mask
            if (isMonoSource)
            {
                int rowOffset = hpssWriteFrame * halfBins;
                for (int k = 0; k < halfBins; k++)
                {
                    float re = fftL[k].X;
                    float im = fftL[k].Y;
                    monoMagHistory![rowOffset + k] = MathF.Sqrt(re * re + im * im);
                }
                hpssWriteFrame = (hpssWriteFrame + 1) % hpssFrames;

                for (int k = 0; k < halfBins; k++)
                {
                    if (vocalBand[k] <= 1e-5f)
                    {
                        rawMask[k] = 0f;
                        continue;
                    }

                    // Temporal median (sustained harmonic estimate)
                    for (int t = 0; t < hpssFrames; t++)
                        medianScratch![t] = monoMagHistory![t * halfBins + k];
                    float harmonicEst = MedianSmall(medianScratch!, hpssFrames);

                    // Frequency neighborhood median (broadband percussive estimate)
                    int fCount = 0;
                    int kStart = Math.Max(0, k - 4);
                    int kEnd = Math.Min(halfBins - 1, k + 4);
                    for (int fk = kStart; fk <= kEnd; fk++)
                        medianScratch![fCount++] = monoMagHistory![rowOffset + fk];
                    float percussiveEst = MedianSmall(medianScratch!, fCount);

                    float h2 = harmonicEst * harmonicEst;
                    float p2 = percussiveEst * percussiveEst;
                    float wienerH = h2 / (h2 + p2 + 1e-12f);
                    rawMask[k] = vocalBand[k] * wienerH * 0.85f;
                }
            }
            else
            {
                for (int k = 0; k < halfBins; k++)
                {
                    if (vocalBand[k] <= 1e-5f)
                    {
                        rawMask[k] = 0f;
                        continue;
                    }

                    float lRe = fftL[k].X, lIm = fftL[k].Y;
                    float rRe = fftR[k].X, rIm = fftR[k].Y;

                    float mRe = 0.5f * (lRe + rRe), mIm = 0.5f * (lIm + rIm);
                    float sRe = 0.5f * (lRe - rRe), sIm = 0.5f * (lIm - rIm);

                    float pL = lRe * lRe + lIm * lIm;
                    float pR = rRe * rRe + rIm * rIm;
                    float pM = mRe * mRe + mIm * mIm;
                    float pS = sRe * sRe + sIm * sIm;

                    // Soft Wiener center-panning coherence * L/R amplitude symmetry
                    float centerRatio = pM / (pM + pS + 1e-12f);
                    float lrSymmetry = (2f * MathF.Sqrt(pL * pR)) / (pL + pR + 1e-12f);
                    float softMask = MathF.Pow(Math.Clamp(centerRatio * lrSymmetry, 0f, 1f), 1.6f);
                    rawMask[k] = vocalBand[k] * softMask;
                }
            }

            // 3-bin frequency smoothing + attack/release temporal smoothing (eliminates watery musical noise)
            for (int k = 0; k < halfBins; k++)
            {
                float prev = k > 0 ? rawMask[k - 1] : rawMask[k];
                float curr = rawMask[k];
                float next = k + 1 < halfBins ? rawMask[k + 1] : rawMask[k];
                freqSmoothedMask[k] = 0.25f * prev + 0.50f * curr + 0.25f * next;

                float target = freqSmoothedMask[k];
                float coeff = target > smoothMask[k] ? 0.35f : 0.65f; // Fast attack, smooth release
                smoothMask[k] = coeff * smoothMask[k] + (1f - coeff) * target;
            }

            // Apply phase-coherent partition-of-unity masks (Vocals + Bass + Instrumental == Original)
            for (int k = 0; k < halfBins; k++)
            {
                float mBass = bassBand[k];
                float mVoc = smoothMask[k] * (1f - mBass);
                float mInst = MathF.Max(0f, 1f - mVoc - mBass);

                float lRe = fftL[k].X, lIm = fftL[k].Y;
                float rRe = isMonoSource ? lRe : fftR[k].X;
                float rIm = isMonoSource ? lIm : fftR[k].Y;

                vocFftL[k].X = lRe * mVoc; vocFftL[k].Y = lIm * mVoc;
                vocFftR[k].X = rRe * mVoc; vocFftR[k].Y = rIm * mVoc;

                basFftL[k].X = lRe * mBass; basFftL[k].Y = lIm * mBass;
                basFftR[k].X = rRe * mBass; basFftR[k].Y = rIm * mBass;

                insFftL[k].X = lRe * mInst; insFftL[k].Y = lIm * mInst;
                insFftR[k].X = rRe * mInst; insFftR[k].Y = rIm * mInst;

                // Mirror Hermitian conjugates for real-valued inverse FFT
                if (k > 0 && k < fftSize / 2)
                {
                    int mirror = fftSize - k;
                    vocFftL[mirror].X = vocFftL[k].X; vocFftL[mirror].Y = -vocFftL[k].Y;
                    vocFftR[mirror].X = vocFftR[k].X; vocFftR[mirror].Y = -vocFftR[k].Y;

                    basFftL[mirror].X = basFftL[k].X; basFftL[mirror].Y = -basFftL[k].Y;
                    basFftR[mirror].X = basFftR[k].X; basFftR[mirror].Y = -basFftR[k].Y;

                    insFftL[mirror].X = insFftL[k].X; insFftL[mirror].Y = -insFftL[k].Y;
                    insFftR[mirror].X = insFftR[k].X; insFftR[mirror].Y = -insFftR[k].Y;
                }
            }

            // Inverse FFT
            FastFourierTransform.FFT(false, fftLog2, vocFftL);
            FastFourierTransform.FFT(false, fftLog2, basFftL);
            FastFourierTransform.FFT(false, fftLog2, insFftL);
            if (!isMonoSource)
            {
                FastFourierTransform.FFT(false, fftLog2, vocFftR);
                FastFourierTransform.FFT(false, fftLog2, basFftR);
                FastFourierTransform.FFT(false, fftLog2, insFftR);
            }

            // Synthesis window & overlap-add accumulation
            for (int i = 0; i < fftSize; i++)
            {
                float w = hann[i];
                int dst = i * 2;

                float vL = vocFftL[i].X * w;
                float vR = (isMonoSource ? vocFftL[i].X : vocFftR[i].X) * w;
                vocOla[dst] += vL;
                vocOla[dst + 1] += vR;

                float bL = basFftL[i].X * w;
                float bR = (isMonoSource ? basFftL[i].X : basFftR[i].X) * w;
                basOla[dst] += bL;
                basOla[dst + 1] += bR;

                float iL = insFftL[i].X * w;
                float iR = (isMonoSource ? insFftL[i].X : insFftR[i].X) * w;
                insOla[dst] += iL;
                insOla[dst + 1] += iR;

                weightOla[i] += w * w;
            }

            // Flush oldest hopSize samples once past the left pre-pad region
            long hopRealStart = totalPaddedConsumed - leftPadFrames;
            if (hopRealStart + hopSize > 0)
            {
                int skipInHop = hopRealStart < 0 ? (int)(-hopRealStart) : 0;
                int available = hopSize - skipInHop;
                if (paddedStream.EndOfRealAudioReached)
                {
                    long remaining = paddedStream.ActualRealFrames - realFramesEmitted;
                    available = (int)Math.Min(available, Math.Max(0, remaining));
                }

                if (available > 0)
                {
                    for (int i = 0; i < available; i++)
                    {
                        int srcIdx = skipInHop + i;
                        float invW = weightOla[srcIdx] > 1e-6f ? (1f / weightOla[srcIdx]) : 0f;
                        int src = srcIdx * 2;
                        int dst = i * 2;

                        outVocHop[dst] = vocOla[src] * invW;
                        outVocHop[dst + 1] = vocOla[src + 1] * invW;

                        outBasHop[dst] = basOla[src] * invW;
                        outBasHop[dst + 1] = basOla[src + 1] * invW;

                        outInsHop[dst] = insOla[src] * invW;
                        outInsHop[dst + 1] = insOla[src + 1] * invW;
                    }

                    atomicOutput.WritePassFrames(StemKey.Vocals, 0, outVocHop, available);
                    atomicOutput.WritePassFrames(StemKey.Bass, 0, outBasHop, available);
                    atomicOutput.WritePassFrames(StemKey.Instrumental, 0, outInsHop, available);
                    realFramesEmitted += available;
                }
            }

            // Shift OLA buffers left by hopSize
            int tailFloats = (fftSize - hopSize) * 2;
            Buffer.BlockCopy(vocOla, hopSize * 2 * sizeof(float), vocOla, 0, tailFloats * sizeof(float));
            Buffer.BlockCopy(basOla, hopSize * 2 * sizeof(float), basOla, 0, tailFloats * sizeof(float));
            Buffer.BlockCopy(insOla, hopSize * 2 * sizeof(float), insOla, 0, tailFloats * sizeof(float));
            Buffer.BlockCopy(weightOla, hopSize * sizeof(float), weightOla, 0, (fftSize - hopSize) * sizeof(float));

            Array.Clear(vocOla, tailFloats, hopSize * 2);
            Array.Clear(basOla, tailFloats, hopSize * 2);
            Array.Clear(insOla, tailFloats, hopSize * 2);
            Array.Clear(weightOla, fftSize - hopSize, hopSize);

            totalPaddedConsumed += hopSize;
            frameIndex++;

            if ((frameIndex & 7) == 0 && estimatedFrames > 0)
            {
                int pct = (int)Math.Clamp(5 + (realFramesEmitted * 90L) / estimatedFrames, 5, 95);
                progress?.Report(new StemSeparationProgress(pct, "STFT Spectral Masking & Overlap-Add...", activeProvider));
            }

            if (paddedStream.EndOfRealAudioReached && realFramesEmitted >= paddedStream.ActualRealFrames)
                break;

            if (read == 0 && paddedStream.EndOfRealAudioReached)
                break;
        }

        atomicOutput.EndPass();
        var committed = atomicOutput.FinalizeAndCommit(1, ct);

        sw.Stop();
        progress?.Report(new StemSeparationProgress(100, "STFT Spectral Stem Separation complete.", activeProvider));

        return new SeparatedStemsResult(
            VocalsPath: committed[StemKey.Vocals],
            InstrumentalPath: committed[StemKey.Instrumental],
            BassPath: committed[StemKey.Bass],
            UsedOnnxModel: false,
            AllStems: committed,
            ExecutionProvider: activeProvider,
            ModelFileName: null,
            Elapsed: sw.Elapsed,
            FallbackReason: fallbackReason);
    }

    private static float MedianSmall(float[] values, int count)
    {
        if (count <= 0) return 0f;
        // Insertion sort is faster than Array.Sort for <= 9 elements and allocates nothing.
        for (int i = 1; i < count; i++)
        {
            float key = values[i];
            int j = i - 1;
            while (j >= 0 && values[j] > key)
            {
                values[j + 1] = values[j];
                j--;
            }
            values[j + 1] = key;
        }
        return values[count / 2];
    }

    // =========================================================================
    // SESSION MANAGEMENT, HARDWARE EP PROBING & MODEL ARCHITECTURE INSPECTION
    // =========================================================================

    private CachedOnnxSession GetOrCreateSession(
        string modelPath,
        ExecutionProviderPreference preference,
        int? cpuIntraOpThreads)
    {
        string normalizedPath = Path.GetFullPath(modelPath);
        long lastWriteTicks = File.GetLastWriteTimeUtc(normalizedPath).Ticks;
        var cacheKey = new SessionCacheKey(normalizedPath, preference, lastWriteTicks);

        return _sessionCache.GetOrAdd(cacheKey, _ => CreateSessionWithHardwareProbe(normalizedPath, preference, cpuIntraOpThreads));
    }

    private void EvictSessionsForModel(string modelPath)
    {
        string normalized = Path.GetFullPath(modelPath);
        SessionCacheKey[] matchingKeys =
        [
            .. _sessionCache.Keys.Where(k => k.ModelPath.Equals(normalized, StringComparison.OrdinalIgnoreCase))
        ];

        foreach (var key in matchingKeys)
        {
            if (_sessionCache.TryRemove(key, out var cached))
                cached.Dispose();
        }
    }

    private static CachedOnnxSession CreateSessionWithHardwareProbe(
        string modelPath,
        ExecutionProviderPreference preference,
        int? cpuIntraOpThreads)
    {
        string[] candidates = preference switch
        {
            ExecutionProviderPreference.Cuda => ["CUDA", "CPU"],
            ExecutionProviderPreference.DirectML => ["DirectML", "CPU"],
            ExecutionProviderPreference.Cpu => ["CPU"],
            _ => ["CUDA", "DirectML", "CPU"]
        };

        Exception? lastError = null;
        foreach (string provider in candidates)
        {
            using var opts = BuildSessionOptions(provider, cpuIntraOpThreads, out bool attached);
            if (!attached && provider != "CPU")
                continue;

            try
            {
                var session = new InferenceSession(modelPath, opts);
                var arch = InspectModelArchitecture(session, modelPath);
                return new CachedOnnxSession(modelPath, provider, session, arch);
            }
            catch (Exception ex) when (provider != "CPU")
            {
                lastError = ex;
            }
        }

        throw new InvalidOperationException($"Failed to initialize ONNX Runtime session for '{Path.GetFileName(modelPath)}'.", lastError);
    }

    private static SessionOptions BuildSessionOptions(string provider, int? cpuIntraOpThreads, out bool attached)
    {
        var opts = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            EnableCpuMemArena = true
        };

        int threads = cpuIntraOpThreads ?? Math.Max(1, Environment.ProcessorCount - 1);
        opts.IntraOpNumThreads = threads;
        opts.InterOpNumThreads = 1;

        if (provider == "CPU")
        {
            opts.EnableMemoryPattern = true;
            attached = true;
            return opts;
        }

        // Reflection-safe EP probing so this file compiles regardless of which OnnxRuntime NuGet flavor is installed.
        if (provider == "CUDA")
        {
            opts.EnableMemoryPattern = true;
            attached = TryInvokeProviderMethod(opts, "AppendExecutionProvider_CUDA", 0);
            return opts;
        }

        if (provider == "DirectML")
        {
            // DirectML requires EnableMemoryPattern = false and sequential execution for stability.
            opts.EnableMemoryPattern = false;
            attached = TryInvokeProviderMethod(opts, "AppendExecutionProvider_DML", 0);
            return opts;
        }

        attached = false;
        return opts;
    }

    private static bool TryInvokeProviderMethod(SessionOptions opts, string methodName, int deviceId)
    {
        try
        {
            MethodInfo? method = typeof(SessionOptions).GetMethod(
                methodName,
                BindingFlags.Public | BindingFlags.Instance,
                binder: null,
                types: [typeof(int)],
                modifiers: null);

            if (method is null)
                return false;

            method.Invoke(opts, [deviceId]);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static ModelArchitecture InspectModelArchitecture(InferenceSession session, string modelPath)
    {
        if (session.InputMetadata.Count == 0 || session.OutputMetadata.Count == 0)
            throw new InvalidOperationException("ONNX model has no inputs or outputs.");

        if (session.InputMetadata.Count > 1)
        {
            string sig = string.Join(", ", session.InputMetadata.Select(kv => $"{kv.Key}[{string.Join("x", kv.Value.Dimensions)}]"));
            throw new NotSupportedException(
                $"Model '{Path.GetFileName(modelPath)}' expects {session.InputMetadata.Count} inputs ({sig}). " +
                "Single-input waveform Demucs/MDX ONNX models [1, 2, T] are required.");
        }

        var (inputName, inMeta) = session.InputMetadata.First();
        var (outputName, outMeta) = session.OutputMetadata.First();

        if (inMeta.Dimensions.Length != 3)
            throw new NotSupportedException(
                $"Unsupported ONNX input rank {inMeta.Dimensions.Length} on '{inputName}'. Expected 3D waveform tensor [batch, 2, frames].");

        bool inputIsFp16 = inMeta.ElementDataType == TensorElementType.Float16;
        bool outputIsFp16 = outMeta.ElementDataType == TensorElementType.Float16;

        if (!inputIsFp16 && inMeta.ElementDataType != TensorElementType.Float)
            throw new NotSupportedException($"Unsupported ONNX input element type: {inMeta.ElementDataType}.");

        if (!outputIsFp16 && outMeta.ElementDataType != TensorElementType.Float)
            throw new NotSupportedException($"Unsupported ONNX output element type: {outMeta.ElementDataType}.");

        StemModelProfile profile = LoadModelProfile(session, modelPath);

        int? fixedChunkFrames = profile.ChunkFrames;
        if (!fixedChunkFrames.HasValue && inMeta.Dimensions[2] > 0)
            fixedChunkFrames = inMeta.Dimensions[2];

        int stemCount = outMeta.Dimensions.Length == 4 && outMeta.Dimensions[1] > 0
            ? outMeta.Dimensions[1]
            : 2;

        string[] stemOrder = profile.StemOrder is { Length: > 0 }
            ? profile.StemOrder
            : stemCount switch
            {
                >= 6 => [StemKey.Drums, StemKey.Bass, StemKey.Other, StemKey.Vocals, StemKey.Guitar, StemKey.Piano],
                >= 4 => [StemKey.Drums, StemKey.Bass, StemKey.Other, StemKey.Vocals],
                _ => [StemKey.Instrumental, StemKey.Vocals]
            };

        return new ModelArchitecture(
            InputName: inputName,
            OutputName: outputName,
            SampleRate: profile.SampleRate > 0 ? profile.SampleRate : 44100,
            FixedChunkFrames: fixedChunkFrames,
            StemCount: stemCount,
            StemOrder: stemOrder,
            InputIsFloat16: inputIsFp16,
            OutputIsFloat16: outputIsFp16,
            NormalizeInput: profile.NormalizeInput);
    }

    private static StemModelProfile LoadModelProfile(InferenceSession session, string modelPath)
    {
        // 1. Check for companion sidecar <modelname>.json
        string sidecarPath = Path.ChangeExtension(modelPath, ".json");
        if (File.Exists(sidecarPath))
        {
            try
            {
                string json = File.ReadAllText(sidecarPath);
                var parsed = JsonSerializer.Deserialize<StemModelProfile>(json, ProfileJsonOptions);
                if (parsed is not null)
                    return parsed;
            }
            catch
            {
                // Ignore malformed optional sidecar and fall through to ONNX metadata defaults
            }
        }

        // 2. Check ONNX CustomMetadataMap if model embeds stem metadata
        try
        {
            var meta = session.ModelMetadata.CustomMetadataMap;
            if (meta is not null && meta.Count > 0)
            {
                int sr = meta.TryGetValue("sample_rate", out var srStr) && int.TryParse(srStr, out int parsedSr)
                    ? parsedSr
                    : 44100;

                string[]? order = meta.TryGetValue("stems", out var stemsStr) && !string.IsNullOrWhiteSpace(stemsStr)
                    ? stemsStr.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    : null;

                int? chunk = meta.TryGetValue("chunk_frames", out var chunkStr) && int.TryParse(chunkStr, out int parsedChunk)
                    ? parsedChunk
                    : null;

                return new StemModelProfile { SampleRate = sr, StemOrder = order, ChunkFrames = chunk };
            }
        }
        catch
        {
            // Safe default
        }

        return new StemModelProfile();
    }

    // =========================================================================
    // AUDIO STREAMING, MULTI-CHANNEL DOWNMIX, LR4 CROSSOVER & ATOMIC FILE I/O
    // =========================================================================

    private static ISampleProvider CreateNormalizedStereoProvider(AudioFileReader reader, int targetSampleRate)
    {
        ISampleProvider provider = reader.WaveFormat.Channels == 2
            ? reader
            : new DownmixToStereoSampleProvider(reader);

        if (provider.WaveFormat.SampleRate != targetSampleRate)
            provider = new WdlResamplingSampleProvider(provider, targetSampleRate);

        return provider;
    }

    private static long EstimateTotalFrames(string inputPath, int targetSampleRate)
    {
        try
        {
            using var reader = new AudioFileReader(inputPath);
            return Math.Max(1L, (long)(reader.TotalTime.TotalSeconds * targetSampleRate));
        }
        catch
        {
            return 1L;
        }
    }

    /// <summary>
    /// Transparent C1-smooth soft-knee peak limiter (-1.0 dBFS threshold approaching -0.07 dBFS ceiling).
    /// Prevents harsh digital clipping and 24-bit/16-bit integer wrap-around.
    /// </summary>
    private static float SoftLimit(float x)
    {
        if (!float.IsFinite(x)) return 0f;

        const float threshold = 0.89125f; // -1.0 dBFS
        const float ceiling = 0.992f;     // -0.07 dBFS
        const float headroom = ceiling - threshold;

        float abs = MathF.Abs(x);
        if (abs <= threshold) return x;

        float excess = (abs - threshold) / headroom;
        float limited = threshold + headroom * MathF.Tanh(excess);
        return MathF.CopySign(limited, x);
    }

    private static class StemKey
    {
        public const string Vocals = "vocals";
        public const string Instrumental = "instrumental";
        public const string Bass = "bass";
        public const string Drums = "drums";
        public const string Other = "other";
        public const string Guitar = "guitar";
        public const string Piano = "piano";

        public static string GetFileName(string key) => key.ToLowerInvariant() switch
        {
            Vocals => "01_Vocals_Lead.wav",
            Instrumental => "02_Instrumental_Accompaniment.wav",
            Bass => "03_Sub_Bass.wav",
            Drums => "04_Drums_Percussion.wav",
            Other => "05_Other_Harmony.wav",
            Guitar => "06_Guitar.wav",
            Piano => "07_Piano_Keys.wav",
            _ => $"Stem_{key}.wav"
        };
    }

    private sealed record SessionCacheKey(string ModelPath, ExecutionProviderPreference Preference, long LastWriteTicks);

    private sealed record ModelArchitecture(
        string InputName,
        string OutputName,
        int SampleRate,
        int? FixedChunkFrames,
        int StemCount,
        string[] StemOrder,
        bool InputIsFloat16,
        bool OutputIsFloat16,
        bool NormalizeInput)
    {
        public int GetStemIndex(string stemName, int fallbackIndex)
        {
            for (int i = 0; i < StemOrder.Length; i++)
            {
                if (StemOrder[i].Equals(stemName, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return Math.Clamp(fallbackIndex, 0, Math.Max(0, StemCount - 1));
        }
    }

    private sealed class CachedOnnxSession(
        string modelPath,
        string activeProvider,
        InferenceSession session,
        ModelArchitecture architecture) : IDisposable
    {
        public string ModelPath { get; } = modelPath;
        public string ActiveProvider { get; } = activeProvider;
        public InferenceSession Session { get; } = session;
        public ModelArchitecture Architecture { get; } = architecture;
        public SemaphoreSlim ExecutionLock { get; } = new(1, 1);

        public void Dispose()
        {
            ExecutionLock.Dispose();
            Session.Dispose();
        }
    }

    private sealed class OnnxNumericalInstabilityException(string message) : Exception(message);

    /// <summary>
    /// Converts mono, 5.1 surround, or arbitrary N-channel audio safely into balanced stereo.
    /// </summary>
    private sealed class DownmixToStereoSampleProvider(ISampleProvider source) : ISampleProvider
    {
        private readonly int _srcChannels = source.WaveFormat.Channels;
        private float[] _srcBuffer = [];

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 2);

        public int Read(float[] buffer, int offset, int count)
        {
            int stereoFramesRequested = count / 2;
            if (stereoFramesRequested <= 0) return 0;

            int srcSamplesNeeded = stereoFramesRequested * _srcChannels;
            if (_srcBuffer.Length < srcSamplesNeeded)
                _srcBuffer = new float[srcSamplesNeeded];

            int srcRead = source.Read(_srcBuffer, 0, srcSamplesNeeded);
            int framesRead = srcRead / _srcChannels;

            if (_srcChannels == 1)
            {
                for (int i = 0; i < framesRead; i++)
                {
                    float s = _srcBuffer[i];
                    buffer[offset + i * 2] = s;
                    buffer[offset + i * 2 + 1] = s;
                }
            }
            else if (_srcChannels == 6)
            {
                // Standard ITU-R BS.775 5.1 downmix (FL, FR, C, LFE, BL, BR)
                const float cGain = 0.70710678f;
                const float norm = 0.58578644f; // 1 / (1 + sqrt(2)/2) headroom preservation
                for (int i = 0; i < framesRead; i++)
                {
                    int s = i * 6;
                    float fl = _srcBuffer[s];
                    float fr = _srcBuffer[s + 1];
                    float fc = _srcBuffer[s + 2];
                    float lfe = _srcBuffer[s + 3];
                    float bl = _srcBuffer[s + 4];
                    float br = _srcBuffer[s + 5];

                    buffer[offset + i * 2] = (fl + cGain * fc + cGain * bl + 0.5f * lfe) * norm;
                    buffer[offset + i * 2 + 1] = (fr + cGain * fc + cGain * br + 0.5f * lfe) * norm;
                }
            }
            else
            {
                float scale = 1f / MathF.Sqrt(_srcChannels * 0.5f);
                for (int i = 0; i < framesRead; i++)
                {
                    int s = i * _srcChannels;
                    float l = 0f, r = 0f;
                    for (int c = 0; c < _srcChannels; c++)
                    {
                        if ((c & 1) == 0) l += _srcBuffer[s + c];
                        else r += _srcBuffer[s + c];
                    }
                    buffer[offset + i * 2] = l * scale;
                    buffer[offset + i * 2 + 1] = r * scale;
                }
            }

            return framesRead * 2;
        }
    }

    /// <summary>
    /// Phase-coherent 4th-order Linkwitz-Riley (LR4) stereo crossover (LP4 + HP4 = 0 dB flat all-pass sum).
    /// </summary>
    private sealed class Lr4CrossoverStereo
    {
        private readonly BiQuadFilter _lpL1, _lpL2, _lpR1, _lpR2;
        private readonly BiQuadFilter _hpL1, _hpL2, _hpR1, _hpR2;

        public Lr4CrossoverStereo(int sampleRate, float cutoffHz)
        {
            const float butterworthQ = 0.70710678f;
            _lpL1 = BiQuadFilter.LowPassFilter(sampleRate, cutoffHz, butterworthQ);
            _lpL2 = BiQuadFilter.LowPassFilter(sampleRate, cutoffHz, butterworthQ);
            _lpR1 = BiQuadFilter.LowPassFilter(sampleRate, cutoffHz, butterworthQ);
            _lpR2 = BiQuadFilter.LowPassFilter(sampleRate, cutoffHz, butterworthQ);

            _hpL1 = BiQuadFilter.HighPassFilter(sampleRate, cutoffHz, butterworthQ);
            _hpL2 = BiQuadFilter.HighPassFilter(sampleRate, cutoffHz, butterworthQ);
            _hpR1 = BiQuadFilter.HighPassFilter(sampleRate, cutoffHz, butterworthQ);
            _hpR2 = BiQuadFilter.HighPassFilter(sampleRate, cutoffHz, butterworthQ);
        }

        public void Split(float inL, float inR, out float lowL, out float lowR, out float highL, out float highR)
        {
            lowL = _lpL2.Transform(_lpL1.Transform(inL));
            lowR = _lpR2.Transform(_lpR1.Transform(inR));
            highL = _hpL2.Transform(_hpL1.Transform(inL));
            highR = _hpR2.Transform(_hpR1.Transform(inR));
        }
    }

    /// <summary>
    /// Streams stereo audio with O(padSize) memory while synthesizing exact mirror-reflected
    /// padding at both the start and end boundaries to eliminate edge transients.
    /// </summary>
    private sealed class ReflectedPaddedStereoStream
    {
        private readonly ISampleProvider _source;
        private readonly int _leftPadFrames;
        private readonly int _rightPadFrames;

        private readonly float[] _headBuffer;
        private int _headValidFrames;
        private int _headReadCursor;
        private bool _primed;

        private readonly float[] _tailRing;
        private int _tailCount;
        private int _tailWritePos;

        private int _leftEmitted;
        private int _rightEmitted;
        private bool _sourceEof;

        public bool EndOfRealAudioReached => _sourceEof && _headReadCursor >= _headValidFrames;
        public long ActualRealFrames { get; private set; }

        public ReflectedPaddedStereoStream(ISampleProvider source, int leftPadFrames, int rightPadFrames)
        {
            _source = source;
            _leftPadFrames = Math.Max(0, leftPadFrames);
            _rightPadFrames = Math.Max(0, rightPadFrames);

            int headCap = Math.Max(1, _leftPadFrames);
            int tailCap = Math.Max(1, _rightPadFrames);
            _headBuffer = new float[headCap * 2];
            _tailRing = new float[tailCap * 2];
        }

        private void EnsurePrimed()
        {
            if (_primed) return;
            _primed = true;

            int neededSamples = _headBuffer.Length;
            int totalRead = 0;
            while (totalRead < neededSamples)
            {
                int r = _source.Read(_headBuffer, totalRead, neededSamples - totalRead);
                if (r <= 0)
                {
                    _sourceEof = true;
                    break;
                }
                totalRead += r;
            }

            _headValidFrames = totalRead / 2;
            ActualRealFrames = _headValidFrames;
            RecordIntoTail(_headBuffer, _headValidFrames);
        }

        public int ReadFrames(float[] destInterleaved, int destFrameOffset, int framesRequested)
        {
            EnsurePrimed();
            int written = 0;

            // Phase 1: Left mirror reflection padding
            while (written < framesRequested && _leftEmitted < _leftPadFrames)
            {
                if (_headValidFrames == 0)
                {
                    destInterleaved[(destFrameOffset + written) * 2] = 0f;
                    destInterleaved[(destFrameOffset + written) * 2 + 1] = 0f;
                }
                else
                {
                    int mirrorIdx = MirrorIndex(_leftPadFrames - _leftEmitted, _headValidFrames);
                    destInterleaved[(destFrameOffset + written) * 2] = _headBuffer[mirrorIdx * 2];
                    destInterleaved[(destFrameOffset + written) * 2 + 1] = _headBuffer[mirrorIdx * 2 + 1];
                }
                _leftEmitted++;
                written++;
            }

            // Phase 2: Drain primed head buffer (real audio)
            while (written < framesRequested && _headReadCursor < _headValidFrames)
            {
                int toCopy = Math.Min(framesRequested - written, _headValidFrames - _headReadCursor);
                Buffer.BlockCopy(
                    _headBuffer,
                    _headReadCursor * 2 * sizeof(float),
                    destInterleaved,
                    (destFrameOffset + written) * 2 * sizeof(float),
                    toCopy * 2 * sizeof(float));

                _headReadCursor += toCopy;
                written += toCopy;
            }

            // Phase 3: Stream remaining real audio directly from source
            while (written < framesRequested && !_sourceEof)
            {
                int samplesWanted = (framesRequested - written) * 2;
                int samplesRead = _source.Read(destInterleaved, (destFrameOffset + written) * 2, samplesWanted);
                if (samplesRead <= 0)
                {
                    _sourceEof = true;
                    break;
                }

                int framesRead = samplesRead / 2;
                RecordIntoTailSlice(destInterleaved, destFrameOffset + written, framesRead);
                ActualRealFrames += framesRead;
                written += framesRead;
            }

            // Phase 4: Right mirror reflection padding
            while (written < framesRequested && _rightEmitted < _rightPadFrames)
            {
                if (_tailCount == 0)
                {
                    destInterleaved[(destFrameOffset + written) * 2] = 0f;
                    destInterleaved[(destFrameOffset + written) * 2 + 1] = 0f;
                }
                else
                {
                    int tailCap = _tailRing.Length / 2;
                    int oldestPos = (_tailWritePos - _tailCount + tailCap) % tailCap;
                    int logicalIdx = MirrorIndex((_tailCount - 1) + 1 + _rightEmitted, _tailCount);
                    int ringSlot = (oldestPos + logicalIdx) % tailCap;

                    destInterleaved[(destFrameOffset + written) * 2] = _tailRing[ringSlot * 2];
                    destInterleaved[(destFrameOffset + written) * 2 + 1] = _tailRing[ringSlot * 2 + 1];
                }
                _rightEmitted++;
                written++;
            }

            return written;
        }

        private void RecordIntoTail(float[] src, int frameCount) => RecordIntoTailSlice(src, 0, frameCount);

        private void RecordIntoTailSlice(float[] src, int startFrame, int frameCount)
        {
            int tailCap = _tailRing.Length / 2;
            for (int i = 0; i < frameCount; i++)
            {
                _tailRing[_tailWritePos * 2] = src[(startFrame + i) * 2];
                _tailRing[_tailWritePos * 2 + 1] = src[(startFrame + i) * 2 + 1];
                _tailWritePos = (_tailWritePos + 1) % tailCap;
                if (_tailCount < tailCap) _tailCount++;
            }
        }

        private static int MirrorIndex(int i, int len)
        {
            if (len <= 1) return 0;
            int period = 2 * (len - 1);
            int m = i % period;
            if (m < 0) m += period;
            return m < len ? m : period - m;
        }
    }

    /// <summary>
    /// Manages atomic temporary file creation, multi-shift streaming accumulation,
    /// soft-limited WAV encoding, cleanup on failure/cancellation, and versioned fallback
    /// if a target WAV is locked by an active player.
    /// </summary>
    private sealed class AtomicStemOutputManager : IDisposable
    {
        private readonly string _targetDir;
        private readonly IReadOnlyList<string> _stemKeys;
        private readonly int _sampleRate;
        private readonly StemOutputFormat _outputFormat;
        private readonly bool _useMultiPassFloatTemp;
        private readonly string _runId = Guid.NewGuid().ToString("N")[..8];

        private readonly Dictionary<string, string> _tempWavPaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, WaveFileWriter> _directWriters = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _tempFloatPaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, FileStream> _floatStreams = new(StringComparer.OrdinalIgnoreCase);
        private readonly float[] _limitScratch = new float[8192];
        private bool _committed;
        private bool _disposed;

        public AtomicStemOutputManager(
            string targetDir,
            IReadOnlyList<string> stemKeys,
            int sampleRate,
            StemOutputFormat outputFormat,
            bool useMultiPassFloatTemp)
        {
            _targetDir = targetDir;
            _stemKeys = stemKeys;
            _sampleRate = sampleRate;
            _outputFormat = outputFormat;
            _useMultiPassFloatTemp = useMultiPassFloatTemp;

            Directory.CreateDirectory(_targetDir);
            WaveFormat wf = CreateWaveFormat(_sampleRate, _outputFormat);

            foreach (string key in _stemKeys)
            {
                string tmpWav = Path.Combine(_targetDir, $".{StemKey.GetFileName(key)}.{_runId}.tmp");
                _tempWavPaths[key] = tmpWav;

                if (_useMultiPassFloatTemp)
                {
                    string tmpF32 = Path.Combine(_targetDir, $".{key}.{_runId}.f32.tmp");
                    _tempFloatPaths[key] = tmpF32;
                    _floatStreams[key] = new FileStream(tmpF32, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 65536);
                }
                else
                {
                    _directWriters[key] = new WaveFileWriter(tmpWav, wf);
                }
            }
        }

        public void BeginPass()
        {
            if (!_useMultiPassFloatTemp) return;

            foreach (var fs in _floatStreams.Values)
                fs.Position = 0;
        }

        public void WritePassFrames(string stemKey, int passIndex, float[] interleaved, int frameCount)
        {
            if (frameCount <= 0) return;
            int sampleCount = frameCount * 2;

            if (!_useMultiPassFloatTemp)
            {
                var writer = _directWriters[stemKey];
                WriteSoftLimitedSamples(writer, interleaved, sampleCount);
                return;
            }

            FileStream fs = _floatStreams[stemKey];
            int byteCount = sampleCount * sizeof(float);

            if (passIndex == 0)
            {
                fs.Write(MemoryMarshal.AsBytes(interleaved.AsSpan(0, sampleCount)));
            }
            else
            {
                long pos = fs.Position;
                byte[] existingBytes = new byte[byteCount];
                int read = fs.Read(existingBytes, 0, byteCount);
                Span<float> existingFloats = MemoryMarshal.Cast<byte, float>(existingBytes.AsSpan(0, read));
                int minSamples = Math.Min(existingFloats.Length, sampleCount);

                for (int i = 0; i < minSamples; i++)
                    existingFloats[i] += interleaved[i];

                fs.Position = pos;
                fs.Write(existingBytes, 0, minSamples * sizeof(float));
            }
        }

        public void EndPass()
        {
            foreach (var fs in _floatStreams.Values)
                fs.Flush();
        }

        public IReadOnlyDictionary<string, string> FinalizeAndCommit(int totalPasses, CancellationToken ct)
        {
            if (_useMultiPassFloatTemp)
            {
                WaveFormat wf = CreateWaveFormat(_sampleRate, _outputFormat);
                float invPasses = 1f / Math.Max(1, totalPasses);
                float[] floatChunk = new float[16384];
                Span<byte> byteView = MemoryMarshal.AsBytes(floatChunk.AsSpan());

                foreach (string key in _stemKeys)
                {
                    ct.ThrowIfCancellationRequested();
                    FileStream fs = _floatStreams[key];
                    fs.Position = 0;

                    using var writer = new WaveFileWriter(_tempWavPaths[key], wf);
                    int bytesRead;
                    while ((bytesRead = fs.Read(byteView)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        int sampleCount = bytesRead / sizeof(float);
                        for (int i = 0; i < sampleCount; i++)
                            floatChunk[i] = SoftLimit(floatChunk[i] * invPasses);

                        writer.WriteSamples(floatChunk, 0, sampleCount);
                    }
                }
            }

            CloseAllStreams();

            // Atomic commit with collision-free fallback folder if a previously mounted stem WAV is locked.
            var finalPaths = CommitTempWavsToDirectory(_targetDir);
            if (finalPaths is null)
            {
                string versionedDir = FindAvailableVersionedDirectory(_targetDir);
                Directory.CreateDirectory(versionedDir);
                finalPaths = CommitTempWavsToDirectory(versionedDir)
                    ?? throw new IOException($"Unable to commit stem files into '{versionedDir}'.");
            }

            _committed = true;
            DeleteTempFloatFiles();
            return finalPaths;
        }

        private Dictionary<string, string>? CommitTempWavsToDirectory(string destDir)
        {
            var result = new Dictionary<string, string>(_stemKeys.Count, StringComparer.OrdinalIgnoreCase);

            // Pre-verify none of the destination files are exclusively locked before moving any file.
            foreach (string key in _stemKeys)
            {
                string destPath = Path.Combine(destDir, StemKey.GetFileName(key));
                if (File.Exists(destPath) && IsFileLocked(destPath))
                    return null;
            }

            try
            {
                foreach (string key in _stemKeys)
                {
                    string destPath = Path.Combine(destDir, StemKey.GetFileName(key));
                    File.Move(_tempWavPaths[key], destPath, overwrite: true);
                    result[key] = destPath;
                }
                return result;
            }
            catch (IOException)
            {
                return null;
            }
        }

        private static bool IsFileLocked(string path)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                return false;
            }
            catch (IOException)
            {
                return true;
            }
        }

        private static string FindAvailableVersionedDirectory(string baseDir)
        {
            for (int v = 2; v <= 999; v++)
            {
                string candidate = $"{baseDir}_v{v}";
                if (!Directory.Exists(candidate))
                    return candidate;
            }
            return $"{baseDir}_{DateTime.UtcNow:yyyyMMdd_HHmmss}";
        }

        private void WriteSoftLimitedSamples(WaveFileWriter writer, float[] src, int totalSamples)
        {
            int offset = 0;
            while (offset < totalSamples)
            {
                int batch = Math.Min(_limitScratch.Length, totalSamples - offset);
                for (int i = 0; i < batch; i++)
                    _limitScratch[i] = SoftLimit(src[offset + i]);

                writer.WriteSamples(_limitScratch, 0, batch);
                offset += batch;
            }
        }

        private static WaveFormat CreateWaveFormat(int sampleRate, StemOutputFormat format) => format switch
        {
            StemOutputFormat.Pcm16 => new WaveFormat(sampleRate, 16, 2),
            StemOutputFormat.Float32 => WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2),
            _ => new WaveFormat(sampleRate, 24, 2)
        };

        private void CloseAllStreams()
        {
            foreach (var w in _directWriters.Values) w.Dispose();
            _directWriters.Clear();

            foreach (var fs in _floatStreams.Values) fs.Dispose();
            _floatStreams.Clear();
        }

        private void DeleteTempFloatFiles()
        {
            foreach (var path in _tempFloatPaths.Values)
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { /* Best-effort cleanup */ }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            CloseAllStreams();
            DeleteTempFloatFiles();

            if (!_committed)
            {
                foreach (var path in _tempWavPaths.Values)
                {
                    try { if (File.Exists(path)) File.Delete(path); } catch { /* Best-effort cleanup */ }
                }
            }
        }
    }
}