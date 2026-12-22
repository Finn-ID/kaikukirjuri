using System.Diagnostics;
using System.Globalization;
using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests.DiarizationEval;

/// <summary>
/// Scores a list of diarizer configurations over a folder of recordings and appends one CSV row per
/// recording and configuration. Nothing is read from or written to the repository, and rows name recordings by
/// their file name stem only, so the folder should hold anonymous names.
///
/// Variables (the test skips unless all three are set):
///   KAIKUKIRJURI_EVAL_DIR      folder of recordings; "x.wav" with "x.rttm" (reference speakers, DER and JER)
///                              or "x.speakers" (only the real speaker count of the diarized track)
///   KAIKUKIRJURI_EVAL_SWEEP    text file, one configuration per line: "embedding model path,threshold,minDurationOn,windowShift"
///   KAIKUKIRJURI_EVAL_RESULTS  CSV file to append to; finished recording and configuration pairs are not run again
/// </summary>
/// <example>
/// <code>
/// // sweep.txt: C:\eval\models\titanet.onnx,0.7,0.3,0.5
/// // dotnet test --filter Category=DiarizationEval
/// </code>
/// </example>
public class DiarizationSweepTests
{
    [Fact, Trait("Category", "DiarizationEval")]
    public void Configurations_are_scored_into_results_csv()
    {
        var folder = Variable("KAIKUKIRJURI_EVAL_DIR");
        var sweepPath = Variable("KAIKUKIRJURI_EVAL_SWEEP");
        var resultsPath = Variable("KAIKUKIRJURI_EVAL_RESULTS");
        Assert.SkipWhen(folder is null || sweepPath is null || resultsPath is null, "set KAIKUKIRJURI_EVAL_DIR, KAIKUKIRJURI_EVAL_SWEEP and KAIKUKIRJURI_EVAL_RESULTS");
        Assert.SkipWhen(!ModelStore.AllPresent(), "models missing");

        var configurations = ReadConfigurations(sweepPath!);
        var finished = ReadFinishedKeys(resultsPath!);
        var scored = 0;
        foreach (var wav in Directory.EnumerateFiles(folder!, "*.wav").Order())
            scored += ScoreRecording(wav, configurations, finished, resultsPath!);

        Assert.True(scored > 0 || finished.Count > 0, "no recording has a .rttm or .speakers file next to it");
    }

    /// <summary>Scores every configuration that has no row yet on one recording; returns how many were scored.</summary>
    private static int ScoreRecording(string wav, IReadOnlyList<SweepConfiguration> configurations, HashSet<string> finished, string resultsPath)
    {
        var name = Path.GetFileNameWithoutExtension(wav);
        var pending = configurations.Where(c => !finished.Contains(RowKey(name, c))).ToList();
        if (pending.Count == 0 || ReadReference(wav) is not { } reference)
            return 0;

        var (_, samples) = TranscriptionJob.ReadAudio(wav);
        foreach (var configuration in pending)
            AppendRow(resultsPath, name, configuration, Score(samples, reference, configuration));
        return pending.Count;
    }

    /// <summary>Diarizes the samples with one configuration and scores the result against the reference, with CPU and wall time.</summary>
    private static SweepScore Score(float[] samples, Reference reference, SweepConfiguration configuration)
    {
        using var diarizer = new Diarizer(ModelStore.SegmentationPath, configuration.EmbeddingPath, configuration.Threshold, windowShiftRatio: configuration.WindowShift, minDurationOn: configuration.MinDurationOn);
        using var process = Process.GetCurrentProcess();
        var cpuBefore = process.TotalProcessorTime;
        var watch = Stopwatch.StartNew();
        var spans = diarizer.Diarize(samples);
        var wall = watch.Elapsed.TotalSeconds;
        process.Refresh();
        var cpu = (process.TotalProcessorTime - cpuBefore).TotalSeconds;

        return ScoreSpans(spans, reference, wall, cpu, samples.Length / 16000.0);
    }

