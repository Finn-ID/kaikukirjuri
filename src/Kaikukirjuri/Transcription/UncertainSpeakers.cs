namespace Kaikukirjuri.Transcription;

/// <summary>
/// Marking of speaker lines whose speaker the diarization is unsure of, for the transcript view. A line is doubtful
/// when its <see cref="Utterance.Confidence"/> (a margin: similarity to the own speaker minus similarity to the nearest
/// other speaker, see <see cref="SpeakerSpan.Confidence"/>) is below <see cref="Threshold"/>; an unknown confidence is
/// never doubtful. A doubtful line ends in <see cref="Mark"/> in the text shown by the view, and
/// <see cref="UncertainWords.Clean"/> removes the mark before the text is saved or copied, as it does for uncertain words.
/// </summary>
/// <example>
/// <code>
/// UncertainSpeakers.IsDoubtful(0.02); // true
/// UncertainSpeakers.IsDoubtful(null); // false
/// </code>
/// </example>
public static class UncertainSpeakers
{
    /// <summary>End-of-line mark of a doubtful speaker line (Unicode private use area, next to the uncertain-word marks).</summary>
    public const char Mark = '';

    /// <summary>
    /// Confidence margin below which a speaker line is marked. Measured on span level on seven AMI meetings (English,
    /// 3-5 speakers, 1300 spans with a confidence) diarized with the app's defaults: 7 % of the speech time falls
    /// below 0.1, and of that time 41 % is under a speaker the reference does not give it to (4 % of all speech is),
    /// so a mark is about ten times as likely to be right as a random line; the marks cover 75 % of the wrongly
    /// attributed time. 0.05 would mark 6 % and catch 66 %, 0.2 would mark 11 % and catch 89 % at 34 % precision.
    /// </summary>
    // shortcut: measured on diarization spans of English AMI meetings, not on lines of Finnish meetings; recheck the
    // share of marked lines on real Finnish transcripts and move the limit if it marks far more than about a tenth.
    public const double Threshold = 0.1;

    /// <summary>Whether a confidence calls for marking the line; false when the confidence is unknown.</summary>
    public static bool IsDoubtful(double? confidence) => confidence < Threshold;

    /// <summary>Whether a line of the view text carries the doubtful-speaker mark.</summary>
    public static bool IsMarked(string line) => line.Contains(Mark);
}
