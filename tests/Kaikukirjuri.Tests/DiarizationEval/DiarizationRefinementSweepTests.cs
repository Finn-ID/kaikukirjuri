using System.Diagnostics;
using System.Globalization;
using Kaikukirjuri.Transcription;
using static Kaikukirjuri.Tests.DiarizationEval.DiarizationSweepTests;

namespace Kaikukirjuri.Tests.DiarizationEval;

/// <summary>
/// Scores the post-clustering settings of <see cref="SpeakerClustering"/>. Each recording is diarized and embedded
/// once per sherpa threshold and window shift, and every merge limit, small-speaker cutoff and speaker cap on that
/// line is then scored from the same over-split result. Recordings are named by file name stem only, so the folder
/// should hold anonymous names. Nothing is read from or written to the repository.
///
/// Variables (the test skips unless all three are set):
///   KAIKUKIRJURI_EVAL_DIR      folder of recordings with ".rttm" or ".speakers" references, as in <see cref="DiarizationSweepTests"/>
///   KAIKUKIRJURI_EVAL_REFINE   text file, one setting per line:
///                              "embedding model path,sherpa threshold,window shift,merge limit,min share,min seconds,cap"
///                              where merge limit "raw" scores sherpa's own result without post-processing and
///                              cap is "none", "ref" (the reference speaker count) or a number
///   KAIKUKIRJURI_EVAL_RESULTS  CSV file to append to; finished recording and setting pairs are not run again
/// Optional: KAIKUKIRJURI_EVAL_PODCAST=1 adds the 10 minute Finnish test podcast (3 speakers) as recording "podcast".
/// </summary>
/// <example>
/// <code>
/// // refine.txt: C:\eval\models\campplus.onnx,0.8,0.25,0.7,0.03,8,ref
/// // dotnet test --filter Category=DiarizationEval
/// </code>
/// </example>
public class DiarizationRefinementSweepTests
{
    [Fact, Trait("Category", "DiarizationEval")]
    public void Refinement_settings_are_scored_into_results_csv()
    {
        var folder = Variable("KAIKUKIRJURI_EVAL_DIR");
        var settingsPath = Variable("KAIKUKIRJURI_EVAL_REFINE");
        var resultsPath = Variable("KAIKUKIRJURI_EVAL_RESULTS");
        Assert.SkipWhen(folder is null || settingsPath is null || resultsPath is null, "set KAIKUKIRJURI_EVAL_DIR, KAIKUKIRJURI_EVAL_REFINE and KAIKUKIRJURI_EVAL_RESULTS");
        Assert.SkipWhen(!ModelStore.AllPresent(), "models missing");

        var settings = ReadSettings(settingsPath!);
        var finished = ReadFinishedKeys(resultsPath!);
        var scored = 0;
        foreach (var recording in ReadRecordings(folder!))
            scored += ScoreRecording(recording, settings, finished, resultsPath!);

        Assert.True(scored > 0 || finished.Count > 0, "no recording has a .rttm or .speakers file next to it");
    }

    /// <summary>Scores every setting that has no row yet on one recording; returns how many were scored.</summary>
    private static int ScoreRecording(Recording recording, IReadOnlyList<RefineSetting> settings, HashSet<string> finished, string resultsPath)
    {
        var pending = settings.Where(s => !finished.Contains(RowKey(recording.Name, s))).ToList();
        var samples = pending.Count == 0 ? Array.Empty<float>() : recording.Samples();
        foreach (var group in pending.GroupBy(s => (s.EmbeddingPath, s.SherpaThreshold, s.WindowShift)))
        {
            var over = Split(samples, group.Key);
            foreach (var setting in group)
                AppendRow(resultsPath, recording.Name, setting, ScoreSetting(samples, recording.Reference, setting, over));
        }
        return pending.Count;
    }

    /// <summary>Diarizes and embeds the samples once, measuring the CPU time of both steps.</summary>
    private static OverSplit Split(float[] samples, (string EmbeddingPath, float SherpaThreshold, float WindowShift) key)
    {
        using var diarizer = new Diarizer(ModelStore.SegmentationPath, key.EmbeddingPath, key.SherpaThreshold, windowShiftRatio: key.WindowShift);
        using var process = Process.GetCurrentProcess();
        var (spans, splitCpu) = Measure(process, () => diarizer.Split(samples));
        var (embeddings, embedCpu) = Measure(process, () => diarizer.Embed(samples, spans));
        return new OverSplit(spans, embeddings, splitCpu, embedCpu);
    }

