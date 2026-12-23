using System.Diagnostics;
using System.Globalization;
using Kaikukirjuri.Transcription;
using Whisper.net;

namespace Kaikukirjuri.Tests;

/// <summary>
/// A diagnostics tool for fault situations: prints the VAD spans and Whisper's segments with their probabilities
/// from the stereo WAV that the environment variable KAIKUKIRJURI_DIAG_WAV points to. Skipped without the variable.
/// Usage: KAIKUKIRJURI_DIAG_WAV=path.wav dotnet test --filter FullyQualifiedName~DiagnosticsTests --logger "console;verbosity=detailed"
/// An optional KAIKUKIRJURI_DIAG_PROMPT="vocabulary, names" is given to Whisper as a prompt.
/// </summary>
public class DiagnosticsTests(ITestOutputHelper output)
{
    [Fact, Trait("Category", "Integration")]
    public async Task Dump_vad_and_segments()
    {
        var wav = Environment.GetEnvironmentVariable("KAIKUKIRJURI_DIAG_WAV");
        Assert.SkipWhen(string.IsNullOrEmpty(wav) || !File.Exists(wav), "aseta KAIKUKIRJURI_DIAG_WAV");

        var (left, right) = TranscriptionJob.ReadStereo(wav);

        if (Environment.GetEnvironmentVariable("KAIKUKIRJURI_DIAG_SPEAKERS") is { Length: > 0 } speakersText)
        {
            await DumpDiarization(right, speakersText);
            return;
        }

        using var vadFactory = WhisperVadFactory.FromPath(ModelStore.VadPath);
        using var factory = WhisperFactory.FromPath(ModelStore.WhisperPath);
        foreach (var (name, samples) in new[] { ("MIC", left), ("SPK", right) })
        {
            output.WriteLine($"== {name}: {samples.Length / 16000.0:F1} s, peak {samples.Max(Math.Abs):F4}");
            using var vad = vadFactory.CreateBuilder().Build();
            foreach (var s in await vad.DetectSpeechAsync(samples))
                output.WriteLine($"  VAD {s.Start:mm\\:ss\\.fff}-{s.End:mm\\:ss\\.fff}");
            var builder = factory.CreateBuilder().WithLanguage("fi").WithProbabilities();
            if (Environment.GetEnvironmentVariable("KAIKUKIRJURI_DIAG_PROMPT") is { Length: > 0 } prompt)
                builder = builder.WithPrompt(prompt);
            await using var processor = builder.Build();
            await foreach (var seg in processor.ProcessAsync(samples))
                output.WriteLine($"  SEG {seg.Start:mm\\:ss\\.fff}-{seg.End:mm\\:ss\\.fff} p={seg.Probability:F2} nsp={seg.NoSpeechProbability:F2} '{seg.Text.Trim()}'");
        }
    }

    /// <summary>
    /// Runs speaker separation on the speaker channel with one or more embedding models and prints per speaker
    /// the number of spans and the speaking time. KAIKUKIRJURI_DIAG_SPEAKERS = speaker count or "auto";
    /// KAIKUKIRJURI_DIAG_SHIFT = window step; KAIKUKIRJURI_DIAG_THRESHOLD = clustering threshold;
    /// KAIKUKIRJURI_DIAG_EMBEDDING = paths of the embedding models separated by semicolons.
    /// If KAIKUKIRJURI_DIAG_TRANSCRIPT is set (path .txt), the speaker channel is transcribed once with Whisper and
    /// for each model a transcript of its own "<name> [<model>].txt" is written for comparing the speaker splits.
    /// </summary>
    private async Task DumpDiarization(float[] speakers, string speakersText)
    {
        int? count = int.TryParse(speakersText, out var n) ? n : null;
        var shift = float.Parse(Environment.GetEnvironmentVariable("KAIKUKIRJURI_DIAG_SHIFT") ?? Diarizer.DefaultWindowShiftRatio.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        var threshold = float.Parse(Environment.GetEnvironmentVariable("KAIKUKIRJURI_DIAG_THRESHOLD") ?? Diarizer.DefaultClusteringThreshold.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        var embeddings = (Environment.GetEnvironmentVariable("KAIKUKIRJURI_DIAG_EMBEDDING") ?? ModelStore.EmbeddingPath).Split(';', StringSplitOptions.RemoveEmptyEntries);
        var transcriptPath = Environment.GetEnvironmentVariable("KAIKUKIRJURI_DIAG_TRANSCRIPT");

        List<Utterance>? utterances = null;
        if (!string.IsNullOrEmpty(transcriptPath))
        {
            using var transcriber = new Transcriber(ModelStore.WhisperPath, ModelStore.VadPath);
            utterances = await transcriber.TranscribeAsync(speakers, TranscriptBuilder.Others, null, CancellationToken.None);
            output.WriteLine($"== Whisper: {utterances.Count} pätkää kaiutinkanavalta");
        }

        foreach (var embedding in embeddings)
        {
            using var diarizer = new Diarizer(ModelStore.SegmentationPath, embedding, threshold, count, shift);
            var watch = Stopwatch.StartNew();
            var spans = diarizer.Diarize(speakers);
            output.WriteLine($"== DIAR {Path.GetFileName(embedding)} puhujamäärä {speakersText}, kynnys {threshold}, askel {shift}: {spans.Count} jaksoa, {watch.Elapsed.TotalSeconds:F0} s");
            foreach (var group in spans.GroupBy(s => s.Speaker).OrderByDescending(g => g.Sum(s => (s.End - s.Start).TotalSeconds)))
                output.WriteLine($"  Puhuja {group.Key + 1}: {group.Count()} jaksoa, {group.Sum(s => (s.End - s.Start).TotalSeconds) / 60:F1} min, ensimmäinen {group.Min(s => s.Start):hh\\:mm\\:ss}");

            if (utterances is null) continue;
            var text = TranscriptBuilder.Format(TranscriptBuilder.Merge([], TranscriptBuilder.AssignSpeakers(utterances, spans)), DateTime.Now, TimeSpan.FromSeconds(speakers.Length / 16000.0));
            var target = Path.Combine(Path.GetDirectoryName(transcriptPath)!, $"{Path.GetFileNameWithoutExtension(transcriptPath)} [{Path.GetFileNameWithoutExtension(embedding)} {speakersText} {threshold}].txt");
            File.WriteAllText(target, text, new System.Text.UTF8Encoding(true));
            output.WriteLine($"  kirjoitettu {target}");
        }
    }
}
