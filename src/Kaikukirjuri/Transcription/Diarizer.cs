using SherpaOnnx;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Separates the speakers in 16 kHz mono audio with sherpa-onnx (pyannote segmentation + speaker embeddings).
/// Sherpa is deliberately clustered with a low threshold, which produces too many speakers, and after that
/// <see cref="SpeakerClustering"/> merges speakers that sound the same, attaches speakers with almost no speech to the closest one
/// and limits the number of speakers to at most the given number. The number of speakers does not need to be known in advance.
/// </summary>
/// <example>
/// <code>
/// using var diarizer = new Diarizer(ModelStore.SegmentationPath, ModelStore.EmbeddingPath, maxSpeakers: 4);
/// foreach (var span in diarizer.Diarize(samples)) Console.WriteLine($"{span.Speaker}: {span.Start}-{span.End}");
/// </code>
/// </example>
public sealed class Diarizer : IDisposable
{
    /// <summary>Loads the segmentation and speaker embedding models and sets how speakers are clustered.</summary>
    /// <param name="clusteringThreshold">Distance threshold of sherpa's own clustering; deliberately low so that speakers are over-split before <see cref="SpeakerClustering"/> merges them.</param>
    /// <param name="maxSpeakers">The most speakers to return; null for no limit. The result may have fewer speakers.</param>
    /// <param name="windowShiftRatio">Step of the 10 s segmentation window as a fraction of the window; smaller is more accurate and slower.</param>
    /// <param name="minDurationOn">Shortest speech segment in seconds that is kept; shorter ones are dropped.</param>
    /// <param name="refinement">Merge limit and small-speaker cutoffs; null uses <see cref="SpeakerRefinement.Default"/>.</param>
    public Diarizer(string segmentationModelPath, string embeddingModelPath, float clusteringThreshold = DefaultClusteringThreshold, int? maxSpeakers = null, float windowShiftRatio = DefaultWindowShiftRatio, float minDurationOn = DefaultMinDurationOn, SpeakerRefinement? refinement = null)
    {
        var config = new OfflineSpeakerDiarizationConfig();
        config.Segmentation.Pyannote.Model = segmentationModelPath;
        config.Segmentation.Pyannote.WindowShiftRatio = windowShiftRatio;
        config.Segmentation.NumThreads = Threads;
        config.Embedding.Model = embeddingModelPath;
        config.Embedding.NumThreads = Threads;
        config.Clustering.NumClusters = -1;
        config.Clustering.Threshold = clusteringThreshold;
        config.MinDurationOn = minDurationOn;
        diarization = new OfflineSpeakerDiarization(config);
        this.embeddingModelPath = embeddingModelPath;
        this.maxSpeakers = maxSpeakers;
        this.refinement = refinement ?? SpeakerRefinement.Default;
    }

    /// <summary>
    /// Returns the speech spans ordered by start time, with merged speakers and a confidence on every span that
    /// could be embedded; an empty list for silence.
    /// </summary>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="ct"/> was cancelled. It is checked before the segmentation and between the spans of the embedding
    /// step; sherpa's own segmentation and clustering call cannot be interrupted once started.
    /// </exception>
    public List<SpeakerSpan> Diarize(float[] samples16k, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var spans = Split(samples16k);
        return spans.Count == 0 ? spans : SpeakerClustering.Refine(spans, Embed(samples16k, spans, ct), refinement, maxSpeakers);
    }

    /// <summary>The over-split result of sherpa's own clustering, ordered by start time; the first step of <see cref="Diarize"/>.</summary>
    public List<SpeakerSpan> Split(float[] samples16k) =>
        [.. diarization.Process(samples16k)
            .Select(s => new SpeakerSpan(TimeSpan.FromSeconds(s.Start), TimeSpan.FromSeconds(s.End), s.Speaker))
            .OrderBy(s => s.Start)];

    /// <summary>
    /// One speaker embedding per span, in the same order, or null for a span shorter than <see cref="MinEmbeddedSeconds"/>;
    /// a span longer than <see cref="MaxEmbeddedSeconds"/> is embedded from its middle part.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled; it is checked before every span.</exception>
    public List<float[]?> Embed(float[] samples16k, IReadOnlyList<SpeakerSpan> spans, CancellationToken ct = default)
    {
        var current = extractor ??= CreateExtractor(embeddingModelPath);
        return EmbedEach(spans, span => EmbedSpan(current, samples16k, span), ct);
    }