    /// <summary>Scores diarization spans against the reference; the times are carried into the score as given.</summary>
    internal static SweepScore ScoreSpans(IReadOnlyList<SpeakerSpan> spans, Reference reference, double wall, double cpu, double seconds)
    {
        var detected = spans.Select(s => s.Speaker).Distinct().Count();
        if (reference.Segments is not { } segments)
            return new SweepScore(detected, detected - reference.SpeakerCount!.Value, null, null, null, null, wall, cpu, seconds);

        var hypothesis = spans.Select(s => new RttmSegment("rec", s.Start.TotalSeconds, (s.End - s.Start).TotalSeconds, $"S{s.Speaker}")).ToList();
        var plain = DiarizationScoring.Der(segments, hypothesis, 0);
        var collar = DiarizationScoring.Der(segments, hypothesis, DiarizationScoring.StandardCollar);
        return new SweepScore(detected, DiarizationScoring.SpeakerCountError(segments, hypothesis), plain.Der, collar.Der,
            DiarizationScoring.Jer(segments, hypothesis, 0), DiarizationScoring.Jer(segments, hypothesis, DiarizationScoring.StandardCollar), wall, cpu, seconds);
    }

    /// <summary>Reads the reference next to the recording: an RTTM file, else a .speakers file with the speaker count; null when neither exists.</summary>
    internal static Reference? ReadReference(string wav)
    {
        var rttm = Path.ChangeExtension(wav, ".rttm");
        var speakers = Path.ChangeExtension(wav, ".speakers");
        if (File.Exists(rttm))
        {
            var segments = Rttm.Read(File.ReadAllText(rttm));
            return new Reference(segments, segments.Select(s => s.Speaker).Distinct().Count());
        }
        return File.Exists(speakers) ? new Reference(null, int.Parse(File.ReadAllText(speakers).Trim(), CultureInfo.InvariantCulture)) : null;
    }

    /// <summary>Reads the sweep file, one comma-separated configuration per non-empty line.</summary>
    private static List<SweepConfiguration> ReadConfigurations(string path) =>
        [.. File.ReadLines(path)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => line.Split(','))
            .Select(f => new SweepConfiguration(f[0].Trim(), Number(f[1]), Number(f[2]), Number(f[3])))];

    /// <summary>The keys of the rows already in the results file, so an interrupted sweep continues where it stopped.</summary>
    private static HashSet<string> ReadFinishedKeys(string resultsPath) =>
        File.Exists(resultsPath)
            ? [.. File.ReadLines(resultsPath).Skip(1).Select(line => line.Split(',')).Where(f => f.Length > 4).Select(f => $"{f[0]}|{f[1]}|{f[2]}|{f[3]}|{f[4]}")]
            : [];

    /// <summary>Appends one result row to the results file, creating it with the header row when it does not exist.</summary>
    private static void AppendRow(string resultsPath, string recording, SweepConfiguration c, SweepScore s)
    {
        if (!File.Exists(resultsPath))
            File.WriteAllText(resultsPath, Header + "\n");
        File.AppendAllText(resultsPath, Invariant($"{recording},{ModelName(c)},{c.Threshold},{c.MinDurationOn},{c.WindowShift},{s.Detected},{s.CountError},{Cell(s.Der)},{Cell(s.DerCollar)},{Cell(s.Jer)},{Cell(s.JerCollar)},{s.WallSeconds:F2},{s.CpuSeconds:F2},{s.AudioSeconds:F1}\n"));
    }

    /// <summary>The key that identifies a finished recording and configuration pair in the results file.</summary>
    private static string RowKey(string recording, SweepConfiguration c) =>
        Invariant($"{recording}|{ModelName(c)}|{c.Threshold}|{c.MinDurationOn}|{c.WindowShift}");

    /// <summary>The embedding model file name without folder and extension.</summary>
    private static string ModelName(SweepConfiguration c) => Path.GetFileNameWithoutExtension(c.EmbeddingPath);

    /// <summary>An optional number as an invariant-culture CSV cell; empty when there is no value.</summary>
    internal static string Cell(double? value) => value is { } v ? v.ToString("F4", CultureInfo.InvariantCulture) : "";

    /// <summary>Parses a number with a dot as the decimal separator regardless of the machine culture.</summary>
    internal static float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);

    /// <summary>Formats interpolated text with the invariant culture.</summary>
    internal static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    /// <summary>The value of an environment variable, or null when it is unset or empty.</summary>
    internal static string? Variable(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : null;

    private const string Header = "recording,model,threshold,min_duration_on,window_shift,speakers,count_error,der,der_collar,jer,jer_collar,wall_s,cpu_s,audio_s";

    private sealed record SweepConfiguration(string EmbeddingPath, float Threshold, float MinDurationOn, float WindowShift);

    internal sealed record Reference(List<RttmSegment>? Segments, int? SpeakerCount);

    internal sealed record SweepScore(int Detected, int CountError, double? Der, double? DerCollar, double? Jer, double? JerCollar, double WallSeconds, double CpuSeconds, double AudioSeconds);
}
