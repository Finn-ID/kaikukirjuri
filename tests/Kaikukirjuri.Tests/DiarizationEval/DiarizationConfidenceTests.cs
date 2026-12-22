using System.Globalization;
using System.Text;
using Kaikukirjuri.Transcription;
using static Kaikukirjuri.Tests.DiarizationEval.DiarizationSweepTests;

namespace Kaikukirjuri.Tests.DiarizationEval;

/// <summary>
/// Writes the confidence of every diarization span next to how much of the span the reference agrees with, so that the
/// threshold below which a speaker line is marked as doubtful can be read off the data. The recordings are diarized
/// with the app's defaults. Recordings are named by file name stem only, and nothing is written to the repository.
///
/// Variables (the test skips unless both are set):
///   KAIKUKIRJURI_EVAL_DIR         folder of recordings with ".rttm" references, as in <see cref="DiarizationSweepTests"/>
///   KAIKUKIRJURI_EVAL_CONFIDENCE  CSV file to write: "recording,start,end,speaker,confidence,agreement", where
///                                 confidence is empty when the span has none and agreement is the share (0-1) of the
///                                 span's time that the reference gives to the speaker matched to the span's speaker
/// </summary>
/// <example>
/// <code>
/// // dotnet test --filter FullyQualifiedName~DiarizationConfidenceTests
/// </code>
/// </example>
public class DiarizationConfidenceTests
{
    [Fact, Trait("Category", "DiarizationEval")]
    public void Span_confidences_are_written_with_their_agreement_with_the_reference()
    {
        var folder = Variable("KAIKUKIRJURI_EVAL_DIR");
        var outputPath = Variable("KAIKUKIRJURI_EVAL_CONFIDENCE");
        Assert.SkipWhen(folder is null || outputPath is null, "set KAIKUKIRJURI_EVAL_DIR and KAIKUKIRJURI_EVAL_CONFIDENCE");
        Assert.SkipWhen(!ModelStore.AllPresent(), "models missing");

        var rows = new StringBuilder("recording,start,end,speaker,confidence,agreement\n");
        foreach (var wav in Directory.EnumerateFiles(folder!, "*.wav").Order())
            if (ReadReference(wav) is { Segments: { } reference })
                rows.Append(Rows(Path.GetFileNameWithoutExtension(wav), TranscriptionJob.ReadAudio(wav).Speakers, reference));

        File.WriteAllText(outputPath!, rows.ToString());
    }

    /// <summary>Diarizes one recording and returns one CSV row per span.</summary>
    private static string Rows(string name, float[] samples, List<RttmSegment> reference)
    {
        using var diarizer = new Diarizer(ModelStore.SegmentationPath, ModelStore.EmbeddingPath);
        var spans = diarizer.Diarize(samples);
        var matched = MatchToReference(spans, reference);
        var rows = new StringBuilder();
        foreach (var span in spans)
        {
            var agreement = Overlap(span.Start.TotalSeconds, span.End.TotalSeconds, reference.Where(r => r.Speaker == matched.GetValueOrDefault(span.Speaker))) / (span.End - span.Start).TotalSeconds;
            rows.Append(Invariant($"{name},{span.Start.TotalSeconds:F2},{span.End.TotalSeconds:F2},{span.Speaker},{Cell(span.Confidence)},{agreement:F3}\n"));
        }
        return rows.ToString();
    }

    /// <summary>The reference speaker that best matches each diarized speaker (most shared time, one to one).</summary>
    private static Dictionary<int, string> MatchToReference(IReadOnlyList<SpeakerSpan> spans, IReadOnlyList<RttmSegment> reference)
    {
        var diarized = spans.Select(s => s.Speaker).Distinct().ToList();
        var real = reference.Select(r => r.Speaker).Distinct().ToList();
        var gain = new double[diarized.Count, real.Count];
        for (var d = 0; d < diarized.Count; d++)
            for (var r = 0; r < real.Count; r++)
                gain[d, r] = spans.Where(s => s.Speaker == diarized[d]).Sum(s => Overlap(s.Start.TotalSeconds, s.End.TotalSeconds, reference.Where(x => x.Speaker == real[r])));
        var columns = OptimalAssignment.Maximize(gain);
        return Enumerable.Range(0, diarized.Count).Where(d => columns[d] >= 0).ToDictionary(d => diarized[d], d => real[columns[d]]);
    }

    /// <summary>Seconds of [start, end] that the segments cover.</summary>
    private static double Overlap(double start, double end, IEnumerable<RttmSegment> segments) =>
        segments.Sum(s => Math.Max(0, Math.Min(end, s.End) - Math.Max(start, s.Start)));
}