    private static (T Result, double CpuSeconds) Measure<T>(Process process, Func<T> work)
    {
        process.Refresh();
        var before = process.TotalProcessorTime;
        var result = work();
        process.Refresh();
        return (result, (process.TotalProcessorTime - before).TotalSeconds);
    }

    /// <summary>Refines the over-split result with one setting and scores it; the CPU time covers split, embedding and refinement.</summary>
    private static RefineScore ScoreSetting(float[] samples, Reference reference, RefineSetting setting, OverSplit over)
    {
        using var process = Process.GetCurrentProcess();
        var watch = Stopwatch.StartNew();
        var (spans, refineCpu) = Measure(process, () => setting.Refinement is { } refinement
            ? SpeakerClustering.Refine(over.Spans, over.Embeddings, refinement, Cap(setting.Cap, reference))
            : over.Spans);
        var cpu = over.SplitCpu + (setting.Refinement is null ? 0 : over.EmbedCpu + refineCpu);
        return new RefineScore(ScoreSpans(spans, reference, watch.Elapsed.TotalSeconds, cpu, samples.Length / 16000.0), over.SplitCpu, over.EmbedCpu);
    }

    /// <summary>The cap of a setting: "none" is no cap, "ref" is the reference speaker count, otherwise the number.</summary>
    private static int? Cap(string text, Reference reference) => text switch
    {
        "none" => null,
        "ref" => reference.SpeakerCount,
        _ => int.Parse(text, CultureInfo.InvariantCulture),
    };

    /// <summary>The recordings of the folder, with the podcast when asked for.</summary>
    private static IEnumerable<Recording> ReadRecordings(string folder)
    {
        foreach (var wav in Directory.EnumerateFiles(folder, "*.wav").Order())
            if (ReadReference(wav) is { } reference)
                yield return new Recording(Path.GetFileNameWithoutExtension(wav), () => TranscriptionJob.ReadAudio(wav).Speakers, reference);
        if (Variable("KAIKUKIRJURI_EVAL_PODCAST") == "1")
            yield return new Recording("podcast", () => TestAudio.PodcastSamples(600), new Reference(null, 3));
    }

    private static List<RefineSetting> ReadSettings(string path) =>
        [.. File.ReadLines(path)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => line.Split(',', StringSplitOptions.TrimEntries))
            .Select(f => new RefineSetting(f[0], Number(f[1]), Number(f[2]),
                f[3] == "raw" ? null : new SpeakerRefinement(Number(f[3]), Number(f[4]), Number(f[5])), f[3], f[4], f[5], f[6]))];

    private static HashSet<string> ReadFinishedKeys(string resultsPath) =>
        File.Exists(resultsPath)
            ? [.. File.ReadLines(resultsPath).Skip(1).Select(line => line.Split(',')).Where(f => f.Length > 8)
                .Select(f => string.Join('|', f[0], f[1], f[2], f[3], f[4], f[5], f[6], f[7]))]
            : [];

    private static string RowKey(string recording, RefineSetting s) =>
        Invariant($"{recording}|{Path.GetFileNameWithoutExtension(s.EmbeddingPath)}|{s.SherpaThreshold}|{s.WindowShift}|{s.MergeText}|{s.MinShareText}|{s.MinSecondsText}|{s.Cap}");

    private static void AppendRow(string resultsPath, string recording, RefineSetting s, RefineScore r)
    {
        if (!File.Exists(resultsPath))
            File.WriteAllText(resultsPath, Header + "\n");
        var c = r.Score;
        File.AppendAllText(resultsPath, Invariant($"{RowKey(recording, s).Replace('|', ',')},{c.Detected},{c.CountError},{Cell(c.Der)},{Cell(c.DerCollar)},{Cell(c.Jer)},{Cell(c.JerCollar)},{c.CpuSeconds:F2},{r.SplitCpu:F2},{r.EmbedCpu:F2},{c.AudioSeconds:F1}\n"));
    }

    private const string Header = "recording,model,sherpa_threshold,window_shift,merge,min_share,min_seconds,cap,speakers,count_error,der,der_collar,jer,jer_collar,cpu_s,split_cpu_s,embed_cpu_s,audio_s";

    private sealed record Recording(string Name, Func<float[]> Samples, Reference Reference);

    private sealed record RefineSetting(string EmbeddingPath, float SherpaThreshold, float WindowShift, SpeakerRefinement? Refinement, string MergeText, string MinShareText, string MinSecondsText, string Cap);

    private sealed record OverSplit(List<SpeakerSpan> Spans, List<float[]?> Embeddings, double SplitCpu, double EmbedCpu);

    private sealed record RefineScore(SweepScore Score, double SplitCpu, double EmbedCpu);
}
