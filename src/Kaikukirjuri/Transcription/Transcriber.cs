using System.IO;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Transcribes one 16 kHz mono channel in Finnish with Whisper. Silence is first filtered out
/// with Silero VAD, so that Whisper does not invent text in an empty spot or get stuck repeating the same sentence.
/// The graphics card (Vulkan) is primary, the processor is the fallback.
/// </summary>
/// <example>
/// <code>
/// using var transcriber = new Transcriber(ModelStore.WhisperPath, ModelStore.VadPath);
/// var utterances = await transcriber.TranscribeAsync(samples, "Minä", progress, ct);
/// </code>
/// </example>
public sealed class Transcriber : IDisposable
{
    /// <param name="vocabulary">Names and terms as a prompt for Whisper; empty = no prompt.</param>
    /// <param name="wordTimings">Ask Whisper for token timestamps and give every utterance timed words; false = segment timings only.</param>
    public Transcriber(string whisperModelPath, string vadModelPath, string? vocabulary = null, bool wordTimings = true)
    {
        RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu];
        var heads = wordTimings ? DtwPresetFor(whisperModelPath) : WhisperAlignmentHeadsPreset.None;
        whisperFactory = WhisperFactory.FromPath(whisperModelPath, new WhisperFactoryOptions
        {
            UseFlashAttention = false,
            UseDtwTimeStamps = heads != WhisperAlignmentHeadsPreset.None,
            HeadsPreset = heads,
        });
        vadFactory = WhisperVadFactory.FromPath(vadModelPath);
        this.vocabulary = string.IsNullOrWhiteSpace(vocabulary) ? null : vocabulary.Trim();
        this.wordTimings = wordTimings;
        dtwActive = heads != WhisperAlignmentHeadsPreset.None;
    }

    /// <summary>
    /// The DTW alignment-heads preset of a catalogue model by file name, or None for a model without one (the
    /// Finnish-NLP fine-tunes, quantized or custom files), which then gets plain token timestamps. DTW does not
    /// work with flash attention, which the transcriber never enables.
    /// </summary>
    /// <example>
    /// <code>
    /// DtwPresetFor(@"C:\models\ggml-large-v3-turbo.bin") // LargeV3Turbo
    /// </code>
    /// </example>
    internal static WhisperAlignmentHeadsPreset DtwPresetFor(string whisperModelPath) =>
        DtwPresets.GetValueOrDefault(Path.GetFileName(whisperModelPath), WhisperAlignmentHeadsPreset.None);

    /// <summary>Name of the loaded runtime ("Vulkan" or "Cpu"); empty before the first model load.</summary>
    public static string LoadedRuntime => RuntimeOptions.LoadedLibrary?.ToString() ?? "";

    /// <summary>
    /// Returns the utterances on the timeline of the whole channel with the given speaker name. Status messages have the form
    /// "Litteroidaan Minä: 00:03:12", where the time is the duration of the speech processed so far.
    /// Uncertain words are marked in the text with the <see cref="UncertainWords"/> marks.
    /// </summary>
    public async Task<List<Utterance>> TranscribeAsync(float[] samples16k, string speaker, IProgress<string>? status, CancellationToken ct)
    {
        var speechSpans = await DetectSpeechAsync(samples16k, ct);
        return await TranscribeAsync(samples16k, speechSpans, speaker,
            processed => status?.Report($"Litteroidaan {speaker}: {processed:hh\\:mm\\:ss}"), ct);
    }

    /// <summary>
    /// Transcribes speech spans that have already been detected. <paramref name="speechProcessed"/> gets, after each Whisper segment,
    /// the duration of the speech processed so far, so that the caller can calculate the progress.
    /// </summary>
    public async Task<List<Utterance>> TranscribeAsync(float[] samples16k, IReadOnlyList<(TimeSpan Start, TimeSpan End)> speechSpans, string speaker, Action<TimeSpan>? speechProcessed, CancellationToken ct)
    {
        if (speechSpans.Count == 0)
            return [];
        var builder = whisperFactory.CreateBuilder().WithLanguage("fi").WithProbabilities();
        if (wordTimings)
            builder = builder.WithTokenTimestamps();
        if (vocabulary is not null)
            builder = builder.WithPrompt(vocabulary);
        await using var processor = builder.Build();
        var utterances = new List<Utterance>();
        var done = TimeSpan.Zero;
        // Without DTW the word times are too inexact for telling which span a word belongs to, so every span is a call of its own.
        var groups = dtwActive ? PackSpans(speechSpans) : [.. speechSpans.Select(span => new List<(TimeSpan Start, TimeSpan End)> { span })];
        foreach (var group in groups)
        {
            var lines = await TranscribeGroupAsync(processor, samples16k, group, speaker, reached => speechProcessed?.Invoke(done + reached), ct);
            foreach (var span in SpansToRetry(group, lines))
                lines.AddRange(await TranscribeGroupAsync(processor, samples16k, [span], speaker, null, ct));
            utterances.AddRange(lines.OrderBy(line => line.Start));
            done += SpeechUntil(group, group[^1].End);
            speechProcessed?.Invoke(done);
        }
        return utterances;
    }

    /// <summary>
    /// Transcribes one group of spans. After each line, <paramref name="speechReached"/> gets how much of the group's
    /// speech has been handled.
    /// </summary>
    private async Task<List<Utterance>> TranscribeGroupAsync(WhisperProcessor processor, float[] samples16k, List<(TimeSpan Start, TimeSpan End)> group, string speaker, Action<TimeSpan>? speechReached, CancellationToken ct)
    {
        var lines = new List<Utterance>();
        foreach (var (start, end) in WhisperWindows(samples16k, group[0].Start, group[^1].End))
        {
            var slice = Slice(samples16k, start, end);
            SilenceGaps(slice, start, group);
            var chunk = dtwActive ? PrepareForDtw(slice) : slice;
            if (chunk is null)
                continue;
            await foreach (var segment in processor.ProcessAsync(chunk, ct))
            {
                var text = UncertainWords.Mark(segment.Text, segment.Tokens.Select(t => (t.Text ?? "", t.Probability))).Trim();
                if (HasLetters(text))
                    lines.AddRange(SplitAtGaps(new Utterance(start + segment.Start, start + segment.End, speaker, text, WordsOf(segment, text, start)), group));
                speechReached?.Invoke(SpeechUntil(group, start + Min(segment.End, end - start)));
            }
        }
        return lines;
    }

    /// <summary>
    /// The spans of a packed group that got no line. In a call with several spans Whisper sometimes passes over a short one
    /// or stops before the last ones, and those replies would be missing completely. A span that already had a call of its
    /// own is not tried again, because the result would be the same.
    /// </summary>
    /// <example>
    /// <code>
    /// SpansToRetry([(0 s, 1 s), (5 s, 6 s)], [a line at 0–1 s]) // [(5 s, 6 s)]
    /// </code>
    /// </example>
    internal static List<(TimeSpan Start, TimeSpan End)> SpansToRetry(List<(TimeSpan Start, TimeSpan End)> group, List<Utterance> lines) =>
        group.Count == 1 ? [] : group.FindAll(span => !lines.Exists(line => line.Start <= span.End && line.End >= span.Start));

    /// <summary>
    /// Groups neighbouring speech spans that fit together in one <see cref="MaxDtwWindow"/>. A Whisper call costs about
    /// the same for 2 s and 14 s of audio, because it always processes a full 30 s window, so a meeting with many short
    /// turns needs far fewer calls this way. A span longer than the window stays alone.
    /// </summary>
    /// <example>
    /// <code>
    /// PackSpans([(0 s, 3 s), (5 s, 9 s), (40 s, 50 s)]) // [(0, 3), (5, 9)] and [(40, 50)]
    /// </code>
    /// </example>
    internal static List<List<(TimeSpan Start, TimeSpan End)>> PackSpans(IReadOnlyList<(TimeSpan Start, TimeSpan End)> spans)
    {
        var groups = new List<List<(TimeSpan Start, TimeSpan End)>>();
        foreach (var span in spans)
        {
            if (groups.Count > 0 && span.End - groups[^1][0].Start <= MaxDtwWindow)
                groups[^1].Add(span);
            else
                groups.Add([span]);
        }
        return groups;
    }

    /// <summary>
    /// Silences the parts of a group's audio that are between its spans, so that the noise and the quiet echo that
    /// speech detection left out do not reach Whisper. <paramref name="audio"/> begins at <paramref name="start"/> of the track.
    /// </summary>
    internal static void SilenceGaps(float[] audio, TimeSpan start, IReadOnlyList<(TimeSpan Start, TimeSpan End)> group)
    {
        for (var i = 1; i < group.Count; i++)
        {
            var from = (int)((group[i - 1].End - start).TotalSeconds * SampleRate);
            var to = (int)((group[i].Start - start).TotalSeconds * SampleRate);
            audio.AsSpan(from..to).Clear();
        }
    }

    /// <summary>
    /// Cuts a line at the gaps between the spans of its group, and keeps the times of each part inside the span its words
    /// are in. Whisper can continue a line over a gap, and it often starts the line after a gap where the previous one
    /// ended. The text would then stand many seconds too early, before what the other track says in between. A word that
    /// starts in a gap belongs to the span after it. A line without word timings stays as it is.
    /// </summary>
    /// <example>
    /// <code>
    /// SplitAtGaps(line, [(0 s, 1 s), (20 s, 22 s)]) // "Joo. Mennään." from 0 s to 21 s becomes "Joo." 0–1 s and "Mennään." 20–21 s
    /// </code>
    /// </example>
    internal static IEnumerable<Utterance> SplitAtGaps(Utterance line, IReadOnlyList<(TimeSpan Start, TimeSpan End)> group)
    {
        if (line.Words is null)
            return [line];
        return line.Words.GroupBy(word => group.FirstOrDefault(span => word.Start < span.End, group[^1])).Select(part =>
        {
            TimeSpan Inside(TimeSpan time) => Max(part.Key.Start, Min(time, part.Key.End));
            return new Utterance(Inside(line.Start), Inside(line.End), line.Speaker, string.Join(' ', part.Select(word => word.Text)),
                [.. part.Select(word => word with { Start = Inside(word.Start), End = Inside(word.End) })]);
        });
    }

    /// <summary>How much of the group's speech, gaps left out, comes before the given point of the track.</summary>
    private static TimeSpan SpeechUntil(List<(TimeSpan Start, TimeSpan End)> group, TimeSpan point) =>
        group.Aggregate(TimeSpan.Zero, (sum, span) => sum + Max(TimeSpan.Zero, Min(point, span.End) - span.Start));

    /// <summary>
    /// The pieces of a speech span to give Whisper one call each. Normally the whole span. With DTW timestamps whisper.cpp
    /// stops after the first 30 s window of a call and drops the rest of the audio, so a longer span is cut into pieces
    /// under 30 s, each cut at the quietest point near its end to avoid splitting a word.
    /// </summary>
    private IEnumerable<(TimeSpan Start, TimeSpan End)> WhisperWindows(float[] samples, TimeSpan start, TimeSpan end) =>
        dtwActive ? SplitSpan(samples, start, end) : [(start, end)];

    /// <summary>
    /// Cuts a span longer than <see cref="MaxDtwWindow"/> into pieces of at most that length, each cut at the quietest
    /// point of the last <see cref="CutSearchLength"/> of its window. The search stops <see cref="MinTailWindow"/> before
    /// the span end, so the last piece is never shorter than that: whisper.cpp aborts the whole process on a very short
    /// chunk with DTW on. A span that fits in one window is returned as is.
    /// </summary>
    /// <example>
    /// <code>
    /// SplitSpan(samples, TimeSpan.Zero, TimeSpan.FromSeconds(28.14)); // two pieces, the second at least 1 s long
    /// </code>
    /// </example>
    internal static IEnumerable<(TimeSpan Start, TimeSpan End)> SplitSpan(float[] samples, TimeSpan start, TimeSpan end)
    {
        while (end - start > MaxDtwWindow)
        {
            var limit = Min(start + MaxDtwWindow, end - MinTailWindow);
            var cut = QuietestPoint(samples, limit - CutSearchLength, limit);
            yield return (start, cut);
            start = cut;
        }
        yield return (start, end);
    }

    /// <summary>
    /// Makes a chunk safe for decoding with DTW timestamps: whisper.cpp aborts the whole process on a chunk too short
    /// for the DTW median filter. A chunk under <see cref="MinDecodableChunkSamples"/> holds almost no speech and is
    /// dropped (null), because padding a near-silent sliver invites hallucinated text and the exact length at which
    /// whisper.cpp skips it by itself is fuzzy. A chunk under <see cref="MinDtwChunkSamples"/> gets silence appended,
    /// so the timestamps stay relative to the chunk start.
    /// </summary>
    /// <example>
    /// <code>
    /// PrepareForDtw(new float[2400]).Length // 4000: 0.15 s becomes 0.25 s
    /// PrepareForDtw(new float[1000])        // null: under 0.1 s
    /// </code>
    /// </example>
    internal static float[]? PrepareForDtw(float[] chunk)
    {
        if (chunk.Length < MinDecodableChunkSamples)
            return null;
        if (chunk.Length >= MinDtwChunkSamples)
            return chunk;
        var padded = new float[MinDtwChunkSamples];
        chunk.CopyTo(padded, 0);
        return padded;
    }

    /// <summary>
    /// The centre of the quietest 50 ms frame between <paramref name="from"/> and <paramref name="to"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// QuietestPoint(samples, TimeSpan.FromSeconds(22), TimeSpan.FromSeconds(28)); // e.g. 26.775 s, in a pause
    /// </code>
    /// </example>
    internal static TimeSpan QuietestPoint(float[] samples, TimeSpan from, TimeSpan to)
    {
        var frame = SampleRate / 20;
        var first = (int)(from.TotalSeconds * SampleRate);
        var last = Math.Min((int)(to.TotalSeconds * SampleRate), samples.Length) - frame;
        var best = first;
        var bestLevel = float.MaxValue;
        for (var i = first; i <= last; i += frame)
        {
            var level = 0f;
            for (var j = i; j < i + frame; j++) level += Math.Abs(samples[j]);
            if (level < bestLevel) (best, bestLevel) = (i, level);
        }
        return TimeSpan.FromSeconds((best + frame / 2.0) / SampleRate);
    }

    public void Dispose()
    {
        vadFactory.Dispose();
        whisperFactory.Dispose();
    }

    /// <summary>
    /// Detects the speech spans and merges those whose gap is under a second, so that Whisper gets whole sentences.
    /// A small margin is added to both ends of the spans. Spans whose peak level stays below -40 dBFS
    /// are skipped: they are sound leaked from the headphones into the microphone, or noise, which Whisper would otherwise
    /// amplify and transcribe as garble.
    /// </summary>
    public async Task<List<(TimeSpan Start, TimeSpan End)>> DetectSpeechAsync(float[] samples, CancellationToken ct)
    {
        if (samples.Length == 0)
            return [];
        using var vad = vadFactory.CreateBuilder().Build();
        var total = TimeSpan.FromSeconds((double)samples.Length / SampleRate);
        var merged = new List<(TimeSpan Start, TimeSpan End)>();
        foreach (var segment in await vad.DetectSpeechAsync(samples, ct))
        {
            var start = Max(segment.Start - Margin, TimeSpan.Zero);
            var end = Min(segment.End + Margin, total);
            if (Peak(Slice(samples, start, end)) < MinSpeechPeak)
                continue;
            if (merged.Count > 0 && start - merged[^1].End < MergeGap)
                merged[^1] = (merged[^1].Start, end);
            else
                merged.Add((start, end));
        }
        return merged;
    }

    /// <summary>The timed words of a segment on the track timeline; null when word timings are off or the tokens do not match the text.</summary>
    private List<TimedWord>? WordsOf(SegmentData segment, string text, TimeSpan chunkStart) =>
        wordTimings ? WordTimings.Build(text, segment.Tokens.Select(ToTiming), chunkStart) : null;

    /// <summary>Converts a Whisper token to a <see cref="TokenTiming"/>; a negative DTW time means DTW was not computed.</summary>
    private static TokenTiming ToTiming(WhisperToken token) =>
        new(token.Text ?? "", Centiseconds(token.Start), Centiseconds(token.End), token.DtwTimestamp >= 0 ? Centiseconds(token.DtwTimestamp) : null);

    /// <summary>Whisper times are in units of 10 ms.</summary>
    private static TimeSpan Centiseconds(long value) => TimeSpan.FromMilliseconds(value * 10);

    private static float[] Slice(float[] samples, TimeSpan start, TimeSpan end) =>
        samples[(int)(start.TotalSeconds * SampleRate)..(int)(end.TotalSeconds * SampleRate)];

    private static float Peak(ReadOnlySpan<float> samples)
    {
        var peak = 0f;
        foreach (var s in samples) peak = Math.Max(peak, Math.Abs(s));
        return peak;
    }

    private static bool HasLetters(string text) => text.Any(char.IsLetter);
    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private readonly WhisperFactory whisperFactory;
    private readonly WhisperVadFactory vadFactory;
    private readonly string? vocabulary;
    private readonly bool wordTimings;
    private readonly bool dtwActive;
    private const int SampleRate = 16000;
    private static readonly TimeSpan MaxDtwWindow = TimeSpan.FromSeconds(28);
    private static readonly TimeSpan CutSearchLength = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan MinTailWindow = TimeSpan.FromSeconds(1);
    // whisper.cpp aborts on a chunk under about 0.17 s with DTW (filter_width < a->ne[2]); 0.25 s leaves margin.
    private const int MinDtwChunkSamples = SampleRate / 4;
    private const int MinDecodableChunkSamples = SampleRate / 10;
    private static readonly Dictionary<string, WhisperAlignmentHeadsPreset> DtwPresets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ggml-large-v3-turbo.bin"] = WhisperAlignmentHeadsPreset.LargeV3Turbo,
        ["ggml-large-v3.bin"] = WhisperAlignmentHeadsPreset.LargeV3,
    };
    private static readonly TimeSpan Margin = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan MergeGap = TimeSpan.FromSeconds(1);
    // shortcut: a fixed -40 dBFS gate; if the user's microphone level is quieter than this, the speech is left out
    // (the level bar reveals it). Change to be relative to the speaker track if speech gets lost in manual testing.
    public const float MinSpeechPeak = 0.01f;
}
