using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests.DiarizationEval;

/// <summary>
/// Line-level speaker reference: a hand-corrected copy of the app's own transcript text, where every line
/// "[hh:mm:ss] Speaker: text" says who spoke from that moment until the next line of a remote speaker.
/// The speaker named <paramref name="ignoredSpeaker"/> (the user's microphone track) is left out, because only the
/// diarized speaker track is scored.
/// </summary>
/// <example>
/// <code>
/// var reference = new LineReference(File.ReadAllText("meeting litterointi.txt"));
/// var pairs = reference.PairWords(utterances); // (reference speaker, hypothesis speaker) for every hypothesis word
/// var wder = DiarizationScoring.Wder(pairs);
/// </code>
/// </example>
internal sealed class LineReference
{
    public LineReference(string transcript, string ignoredSpeaker = TranscriptBuilder.Me)
    {
        lines = [.. TranscriptBuilder.SpeakerLines(transcript).Where(l => l.Speaker != ignoredSpeaker).OrderBy(l => l.Start)];
    }

    /// <summary>The distinct reference speakers in order of appearance.</summary>
    public IReadOnlyList<string> Speakers => [.. lines.Select(l => l.Speaker).Distinct()];

    /// <summary>The reference speaker at the given moment; null before the first line.</summary>
    public string? SpeakerAt(TimeSpan time) =>
        lines.LastOrDefault(l => l.Start <= time) is { Speaker: { } speaker } ? speaker : null;

    /// <summary>
    /// Pairs the reference speaker with the hypothesis speaker for every word of the utterances. The words of an
    /// utterance are spread evenly over its duration, because the utterances given here no longer carry word timings. Words before the
    /// first reference line are left out.
    /// </summary>
    public List<(string Reference, string Hypothesis)> PairWords(IEnumerable<Utterance> utterances)
    {
        var pairs = new List<(string, string)>();
        foreach (var utterance in utterances)
        {
            var words = UncertainWords.Clean(utterance.Text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < words.Length; i++)
            {
                var time = utterance.Start + (utterance.End - utterance.Start) * ((i + 0.5) / words.Length);
                if (SpeakerAt(time) is { } speaker)
                    pairs.Add((speaker, utterance.Speaker));
            }
        }
        return pairs;
    }

    private readonly List<(TimeSpan Start, string Speaker)> lines;
}
