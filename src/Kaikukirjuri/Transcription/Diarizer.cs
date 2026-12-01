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
    /// <param name="clusteringThreshold">Puhujaupotusten etäisyyskynnys, kun puhujamäärää ei tiedetä: pienempi arvo tuottaa enemmän puhujia.</param>
    /// <param name="speakerCount">Tunnettu puhujien määrä; kun se annetaan, ryhmittely tuottaa täsmälleen sen verran puhujia eikä kynnystä käytetä.</param>
    public Diarizer(string segmentationModelPath, string embeddingModelPath, float clusteringThreshold = DefaultClusteringThreshold, int? speakerCount = null, float windowShiftRatio = DefaultWindowShiftRatio)
    {
        var config = new OfflineSpeakerDiarizationConfig();
        config.Segmentation.Pyannote.Model = segmentationModelPath;
        config.Segmentation.Pyannote.WindowShiftRatio = windowShiftRatio;
        config.Segmentation.NumThreads = Threads;
        config.Embedding.Model = embeddingModelPath;
        config.Embedding.NumThreads = Threads;
        config.Clustering.NumClusters = speakerCount ?? -1;
        config.Clustering.Threshold = clusteringThreshold;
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
    /// Threshold tuned for the CAM++ embedding model on sherpa-onnx 2.x, which clusters only embeddings with enough
    /// clean speech: 0.5–0.65 separates the three speakers of the test podcast correctly, 0.7 already merges two of
    /// them, and the upper end of the range leaves the fewest one-off speakers in longer meetings. The value holds
    /// for both the original CAM++ export and the re-export fixed for onnxruntime 1.28 average pooling.
    /// sherpa-onnx 1.x needed 0.95 for the same result.
    /// </summary>
    public const float DefaultClusteringThreshold = 0.65f;

    /// <summary>
    /// Segmentointi-ikkunan (10 s) askel osuutena ikkunasta. Oletus 0,1 ajaa jokaisen sekunnin kymmenesti;
    /// 0,5 puolittaa päällekkäisyyden ja nopeuttaa noin viisinkertaisesti ilman mitattua tarkkuuseroa.
    /// </summary>
    public const float DefaultWindowShiftRatio = 0.5f;

    /// <summary>Jätetään pari ydintä käyttöliittymälle ja Whisperin ohjaukselle, jotka ajavat samaan aikaan.</summary>
    private static readonly int Threads = Math.Max(1, Environment.ProcessorCount - 2);
}
