namespace Kaikukirjuri.Transcription;

public static partial class TranscriptBuilder
{
    /// <summary>
    /// Names the utterances of a track by the diarization turns ("Puhuja 1", "Puhuja 2"…), word by word, and splits
    /// an utterance wherever the speaker changes; each part gets the start and end of its own words.
    /// A word takes the turn that overlaps it most (the word padded by 40 ms on both sides; the turn holding the
    /// word's midpoint always overlaps the padded word, so it needs no step of its own). A word no turn overlaps takes
    /// the nearest turn within a second, then the previous word's speaker, then the nearest turn at any distance.
    /// A run of one or two words between two runs of the same other speaker is relabeled to that speaker.
    /// An utterance without word timings (an old cache, or tokens that did not match the text) is named whole by its
    /// most overlapping turn, or the nearest one. Without any turns every utterance gets <paramref name="fallback"/>.
    /// The returned utterances carry no <see cref="Utterance.Words"/>. Each carries the speech-weighted mean of the
    /// confidences of the turns its words took (see <see cref="MeanConfidence"/>); a word relabeled by the smoothing
    /// step counts as unknown, because the confidence of its original turn belonged to another speaker.
    /// </summary>
    /// <param name="label">Start of the label, e.g. "Puhuja" or "Huone".</param>
    /// <example>
    /// <code>
    /// AssignSpeakers(micTrack, micSpans, TranscriptBuilder.Room, TranscriptBuilder.Room); // "Huone 1", "Huone 2"…
    /// </code>
    /// </example>
    public static List<Utterance> AssignSpeakers(IReadOnlyList<Utterance> track, IReadOnlyList<SpeakerSpan> spans, string label = RemoteSpeaker, string fallback = Others)
    {
        if (spans.Count == 0)
            return [.. track.Select(u => u with { Speaker = fallback, Words = null })];
        var slots = SlotsOf(track);
        var picks = PickSpeakers(slots, track, spans);
        var speakers = picks.Select(p => p.Speaker).ToArray();
        SmoothMicroTurns(speakers, [.. slots.Select(s => s.Word is null)]);
        var confidences = picks.Select((p, i) => speakers[i] == p.Speaker ? p.Confidence : null).ToArray();
        return [.. Enumerable.Range(0, slots.Count)
            .GroupBy(i => slots[i].Utterance)
            .SelectMany(group => SplitBySpeaker(track[group.Key], [.. group.Select(i => (slots[i].Word, speakers[i], confidences[i]))], label))];
    }

    /// <summary>
    /// The speech-weighted mean of the known confidences, each weighted by its duration; null when none is known.
    /// An entry without a confidence says nothing and is left out of the weights.
    /// </summary>
    /// <example>
    /// <code>
    /// MeanConfidence([(0.5, TimeSpan.FromSeconds(3)), (0.1, TimeSpan.FromSeconds(1)), (null, TimeSpan.FromSeconds(9))]) // 0.4
    /// </code>
    /// </example>
    internal static double? MeanConfidence(IEnumerable<(double? Confidence, TimeSpan Duration)> parts)
    {
        var known = parts.Where(p => p.Confidence.HasValue).Select(p => (Value: p.Confidence!.Value, Weight: Math.Max(p.Duration.TotalSeconds, MinWeightSeconds))).ToList();
        return known.Count == 0 ? null : known.Sum(p => p.Value * p.Weight) / known.Sum(p => p.Weight);
    }

    /// <summary>
    /// Relabels every run of at most <see cref="MaxMicroTurnWords"/> words that sits between two runs of the same
    /// other speaker to that speaker, in place. A locked entry (a whole utterance without word timings) is never relabeled.
    /// </summary>
    /// <example>
    /// <code>
    /// var speakers = new[] { 0, 0, 1, 0, 0 };
    /// SmoothMicroTurns(speakers, new bool[5]); // speakers is now { 0, 0, 0, 0, 0 }
    /// </code>
    /// </example>
    internal static void SmoothMicroTurns(int[] speakers, IReadOnlyList<bool> locked)
    {
        var runs = RunsOf(speakers, locked);
        for (var i = 1; i < runs.Count - 1; i++)
        {
            var (start, length) = runs[i];
            var around = speakers[runs[i - 1].Start];
            if (length <= MaxMicroTurnWords && !locked[start] && around == speakers[runs[i + 1].Start] && around != speakers[start])
                Array.Fill(speakers, around, start, length);
        }
    }

    private readonly record struct Slot(int Utterance, TimedWord? Word);

    /// <summary>The diarization speaker a slot took and the confidence of the turn that gave it (null when unknown).</summary>
    private readonly record struct Pick(int Speaker, double? Confidence);

