using SherpaOnnx;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Erottelee puhujat 16 kHz:n monoäänestä sherpa-onnxilla (pyannote-segmentointi + puhujaupotukset).
/// Puhujien määrää ei tarvitse tietää etukäteen; ryhmittely käyttää etäisyyskynnystä.
/// </summary>
/// <example>
/// <code>
/// using var diarizer = new Diarizer(ModelStore.SegmentationPath, ModelStore.EmbeddingPath);
/// foreach (var span in diarizer.Diarize(samples)) Console.WriteLine($"{span.Speaker}: {span.Start}-{span.End}");
/// </code>
/// </example>
public sealed class Diarizer : IDisposable
{
    /// <summary>Loads the segmentation and speaker embedding models and sets how speakers are clustered.</summary>
    /// <param name="clusteringThreshold">Puhujaupotusten etäisyyskynnys, kun puhujamäärää ei tiedetä: pienempi arvo tuottaa enemmän puhujia.</param>
    /// <param name="speakerCount">Tunnettu puhujien määrä; kun se annetaan, ryhmittely tuottaa täsmälleen sen verran puhujia eikä kynnystä käytetä.</param>
    /// <param name="windowShiftRatio">Step of the 10 s segmentation window as a fraction of the window; smaller is more accurate and slower.</param>
    /// <param name="minDurationOn">Shortest speech segment in seconds that is kept; shorter ones are dropped.</param>
    public Diarizer(string segmentationModelPath, string embeddingModelPath, float clusteringThreshold = DefaultClusteringThreshold, int? speakerCount = null, float windowShiftRatio = DefaultWindowShiftRatio, float minDurationOn = DefaultMinDurationOn)
    {
        var config = new OfflineSpeakerDiarizationConfig();
        config.Segmentation.Pyannote.Model = segmentationModelPath;
        config.Segmentation.Pyannote.WindowShiftRatio = windowShiftRatio;
        config.Segmentation.NumThreads = Threads;
        config.Embedding.Model = embeddingModelPath;
        config.Embedding.NumThreads = Threads;
        config.Clustering.NumClusters = speakerCount ?? -1;
        config.Clustering.Threshold = clusteringThreshold;
        config.MinDurationOn = minDurationOn;
        diarization = new OfflineSpeakerDiarization(config);
    }

    /// <summary>
    /// Palauttaa puhejaksot alkuajan mukaan järjestettyinä; hiljaisuudelle tyhjän listan.
    /// </summary>
    public List<SpeakerSpan> Diarize(float[] samples16k) =>
        [.. diarization.Process(samples16k)
            .Select(s => new SpeakerSpan(TimeSpan.FromSeconds(s.Start), TimeSpan.FromSeconds(s.End), s.Speaker))
            .OrderBy(s => s.Start)];

    public void Dispose() => diarization.Dispose();

    private readonly OfflineSpeakerDiarization diarization;
    /// <summary>
    /// Clustering distance threshold for the CAM++ zh_en embedding model with <see cref="DefaultWindowShiftRatio"/>,
    /// tuned on seven AMI meetings (English, 3-5 speakers) and four Finnish meetings with known participant counts.
    /// Thresholds below 0.9 split speakers (0.8 gave two speakers too many on average, 0.875 still 0.9 too many
    /// and a clearly higher diarization error), while 0.9 and 0.95 give the lowest error. The cost is that 0.9 merges
    /// speakers more often than 0.85 does: it merged half a speaker per Finnish meeting on average, and it merges two
    /// of the three speakers of the 10 minute test podcast, which 0.85 and below keep apart. The best value depends on
    /// the window shift and on the embedding model.
    /// </summary>
    public const float DefaultClusteringThreshold = 0.9f;

    /// <summary>
    /// Step of the 10 s segmentation window as a fraction of the window. 0.25 lowered the diarization error on the
    /// AMI meetings from 0.112 to 0.106 (0.25 s collar) compared with 0.5, at about twice the CPU time; 0.1 was no
    /// better than 0.25 at about five times the CPU time of 0.5.
    /// </summary>
    public const float DefaultWindowShiftRatio = 0.25f;

    /// <summary>Shortest speech segment in seconds that is kept; this is the sherpa-onnx default.</summary>
    public const float DefaultMinDurationOn = 0.3f;

    /// <summary>Jätetään pari ydintä käyttöliittymälle ja Whisperin ohjaukselle, jotka ajavat samaan aikaan.</summary>
    private static readonly int Threads = Math.Max(1, Environment.ProcessorCount - 2);
}
