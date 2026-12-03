using System.Diagnostics;
using System.Globalization;
using Kaikukirjuri.Transcription;
using Xunit.Abstractions;

namespace Kaikukirjuri.Tests.DiarizationEval;

/// <summary>
/// Scores the diarization of real recordings against hand-made references. Nothing is read from or written to
/// the repository: the recordings live in a local folder named by KAIKUKIRJURI_EVAL_DIR, and the test skips
/// when that is not set. Recording names stay out of the output, which lists the recordings as numbers.
///
/// Folder layout, per recording "x":
///   x.wav              the app's stereo recording (right channel is diarized) or a mono/other WAV
///   x.rttm             optional reference RTTM: gives speaker count, DER and JER
///   x.reference.txt    optional hand-corrected copy of the app's transcript text: gives speaker count and WDER
///   (cache)            the Whisper cache, keyed by the recording's full path; needed for WDER. Read from a "cache" folder inside the eval folder when it exists, else from the app's own cache folder
///
/// Optional variables: KAIKUKIRJURI_EMBEDDING (embedding model path), KAIKUKIRJURI_THRESHOLD, KAIKUKIRJURI_SPEAKERS
/// (known speaker count) and KAIKUKIRJURI_WINDOW_SHIFT.
/// </summary>
public class DiarizationEvalTests(ITestOutputHelper output)
{
    [SkippableFact, Trait("Category", "DiarizationEval")]
    public async Task Recordings_in_eval_folder_are_scored()
    {
        var folder = Environment.GetEnvironmentVariable("KAIKUKIRJURI_EVAL_DIR");
        Skip.If(string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder), "set KAIKUKIRJURI_EVAL_DIR");
        Skip.If(!ModelStore.AllPresent(), "models missing");
        var settings = EvalSettings.FromEnvironment();
        output.WriteLine(settings.Describe());

        var scored = 0;
        foreach (var wav in Directory.EnumerateFiles(folder!, "*.wav").Order())
            if (await ScoreRecordingAsync(wav, settings, scored + 1))
                scored++;

        Assert.True(scored > 0, "no .wav file has a .rttm or .reference.txt next to it");
    }

    /// <summary>Diarizes one recording and reports every metric its references allow; false when it has no reference.</summary>
    private async Task<bool> ScoreRecordingAsync(string wav, EvalSettings settings, int number)
    {
        var rttmPath = Path.ChangeExtension(wav, ".rttm");
        var referencePath = Path.ChangeExtension(wav, ".reference.txt");
        if (!File.Exists(rttmPath) && !File.Exists(referencePath))
            return false;

        var (spans, seconds) = Diarize(wav, settings);
        output.WriteLine(Invariant($"recording {number}: {spans.Select(s => s.Speaker).Distinct().Count()} speakers, {spans.Count} spans, {seconds:F1} s"));
        if (File.Exists(rttmPath))
            ReportRttmScores(File.ReadAllText(rttmPath), spans);
        if (File.Exists(referencePath))
            await ReportWordScoresAsync(wav, File.ReadAllText(referencePath), spans);
        return true;
    }

    /// <summary>Runs the diarizer on the speaker track of the recording and returns the spans and the time it took.</summary>
    private static (List<SpeakerSpan> Spans, double Seconds) Diarize(string wav, EvalSettings settings)
    {
        var (_, speakers) = TranscriptionJob.ReadAudio(wav);
        using var diarizer = new Diarizer(ModelStore.SegmentationPath, settings.EmbeddingPath, settings.Threshold, settings.SpeakerCount, settings.WindowShift);
        var watch = Stopwatch.StartNew();
        var spans = diarizer.Diarize(speakers);
        return (spans, watch.Elapsed.TotalSeconds);
    }

    private void ReportRttmScores(string rttmText, IReadOnlyList<SpeakerSpan> spans)
    {
        var reference = Rttm.Read(rttmText);
        var hypothesis = spans.Select(s => new RttmSegment("rec", s.Start.TotalSeconds, (s.End - s.Start).TotalSeconds, $"S{s.Speaker}")).ToList();
        var noCollar = DiarizationScoring.Der(reference, hypothesis, 0);
        var collar = DiarizationScoring.Der(reference, hypothesis, DiarizationScoring.StandardCollar);
        output.WriteLine(Invariant($"  speaker count error {DiarizationScoring.SpeakerCountError(reference, hypothesis):+0;-0;0} (RTTM)"));
        output.WriteLine(Invariant($"  DER {noCollar.Der:P1} (miss {noCollar.Missed:F0} s, false alarm {noCollar.FalseAlarm:F0} s, confusion {noCollar.Confusion:F0} s); with 0.25 s collar {collar.Der:P1}"));
        output.WriteLine(Invariant($"  JER {DiarizationScoring.Jer(reference, hypothesis, 0):P1}; with 0.25 s collar {DiarizationScoring.Jer(reference, hypothesis, DiarizationScoring.StandardCollar):P1}"));
    }

    private async Task ReportWordScoresAsync(string wav, string referenceText, IReadOnlyList<SpeakerSpan> spans)
    {
        var reference = new LineReference(referenceText);
        output.WriteLine(Invariant($"  speaker count error {spans.Select(s => s.Speaker).Distinct().Count() - reference.Speakers.Count:+0;-0;0} (reference lines)"));
        var cached = await WhisperCache.LoadAsync(wav, CancellationToken.None, EvalCacheFolder(wav));
        if (cached is null)
        {
            output.WriteLine("  WDER skipped: no Whisper cache found for this recording path");
            return;
        }
        var (_, theirs) = TranscriptionJob.LabelTracks(cached.Microphone, cached.Speakers, [], spans, room: false);
        var words = reference.PairWords(theirs);
        output.WriteLine(Invariant($"  WDER {DiarizationScoring.Wder(words):P1} over {words.Count} words"));
    }

    /// <summary>The "cache" folder next to the recording when it exists, so that an eval case can carry its own Whisper cache; else null, which means the app's cache folder.</summary>
    private static string? EvalCacheFolder(string wav)
    {
        var folder = Path.Combine(Path.GetDirectoryName(wav)!, "cache");
        return Directory.Exists(folder) ? folder : null;
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    /// <summary>Diarizer settings from environment variables, in the same style as <see cref="DiarizerTests"/>.</summary>
    private sealed record EvalSettings(string EmbeddingPath, float Threshold, int? SpeakerCount, float WindowShift)
    {
        public static EvalSettings FromEnvironment() => new(
            Variable("KAIKUKIRJURI_EMBEDDING") ?? ModelStore.EmbeddingPath,
            float.Parse(Variable("KAIKUKIRJURI_THRESHOLD") ?? Diarizer.DefaultClusteringThreshold.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture),
            Variable("KAIKUKIRJURI_SPEAKERS") is { } count ? int.Parse(count, CultureInfo.InvariantCulture) : null,
            float.Parse(Variable("KAIKUKIRJURI_WINDOW_SHIFT") ?? Diarizer.DefaultWindowShiftRatio.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));

        public string Describe() => FormattableString.Invariant($"{Path.GetFileName(EmbeddingPath)}, threshold {Threshold}, speakers {SpeakerCount?.ToString() ?? "auto"}, window shift {WindowShift}");

        private static string? Variable(string name) =>
            Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : null;
    }
}