    /// <summary>One slot per word of every utterance, or a single slot without a word for an utterance with no word timings.</summary>
    private static List<Slot> SlotsOf(IReadOnlyList<Utterance> track) =>
        [.. track.SelectMany((u, i) => u.Words is { Count: > 0 } words ? words.Select(w => new Slot(i, w)) : new[] { new Slot(i, null) })];

    /// <summary>The diarization speaker and turn confidence of every slot, in slot order; each word may fall back on the pick of the word before it.</summary>
    private static Pick[] PickSpeakers(IReadOnlyList<Slot> slots, IReadOnlyList<Utterance> track, IReadOnlyList<SpeakerSpan> spans)
    {
        var picks = new Pick[slots.Count];
        Pick? previous = null;
        for (var i = 0; i < slots.Count; i++)
        {
            picks[i] = slots[i].Word is { } word
                ? PickOfWord(word, spans, previous)
                : ToPick(ClosestSpan(track[slots[i].Utterance], spans));
            previous = picks[i];
        }
        return picks;
    }

    private static Pick ToPick(SpeakerSpan span) => new(span.Speaker, span.Confidence);

    /// <summary>The pick of one word: the most overlapping turn, else a turn within a second, else <paramref name="previous"/>, else the nearest turn.</summary>
    private static Pick PickOfWord(TimedWord word, IReadOnlyList<SpeakerSpan> spans, Pick? previous)
    {
        TimeSpan PaddedOverlap(SpeakerSpan s) => Overlap(word.Start - WordPadding, word.End + WordPadding, s.Start, s.End);
        TimeSpan Gap(SpeakerSpan s) => Max(TimeSpan.Zero, Max(word.Start, s.Start) - Min(word.End, s.End));

        var mostOverlapping = spans.MaxBy(PaddedOverlap);
        if (PaddedOverlap(mostOverlapping) > TimeSpan.Zero)
            return ToPick(mostOverlapping);
        var nearest = spans.MinBy(Gap);
        return Gap(nearest) <= NearestTurnLimit ? ToPick(nearest) : previous ?? ToPick(nearest);
    }

    /// <summary>
    /// Splits an utterance into one utterance per run of consecutive words of the same speaker. A single run keeps the
    /// utterance as it was, apart from the speaker name and the confidence.
    /// </summary>
    private static IEnumerable<Utterance> SplitBySpeaker(Utterance source, IReadOnlyList<(TimedWord? Word, int Speaker, double? Confidence)> words, string label)
    {
        TimeSpan Duration((TimedWord? Word, int Speaker, double? Confidence) w) => w.Word is { } word ? word.End - word.Start : source.End - source.Start;
        double? Confidence(IEnumerable<(TimedWord? Word, int Speaker, double? Confidence)> part) => MeanConfidence(part.Select(w => (w.Confidence, Duration(w))));

        var runs = RunsOf([.. words.Select(w => w.Speaker)], null);
        if (runs.Count == 1)
            return [source with { Speaker = SpeakerName(label, words[0].Speaker), Words = null, Confidence = Confidence(words) }];
        return runs.Select(run =>
        {
            var part = words.Skip(run.Start).Take(run.Length).ToList();
            return new Utterance(part[0].Word!.Start, part[^1].Word!.End, SpeakerName(label, part[0].Speaker), string.Join(' ', part.Select(w => w.Word!.Text)), Confidence: Confidence(part));
        });
    }

    /// <summary>
    /// The runs of equal consecutive values as (start index, length). A locked entry is a run of its own.
    /// </summary>
    private static List<(int Start, int Length)> RunsOf(IReadOnlyList<int> values, IReadOnlyList<bool>? locked)
    {
        var runs = new List<(int Start, int Length)>();
        for (var i = 0; i < values.Count; i++)
        {
            var continues = i > 0 && values[i] == values[i - 1] && !(locked?[i] ?? false) && !(locked?[i - 1] ?? false);
            if (continues)
                runs[^1] = (runs[^1].Start, runs[^1].Length + 1);
            else
                runs.Add((i, 1));
        }
        return runs;
    }

    /// <summary>"Puhuja", 0 → "Puhuja 1".</summary>
    private static string SpeakerName(string label, int speaker) => $"{label} {speaker + 1}";

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private const int MaxMicroTurnWords = 2;
    private const double MinWeightSeconds = 0.001;
    private static readonly TimeSpan WordPadding = TimeSpan.FromMilliseconds(40);
    private static readonly TimeSpan NearestTurnLimit = TimeSpan.FromSeconds(1);
}
