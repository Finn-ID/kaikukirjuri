namespace Kaikukirjuri.Transcription;

/// <summary>
/// Turns the tokens of one Whisper segment into timed words. Whisper cuts Finnish words into several sub-word
/// tokens, so the tokens are first merged into words (the same grouping that <see cref="UncertainWords"/> uses).
/// </summary>
/// <example>
/// <code>
/// var words = WordTimings.Build(" Hei Matti.", tokens, chunkStart); // [Hei 0.3–0.6 s, Matti. 0.6–1.1 s] shifted by chunkStart
/// </code>
/// </example>
internal static class WordTimings
{
    /// <summary>
    /// Builds the timed words of a segment, or null when the tokens do not match the text (a different word count,
    /// or no words), in which case the caller falls back to segment-level timing.
    /// With DTW timestamps (every token has one) a word starts at the DTW time of its first token and ends where
    /// the next word starts, or for the final word at the later of the DTW start and the plain end of its last token
    /// (the DTW time of a closing punctuation token marks where the speech stopped). Without DTW a word spans the
    /// plain start of its first token to the plain end of its last; those times drift by up to a second on long
    /// segments, which is why DTW is preferred. A word never lasts longer than <see cref="MaxWordSpan"/>, so a pause
    /// after it is not counted as speech.
    /// </summary>
    /// <param name="markedText">The segment text as stored in the transcript, with uncertainty marks.</param>
    /// <param name="tokens">The segment tokens in order, times relative to the start of the audio chunk.</param>
    /// <param name="offset">Start of the chunk on the track timeline, added to every time.</param>
    public static List<TimedWord>? Build(string markedText, IEnumerable<TokenTiming> tokens, TimeSpan offset)
    {
        var groups = UncertainWords.GroupIntoWords(tokens.Select(t => (t.Text, Value: t)));
        var texts = markedText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (groups.Count == 0 || groups.Count != texts.Length)
            return null;
        var useDtw = groups.All(word => word.All(t => t.Value.Dtw is not null));
        var starts = groups.Select(word => useDtw ? word[0].Value.Dtw!.Value : word[0].Value.Start).ToList();
        var words = new List<TimedWord>(groups.Count);
        for (var i = 0; i < groups.Count; i++)
        {
            var last = groups[i][^1].Value;
            var end = !useDtw ? last.End : i + 1 < groups.Count ? starts[i + 1] : Max(last.Dtw!.Value, last.End);
            words.Add(new TimedWord(offset + starts[i], offset + Clamp(end, starts[i], starts[i] + MaxWordSpan), texts[i]));
        }
        return words;
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private static TimeSpan Clamp(TimeSpan value, TimeSpan min, TimeSpan max) => value < min ? min : value > max ? max : value;

    // shortcut: a guessed cap of 0.8 s per word; tune it with the diarization evaluation set if long words get cut.
    private static readonly TimeSpan MaxWordSpan = TimeSpan.FromMilliseconds(800);
}

/// <summary>
/// One Whisper token with its timing relative to the audio chunk: plain token start and end, and the DTW start
/// time when DTW timestamps were computed (null otherwise).
/// </summary>
internal readonly record struct TokenTiming(string Text, TimeSpan Start, TimeSpan End, TimeSpan? Dtw);
