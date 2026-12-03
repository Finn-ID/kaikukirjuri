namespace Kaikukirjuri.Tests.DiarizationEval;

/// <summary>
/// Diarization error components in seconds of speaker time. <see cref="Der"/> is their sum divided by the
/// reference speech time.
/// </summary>
internal readonly record struct DerResult(double Missed, double FalseAlarm, double Confusion, double Reference)
{
    public double Der => Reference == 0 ? 0 : (Missed + FalseAlarm + Confusion) / Reference;
}

/// <summary>
/// Diarization metrics on RTTM segments: speaker-count error, diarization error rate (DER), Jaccard error rate
/// (JER) and word diarization error rate (WDER). Speaker labels of the hypothesis are matched to the reference
/// labels optimally, so the labels themselves do not have to agree.
/// </summary>
/// <example>
/// <code>
/// var der = DiarizationScoring.Der(reference, hypothesis, DiarizationScoring.StandardCollar).Der;
/// var jer = DiarizationScoring.Jer(reference, hypothesis, collar: 0);
/// </code>
/// </example>
internal static class DiarizationScoring
{
    /// <summary>The usual scoring collar in seconds: time within this distance of a reference boundary is not scored.</summary>
    public const double StandardCollar = 0.25;

    /// <summary>Detected minus real number of speakers; positive when the hypothesis has too many.</summary>
    public static int SpeakerCountError(IReadOnlyList<RttmSegment> reference, IReadOnlyList<RttmSegment> hypothesis) =>
        Speakers(hypothesis).Count - Speakers(reference).Count;

    /// <summary>
    /// Diarization error rate: missed speech, false alarm and speaker confusion over the reference speech time.
    /// Overlapping speech counts once per speaker. <paramref name="collar"/> seconds around every reference
    /// boundary are left out of scoring.
    /// </summary>
    public static DerResult Der(IReadOnlyList<RttmSegment> reference, IReadOnlyList<RttmSegment> hypothesis, double collar)
    {
        var frames = BuildFrames(reference, hypothesis, collar);
        var map = MatchSpeakers(Speakers(reference), Speakers(hypothesis), (r, h) => frames.Where(f => f.Reference.Contains(r) && f.Hypothesis.Contains(h)).Sum(f => f.Duration));

        double missed = 0, falseAlarm = 0, confusion = 0, total = 0;
        foreach (var f in frames)
        {
            var correct = f.Reference.Count(r => map.TryGetValue(r, out var h) && f.Hypothesis.Contains(h));
            missed += f.Duration * Math.Max(0, f.Reference.Count - f.Hypothesis.Count);
            falseAlarm += f.Duration * Math.Max(0, f.Hypothesis.Count - f.Reference.Count);
            confusion += f.Duration * (Math.Min(f.Reference.Count, f.Hypothesis.Count) - correct);
            total += f.Duration * f.Reference.Count;
        }
        return new DerResult(missed, falseAlarm, confusion, total);
    }

    /// <summary>
    /// Jaccard error rate: 1 minus the mean Jaccard index (shared speech time over combined speech time) between
    /// every reference speaker and its matched hypothesis speaker. A reference speaker without a match scores 0,
    /// so every speaker weighs the same however little they speak.
    /// </summary>
    public static double Jer(IReadOnlyList<RttmSegment> reference, IReadOnlyList<RttmSegment> hypothesis, double collar)
    {
        var frames = BuildFrames(reference, hypothesis, collar);
        var referenceSpeakers = Speakers(reference).Where(r => frames.Any(f => f.Reference.Contains(r))).ToList();
        if (referenceSpeakers.Count == 0)
            return 0;
        double Jaccard(string r, string h)
        {
            var shared = frames.Where(f => f.Reference.Contains(r) && f.Hypothesis.Contains(h)).Sum(f => f.Duration);
            var combined = frames.Where(f => f.Reference.Contains(r) || f.Hypothesis.Contains(h)).Sum(f => f.Duration);
            return combined == 0 ? 0 : shared / combined;
        }
        var map = MatchSpeakers(referenceSpeakers, Speakers(hypothesis), Jaccard);
        return 1 - referenceSpeakers.Average(r => map.TryGetValue(r, out var h) ? Jaccard(r, h) : 0);
    }