    /// <summary>
    /// Applies <paramref name="embed"/> to the spans in order and stops with <see cref="OperationCanceledException"/>
    /// before the first span that comes after a cancellation, so a long meeting does not keep embedding after cancel.
    /// </summary>
    internal static List<float[]?> EmbedEach(IReadOnlyList<SpeakerSpan> spans, Func<SpeakerSpan, float[]?> embed, CancellationToken ct)
    {
        var embeddings = new List<float[]?>(spans.Count);
        foreach (var span in spans)
        {
            ct.ThrowIfCancellationRequested();
            embeddings.Add(embed(span));
        }
        return embeddings;
    }

    /// <summary>Releases the native diarization and embedding models.</summary>
    public void Dispose()
    {
        diarization.Dispose();
        extractor?.Dispose();
    }

    /// <summary>The embedding of one span, or null when it is too short or the model has too little audio to answer.</summary>
    private static float[]? EmbedSpan(SpeakerEmbeddingExtractor extractor, float[] samples, SpeakerSpan span)
    {
        var duration = (span.End - span.Start).TotalSeconds;
        if (duration < MinEmbeddedSeconds)
            return null;
        var length = (int)(Math.Min(duration, MaxEmbeddedSeconds) * SampleRate);
        var start = (int)((span.Start.TotalSeconds + (duration - length / (double)SampleRate) / 2) * SampleRate);
        start = Math.Clamp(start, 0, Math.Max(0, samples.Length - length));
        length = Math.Min(length, samples.Length - start);
        if (length < MinEmbeddedSeconds * SampleRate)
            return null;

        using var stream = extractor.CreateStream();
        stream.AcceptWaveform(SampleRate, samples[start..(start + length)]);
        stream.InputFinished();
        return extractor.IsReady(stream) ? extractor.Compute(stream) : null;
    }

    /// <summary>Loads the speaker embedding model for embedding single spans.</summary>
    private static SpeakerEmbeddingExtractor CreateExtractor(string modelPath)
    {
        var config = new SpeakerEmbeddingExtractorConfig { Model = modelPath, NumThreads = Threads };
        return new SpeakerEmbeddingExtractor(config);
    }

    private readonly OfflineSpeakerDiarization diarization;
    private readonly string embeddingModelPath;
    private readonly int? maxSpeakers;
    private readonly SpeakerRefinement refinement;
    private SpeakerEmbeddingExtractor? extractor;

    /// <summary>Spans shorter than this get no embedding: a very short clip says little about the voice.</summary>
    public const double MinEmbeddedSeconds = 1.0;

    /// <summary>Longest part of a span that is embedded, to bound the cost of long monologues.</summary>
    public const double MaxEmbeddedSeconds = 10.0;

    private const int SampleRate = 16000;

    /// <summary>
    /// Clustering distance threshold of sherpa's own clustering, deliberately low so that it over-splits and
    /// <see cref="SpeakerClustering"/> merges the pieces. Measured with the CAM++ zh_en embedding model and
    /// <see cref="DefaultWindowShiftRatio"/> on seven AMI meetings (English, 3-5 speakers), four Finnish meetings with
    /// known speaker counts and the 10 minute test podcast (3 speakers). Without the post-clustering the best
    /// sherpa threshold was 0.9, which sat next to a cliff (0.875 gave a clearly higher diarization error, and 0.9 merged
    /// two of the podcast's three speakers). With <see cref="SpeakerRefinement.Default"/>, thresholds 0.75 to 0.85 all
    /// give the right counts on the Finnish meetings and the podcast and an AMI diarization error at or below that of 0.9;
    /// 0.75 had the lowest error.
    /// </summary>
    public const float DefaultClusteringThreshold = 0.75f;

    /// <summary>
    /// Step of the 10 s segmentation window as a fraction of the window. 0.25 lowered the diarization error on the
    /// AMI meetings from 0.112 to 0.106 (0.25 s collar) compared with 0.5, at about twice the CPU time; 0.1 was no
    /// better than 0.25 at about five times the CPU time of 0.5.
    /// </summary>
    public const float DefaultWindowShiftRatio = 0.25f;

    /// <summary>Shortest speech segment in seconds that is kept; this is the sherpa-onnx default.</summary>
    public const float DefaultMinDurationOn = 0.3f;

    /// <summary>A couple of cores are left for the user interface and for controlling Whisper, which run at the same time.</summary>
    private static readonly int Threads = Math.Max(1, Environment.ProcessorCount - 2);
}