    /// <summary>
    /// Word diarization error rate: the share of words whose hypothesis speaker, after optimal label matching,
    /// differs from the reference speaker. Hypothesis speakers beyond the number of reference speakers count as
    /// errors for all their words. No words give 0.
    /// </summary>
    /// <example>
    /// <code>
    /// Wder([("A", "x"), ("A", "x"), ("B", "x")]); // 1/3: the word of B sits under the speaker matched to A
    /// </code>
    /// </example>
    public static double Wder(IReadOnlyList<(string Reference, string Hypothesis)> words)
    {
        if (words.Count == 0)
            return 0;
        var map = MatchSpeakers(
            [.. words.Select(w => w.Reference).Distinct()],
            [.. words.Select(w => w.Hypothesis).Distinct()],
            (r, h) => words.Count(w => w.Reference == r && w.Hypothesis == h));
        var correct = words.Count(w => map.TryGetValue(w.Reference, out var h) && h == w.Hypothesis);
        return 1.0 - (double)correct / words.Count;
    }

    /// <summary>The distinct speaker labels of the segments.</summary>
    private static List<string> Speakers(IEnumerable<RttmSegment> segments) =>
        [.. segments.Select(s => s.Speaker).Distinct()];

    /// <summary>Maps reference speakers to the hypothesis speakers that maximize the total score; unmatched speakers are absent.</summary>
    private static Dictionary<string, string> MatchSpeakers(IReadOnlyList<string> reference, IReadOnlyList<string> hypothesis, Func<string, string, double> score)
    {
        var gain = new double[reference.Count, hypothesis.Count];
        for (var r = 0; r < reference.Count; r++)
            for (var h = 0; h < hypothesis.Count; h++)
                gain[r, h] = score(reference[r], hypothesis[h]);
        var columns = OptimalAssignment.Maximize(gain);
        return Enumerable.Range(0, reference.Count).Where(r => columns[r] >= 0).ToDictionary(r => reference[r], r => hypothesis[columns[r]]);
    }

    /// <summary>
    /// Cuts the timeline at every segment boundary and collar edge and lists the scored pieces that contain
    /// speech, each with the speakers active in it. A piece inside a collar zone is left out.
    /// </summary>
    private static List<Frame> BuildFrames(IReadOnlyList<RttmSegment> reference, IReadOnlyList<RttmSegment> hypothesis, double collar)
    {
        var zones = collar > 0
            ? reference.SelectMany(s => new[] { s.Start, s.End }).Select(boundary => (From: boundary - collar, To: boundary + collar)).ToList()
            : [];
        var cuts = reference.Concat(hypothesis).SelectMany(s => new[] { s.Start, s.End })
            .Concat(zones.SelectMany(z => new[] { z.From, z.To }))
            .Distinct().Order().ToList();

        var frames = new List<Frame>();
        for (var i = 0; i + 1 < cuts.Count; i++)
        {
            var middle = (cuts[i] + cuts[i + 1]) / 2;
            if (zones.Any(z => middle > z.From && middle < z.To))
                continue;
            var active = new Frame(cuts[i + 1] - cuts[i], ActiveAt(reference, middle), ActiveAt(hypothesis, middle));
            if (active.Reference.Count + active.Hypothesis.Count > 0)
                frames.Add(active);
        }
        return frames;
    }

    /// <summary>The speakers whose segments cover the given moment.</summary>
    private static HashSet<string> ActiveAt(IReadOnlyList<RttmSegment> segments, double time) =>
        [.. segments.Where(s => s.Start <= time && time < s.End).Select(s => s.Speaker)];

    private readonly record struct Frame(double Duration, HashSet<string> Reference, HashSet<string> Hypothesis);
}
