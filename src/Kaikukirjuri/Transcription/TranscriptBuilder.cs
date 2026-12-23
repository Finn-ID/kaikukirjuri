using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Merges the transcriptions of the microphone and speaker tracks into one text labeled by speaker.
/// Pure logic without audio or model libraries.
/// </summary>
public static partial class TranscriptBuilder
{
    public const string Me = "Minä";
    public const string Others = "Muut";

    /// <summary>Start of the label of the speakers on the speaker track: "Puhuja 1", "Puhuja 2"…</summary>
    public const string RemoteSpeaker = "Puhuja";

    /// <summary>Start of the label of the speakers on the microphone track of a room meeting ("Huone 1"…), and the name if the speakers were not separated.</summary>
    public const string Room = "Huone";

    /// <summary>
    /// Removes utterances that consist only of Whisper's known hallucinated phrases
    /// ("Kiitos kun katsoit!", "Tekstitys: …"). They arise from silence or noise, not from speech.
    /// An ordinary "Kiitos." is kept.
    /// </summary>
    public static List<Utterance> RemoveHallucinations(IReadOnlyList<Utterance> utterances) =>
        [.. utterances.Where(u => !IsHallucination(u.Text))];

    private static bool IsHallucination(string text)
    {
        var sentences = Sentence().Matches(UncertainWords.Clean(text)).Select(m => m.Value.Trim()).Where(s => Words(s).Length > 0).ToList();
        return sentences.Count > 0 && sentences.All(s =>
            s.StartsWith(SubtitleCredit, StringComparison.OrdinalIgnoreCase) || HallucinatedPhrases.Contains(string.Join(' ', Words(s))));
    }

    /// <summary>
    /// Collapses repetition loops: when the same sentence or clause of at least two words repeats at least
    /// four times in a row, one is left. A genuine repetition in speech ("Ihan hyvä, ihan hyvä, ihan hyvä") usually stops at three,
    /// Whisper's loop goes on longer. Run on the merged paragraphs, so that consecutive segments of the same
    /// speaker are handled too.
    /// </summary>
    public static List<Utterance> CollapseRepeats(IReadOnlyList<Utterance> utterances) =>
        [.. utterances.Select(u => u with { Text = CollapseRepeats(u.Text), Words = null })];

    /// <summary>
    /// Collapses the repetition loops of one text; a text without repetitions is returned as it is.
    /// </summary>
    /// <example>
    /// <code>
    /// CollapseRepeats("Hei. Mennään eteenpäin. Mennään eteenpäin. Mennään eteenpäin. Mennään eteenpäin.") // "Hei. Mennään eteenpäin."
    /// </code>
    /// </example>
    internal static string CollapseRepeats(string text)
    {
        var clauses = Clause().Matches(text).Select(m => m.Value.Trim()).Where(c => c.Length > 0).ToList();
        var result = new List<string>();
        var collapsed = false;
        for (var i = 0; i < clauses.Count;)
        {
            var key = Words(clauses[i]);
            var run = 1;
            while (i + run < clauses.Count && Words(clauses[i + run]).SequenceEqual(key)) run++;
            if (run >= MinRepeats && key.Length >= MinRepeatWords)
            {
                var last = clauses[i + run - 1];
                result.Add(clauses[i].TrimEnd(ClauseEnds) + last[last.TrimEnd(ClauseEnds).Length..]);
                collapsed = true;
            }
            else
                result.AddRange(clauses.GetRange(i, run));
            i += run;
        }
        return collapsed ? string.Join(' ', result) : text;
    }

    /// <summary>
    /// Drops microphone segments that are echo of speech heard from the speakers: a speaker segment overlaps in time
    /// and contains a large enough share of the words of the microphone segment. A short answer ("Joo.") is dropped only
    /// if the text is exactly the same, so that real short replies do not disappear inside another, longer sentence.
    /// </summary>
    public static List<Utterance> RemoveEcho(IReadOnlyList<Utterance> mic, IReadOnlyList<Utterance> speakers, double threshold = EchoThreshold) =>
        [.. mic.Where(m => !speakers.Any(s => Overlap(m, s) > TimeSpan.Zero && IsEcho(m.Text, s.Text, threshold)))];

    private static bool IsEcho(string micText, string speakerText, double threshold)
    {
        var micWords = Words(micText);
        var speakerWords = Words(speakerText);
        if (micWords.Length < MinEchoWords)
            return micWords.SequenceEqual(speakerWords);
        return WordSimilarity(micWords, speakerWords) >= threshold;
    }

    /// <summary>
    /// Orders the utterances of both tracks by start time and merges consecutive turns of the same speaker into paragraphs.
    /// </summary>
    public static List<Utterance> Merge(IReadOnlyList<Utterance> mic, IReadOnlyList<Utterance> speakers)
    {
        var merged = new List<Utterance>();
        foreach (var next in mic.Concat(speakers).OrderBy(u => u.Start))
        {
            if (merged.Count > 0 && merged[^1].Speaker == next.Speaker)
                merged[^1] = merged[^1] with { End = next.End, Text = $"{merged[^1].Text} {next.Text}", Words = null, Confidence = MeanConfidence([(merged[^1].Confidence, merged[^1].End - merged[^1].Start), (next.Confidence, next.End - next.Start)]) };
            else
                merged.Add(next);
        }
        return merged;
    }

    /// <summary>
    /// Formats the content of the text file: title line, optional participant line, an empty line and the lines
    /// "[hh:mm:ss] Puhuja: teksti" with CRLF line breaks. The title replaces the "Kaikukirjuri" at the start of the title line.
    /// </summary>
    /// <example>
    /// <code>
    /// Viikkopalaveri – nauhoitus 20.10.2026 klo 14:30, kesto 47 min
    /// Osallistujat: Matti, Liisa
    ///
    /// [00:00:05] Minä: Terve, kuuluuko hyvin?
    /// </code>
    /// </example>
    public static string Format(IReadOnlyList<Utterance> utterances, DateTime startedAt, TimeSpan duration, string? title = null, string? participants = null)
    {
        var text = new StringBuilder();
        var heading = string.IsNullOrWhiteSpace(title) ? "Kaikukirjuri" : title.Trim();
        text.Append(CultureInfo.InvariantCulture, $"{heading} – nauhoitus {startedAt:d.M.yyyy} klo {startedAt:HH:mm}, kesto {(int)Math.Round(duration.TotalMinutes)} min\r\n");
        if (Participants(participants) is { } names)
            text.Append($"Osallistujat: {names}\r\n");
        text.Append("\r\n");
        text.Append(FormatLines(utterances));
        return text.ToString();
    }

    /// <summary>
    /// The speaker lines "[hh:mm:ss] Puhuja: teksti" of the utterances, each ending in CRLF; the part of <see cref="Format"/> below the heading.
    /// A line whose speaker is doubtful (see <see cref="UncertainSpeakers.IsDoubtful"/>) ends in <see cref="UncertainSpeakers.Mark"/>
    /// for the transcript view; <see cref="UncertainWords.Clean"/> removes it before the text is saved or copied.
    /// A mark character already in an utterance's text is dropped, so that the mark only ever comes from the confidence.
    /// </summary>
    public static string FormatLines(IReadOnlyList<Utterance> utterances)
    {
        var text = new StringBuilder();
        foreach (var u in utterances)
            text.Append(CultureInfo.InvariantCulture, $"[{u.Start:hh\\:mm\\:ss}] {u.Speaker}: {u.Text.Replace(UncertainSpeakers.Mark.ToString(), "")}{(UncertainSpeakers.IsDoubtful(u.Confidence) ? UncertainSpeakers.Mark : "")}\r\n");
        return text.ToString();
    }

    /// <summary>
    /// The heading of a finished transcript: everything before its first speaker line (title line, participants and
    /// the blank line), so that a rebuilt transcript keeps the heading it had.
    /// </summary>
    /// <example>
    /// <code>
    /// Header("Kaikukirjuri – nauhoitus 1.12.2026 klo 10:00, kesto 5 min\r\n\r\n[00:00:05] Minä: Terve\r\n") // the first line and the blank line
    /// </code>
    /// </example>
    public static string Header(string transcript) =>
        SpeakerLine().Match(transcript) is { Success: true } first ? transcript[..first.Index] : transcript;

    /// <summary>The speaker label of the microphone track: "Huone" in a room meeting, otherwise "Minä".</summary>
    public static string MicrophoneLabel(MeetingMode mode) => mode == MeetingMode.Room ? Room : Me;

    /// <summary>The speaker names in a finished text in order of appearance ("Minä", "Puhuja 1" …).</summary>
    public static List<string> Speakers(string transcript) =>
        [.. SpeakerLine().Matches(transcript).Select(m => m.Groups["speaker"].Value).Distinct()];

    /// <summary>
    /// Replaces the speaker names on the lines of a finished text according to the given map ("Puhuja 1" → "Matti").
    /// Only the "[hh:mm:ss] Nimi:" at the start of a line is changed, not the content of the speech.
    /// </summary>
    /// <exception cref="ArgumentException">A new name would break the line format, see <see cref="IsSpeakerName"/>.</exception>
    public static string RenameSpeakers(string transcript, IReadOnlyDictionary<string, string> names)
    {
        foreach (var name in names.Values.Where(name => !string.IsNullOrWhiteSpace(name)))
            ValidateSpeakerName(name);
        return SpeakerLine().Replace(transcript, m =>
            names.TryGetValue(m.Groups["speaker"].Value, out var name) && !string.IsNullOrWhiteSpace(name)
                ? $"{m.Groups["time"].Value}{name.Trim()}:"
                : m.Value);
    }

    /// <summary>Whether the text can stand as the name in "[hh:mm:ss] Nimi: teksti": not blank, and no colon or line break.</summary>
    public static bool IsSpeakerName(string name) => !string.IsNullOrWhiteSpace(name) && name.IndexOfAny([':', '\r', '\n']) < 0;

    /// <summary>
    /// Moves one speaker line of a transcript to another speaker: only the "Nimi:" of the line changes, not its time or
    /// text. The line's doubtful-speaker mark is dropped, because the user has now decided who spoke. Lines are
    /// counted from 0 over the whole text, heading included, as the transcript view shows them. The text is returned
    /// unchanged when the index does not point at a speaker line.
    /// </summary>
    /// <example>
    /// <code>
    /// MoveLine("[00:00:05] Puhuja 1: Terve\r\n[00:00:09] Puhuja 2: Moi\r\n", 1, "Puhuja 1") // "[00:00:05] Puhuja 1: Terve\r\n[00:00:09] Puhuja 1: Moi\r\n"
    /// </code>
    /// </example>
    /// <exception cref="ArgumentException"><paramref name="speaker"/> is blank or contains a colon or a line break, which would break the line format.</exception>
    public static string MoveLine(string transcript, int lineIndex, string speaker)
    {
        ValidateSpeakerName(speaker);
        var lines = transcript.Split("\r\n");
        if (lineIndex < 0 || lineIndex >= lines.Length || SpeakerLine().Match(lines[lineIndex]) is not { Success: true } match)
            return transcript;
        lines[lineIndex] = $"{match.Groups["time"].Value}{speaker.Trim()}:{lines[lineIndex][match.Length..].Replace(UncertainSpeakers.Mark.ToString(), "")}";
        return string.Join("\r\n", lines);
    }

    /// <summary>
    /// Moves only the selected part of one speaker line to another speaker. The line is split into up to three lines:
    /// the text before the selection stays with the original speaker, the selection goes to <paramref name="speaker"/>,
    /// and the text after it goes back to the original speaker. A selection that starts or ends inside a word covers
    /// that whole word, and a selection that reaches into the "[hh:mm:ss] Nimi:" label is cut to the text. The
    /// original speaker's parts keep the line's time and its doubtful-speaker mark; the moved part loses the mark.
    /// A selection that is empty, has no word, or covers every word of the line moves the whole line like <see cref="MoveLine"/>.
    /// Each new line starts at the time of its first word when <paramref name="wordTracks"/> holds the words of the
    /// line in order (the cached Whisper words of the track the line came from); otherwise the moved part and the
    /// part after it get the time of the original line.
    /// </summary>
    /// <param name="selectionStart">Offset of the selection in the line as the transcript view shows it, that is the line without uncertainty marks, label included.</param>
    /// <param name="selectionLength">Length of the selection in the same text.</param>
    /// <param name="wordTracks">The timed words of each track, see <see cref="WordTracks"/>; null when no cache is available.</param>
    /// <example>
    /// <code>
    /// MoveSelection("[00:00:05] Puhuja 1: Terve kaikille tänne\r\n", 0, 27, 8, "Puhuja 2")
    /// // "[00:00:05] Puhuja 1: Terve\r\n[00:00:05] Puhuja 2: kaikille\r\n[00:00:05] Puhuja 1: tänne\r\n"
    /// </code>
    /// </example>
    /// <exception cref="ArgumentException"><paramref name="speaker"/> is blank or contains a colon or a line break.</exception>
    public static string MoveSelection(string transcript, int lineIndex, int selectionStart, int selectionLength, string speaker, IReadOnlyList<IReadOnlyList<TimedWord>>? wordTracks = null)
    {
        ValidateSpeakerName(speaker);
        var lines = transcript.Split("\r\n");
        if (lineIndex < 0 || lineIndex >= lines.Length || SpeakerLine().Match(lines[lineIndex]) is not { Success: true } match)
            return transcript;
        var body = lines[lineIndex][match.Length..].Replace(UncertainSpeakers.Mark.ToString(), "");
        var tokens = Tokenize(body);
        var selected = SelectedTokens(tokens, selectionStart - match.Length, selectionLength);
        if (selected.Count == 0 || selected.Count == tokens.Count)
            return MoveLine(transcript, lineIndex, speaker);

        var (first, last) = (selected[0], selected[^1]);
        var starts = WordStarts([.. tokens.Select(t => UncertainWords.Clean(body[t.Start..t.End]))], LineStart(lines[lineIndex]), wordTracks);
        var time = match.Groups["time"].Value;
        var original = match.Groups["speaker"].Value;
        var doubt = UncertainSpeakers.IsMarked(lines[lineIndex]) ? UncertainSpeakers.Mark.ToString() : "";
        string Stamp(int token) => starts is null ? time : FormattableString.Invariant($"[{starts[token]:hh\\:mm\\:ss}] ");

        var parts = new List<string>();
        if (first > 0)
            parts.Add($"{time}{original}: {TokenText(body, tokens, 0, first - 1)}{doubt}");
        parts.Add($"{Stamp(first)}{speaker.Trim()}: {TokenText(body, tokens, first, last)}");
        if (last < tokens.Count - 1)
            parts.Add($"{Stamp(last + 1)}{original}: {TokenText(body, tokens, last + 1, tokens.Count - 1)}{doubt}");
        lines[lineIndex] = string.Join("\r\n", parts);
        return string.Join("\r\n", lines);
    }

    /// <summary>
    /// The timed words of each track of a cached transcription (microphone first, then speakers), in the form that
    /// <see cref="MoveSelection"/> matches the words of a line against. A segment cached without word timings adds no words.
    /// </summary>
    public static List<IReadOnlyList<TimedWord>> WordTracks(CachedTranscription cached) =>
        [.. new[] { cached.Microphone, cached.Speakers }.Select(track => (IReadOnlyList<TimedWord>)[.. track.SelectMany(u => u.Words ?? [])])];

    /// <summary>
    /// The name for a new speaker: "Puhuja" with the smallest number that none of <paramref name="speakers"/> uses.
    /// </summary>
    /// <example>
    /// <code>
    /// NextSpeaker(["Minä", "Puhuja 1", "Puhuja 3"]) // "Puhuja 2"
    /// </code>
    /// </example>
    public static string NextSpeaker(IEnumerable<string> speakers)
    {
        var taken = speakers.ToHashSet();
        var number = 1;
        while (taken.Contains($"{RemoteSpeaker} {number}"))
            number++;
        return $"{RemoteSpeaker} {number}";
    }

    /// <summary>
    /// The length of the "[hh:mm:ss] Nimi:" start of a speaker line, so that a view can style the speaker apart from
    /// the text; 0 for a line that is not a speaker line.
    /// </summary>
    /// <example>
    /// <code>
    /// LabelLength("[00:00:05] Puhuja 1: Terve") // 20, the length of "[00:00:05] Puhuja 1:"
    /// </code>
    /// </example>
    public static int LabelLength(string line) => SpeakerLine().Match(line) is { Success: true } match ? match.Length : 0;

    /// <summary>The speaker name of a speaker line; null for a line that is not one.</summary>
    /// <example>
    /// <code>
    /// SpeakerOf("[00:00:05] Puhuja 1: Terve") // "Puhuja 1"
    /// </code>
    /// </example>
    public static string? SpeakerOf(string line) => SpeakerLine().Match(line) is { Success: true } match ? match.Groups["speaker"].Value : null;

    /// <summary>
    /// The start time of an utterance line in the recording, from the timestamp at the start of the line; another line (title, empty) gives null.
    /// </summary>
    /// <example>
    /// <code>
    /// LineStart("[01:02:03] Minä: Terve") // 01:02:03
    /// </code>
    /// </example>
    public static TimeSpan? LineStart(string line)
    {
        var match = SpeakerLine().Match(line);
        return match.Success && TimeSpan.TryParseExact(match.Groups["time"].Value.Trim('[', ']', ' '), @"hh\:mm\:ss", CultureInfo.InvariantCulture, out var start)
            ? start
            : null;
    }

    /// <summary>
    /// Start time and speaker name of every speaker line of a finished transcript, in file order.
    /// </summary>
    /// <example>
    /// <code>
    /// SpeakerLines("[00:00:05] Minä: Terve") // [(00:00:05, "Minä")]
    /// </code>
    /// </example>
    internal static List<(TimeSpan Start, string Speaker)> SpeakerLines(string transcript)
    {
        var lines = new List<(TimeSpan, string)>();
        foreach (Match match in SpeakerLine().Matches(transcript))
            if (LineStart(match.Value) is { } start)
                lines.Add((start, match.Groups["speaker"].Value));
        return lines;
    }

    /// <summary>
    /// Tidies a comma-separated participant list into the form "Matti, Liisa"; an empty list gives null.
    /// </summary>
    /// <example>
    /// <code>
    /// Participants(" Matti ,, Liisa ") // "Matti, Liisa"
    /// </code>
    /// </example>
    public static string? Participants(string? participants)
    {
        var names = (participants ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return names.Length == 0 ? null : string.Join(", ", names);
    }

    [GeneratedRegex(@"^(?<time>\[\d\d:\d\d:\d\d\] )(?<speaker>[^:\r\n]+):", RegexOptions.Multiline)]
    private static partial Regex SpeakerLine();

    [GeneratedRegex(@"\S+")]
    private static partial Regex NonWhitespace();

    [GeneratedRegex(@".+?(?:[.!?…]+|$)", RegexOptions.Singleline)]
    private static partial Regex Sentence();

    [GeneratedRegex(@".+?(?:[.!?,…]+|$)", RegexOptions.Singleline)]
    private static partial Regex Clause();

    /// <summary>Refuses a speaker name that would break the "[hh:mm:ss] Nimi: teksti" line format.</summary>
    private static void ValidateSpeakerName(string speaker)
    {
        if (!IsSpeakerName(speaker))
            throw new ArgumentException("The speaker name must not be blank or contain a colon or a line break.", nameof(speaker));
    }

    /// <summary>The whitespace-separated words of a line body, with their offsets in the body and in the body without uncertainty marks.</summary>
    private static List<Token> Tokenize(string body) =>
        [.. NonWhitespace().Matches(body).Select(m => new Token(m.Index, m.Index + m.Length, CleanOffset(body, m.Index), CleanOffset(body, m.Index + m.Length)))];

    private static int CleanOffset(string body, int index) => index - body.Take(index).Count(c => c is UncertainWords.Start or UncertainWords.End);

    /// <summary>
    /// The indexes of the words that the selection touches, so that a selection edge inside a word takes the whole word.
    /// <paramref name="from"/> is an offset in the body without uncertainty marks and may be negative (a selection that reaches into the label).
    /// </summary>
    private static List<int> SelectedTokens(List<Token> tokens, int from, int length) =>
        length <= 0 ? [] : [.. Enumerable.Range(0, tokens.Count).Where(i => tokens[i].CleanStart < from + length && tokens[i].CleanEnd > from)];

    /// <summary>The text from the first to the last of the given words, with the original spacing and uncertainty marks.</summary>
    private static string TokenText(string body, List<Token> tokens, int first, int last) => body[tokens[first].Start..tokens[last].End];

    /// <summary>
    /// The start time of each of <paramref name="words"/> (marks removed) when they are found one after another in one
    /// of the tracks, with the first word starting near the time of the line; null when they are not found or there
    /// are no timings. Only the first word has to be near the line, so the words at the end of a long line may be
    /// much later. When the run occurs several times near the line, the one closest to the line time is taken.
    /// A start is never earlier than the line itself.
    /// </summary>
    // shortcut: the words must follow each other unbroken and the first must start within WordStartTolerance of the line
    // time; a line merged over a dropped hallucination or echo, or one that CollapseRepeats shortened, gets the line's time instead.
    private static List<TimeSpan>? WordStarts(IReadOnlyList<string> words, TimeSpan? lineStart, IReadOnlyList<IReadOnlyList<TimedWord>>? tracks)
    {
        if (lineStart is not { } at || tracks is null)
            return null;
        TimeSpan Distance(TimedWord word) => (word.Start - at).Duration();
        (IReadOnlyList<TimedWord> Track, int Index)? best = null;
        foreach (var track in tracks)
            for (var i = 0; i + words.Count <= track.Count && track[i].Start <= at + WordStartTolerance; i++)
                if (Distance(track[i]) <= WordStartTolerance
                    && (best is null || Distance(track[i]) < Distance(best.Value.Track[best.Value.Index]))
                    && Enumerable.Range(0, words.Count).All(k => UncertainWords.Clean(track[i + k].Text) == words[k]))
                    best = (track, i);
        return best is { } found ? [.. found.Track.Skip(found.Index).Take(words.Count).Select(w => w.Start > at ? w.Start : at)] : null;
    }

    private readonly record struct Token(int Start, int End, int CleanStart, int CleanEnd);

    private static SpeakerSpan ClosestSpan(Utterance u, IReadOnlyList<SpeakerSpan> spans)
    {
        var best = spans.MaxBy(s => Overlap(u, s));
        return Overlap(u, best) > TimeSpan.Zero ? best : spans.MinBy(s => (Midpoint(s.Start, s.End) - Midpoint(u.Start, u.End)).Duration());
    }

    private static TimeSpan Overlap(Utterance u, SpeakerSpan s) => Overlap(u.Start, u.End, s.Start, s.End);
    private static TimeSpan Overlap(Utterance a, Utterance b) => Overlap(a.Start, a.End, b.Start, b.End);

    private static TimeSpan Overlap(TimeSpan aStart, TimeSpan aEnd, TimeSpan bStart, TimeSpan bEnd)
    {
        var overlap = (aEnd < bEnd ? aEnd : bEnd) - (aStart > bStart ? aStart : bStart);
        return overlap > TimeSpan.Zero ? overlap : TimeSpan.Zero;
    }

    private static TimeSpan Midpoint(TimeSpan start, TimeSpan end) => start + (end - start) / 2;

    /// <summary>
    /// The share of the words of the microphone segment that also occur in the comparison text (0–1).
    /// </summary>
    private static double WordSimilarity(string[] micWords, string[] otherWords)
    {
        if (micWords.Length == 0) return 0;
        var other = otherWords.ToHashSet();
        return (double)micWords.Count(other.Contains) / micWords.Length;
    }

    private static string[] Words(string text) =>
        NonWordCharacters().Replace(text.ToLowerInvariant(), " ").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    [GeneratedRegex("[^a-zåäö0-9 ]+")]
    private static partial Regex NonWordCharacters();

    private const double EchoThreshold = 0.8;
    private const int MinEchoWords = 3;
    private const int MinRepeats = 4;
    private const int MinRepeatWords = 2;
    private static readonly TimeSpan WordStartTolerance = TimeSpan.FromSeconds(2);
    private const string SubtitleCredit = "Tekstitys:";
    private static readonly char[] ClauseEnds = ['.', '!', '?', ',', '…', ' '];

    /// <summary>Closing texts that Whisper has learned from Finnish subtitles, normalized (lowercase, no punctuation).</summary>
    private static readonly HashSet<string> HallucinatedPhrases =
        ["kiitos kun katsoit", "kiitos kun katsoitte", "kiitos katsomisesta", "suomenkieliset tekstit", "tilaa kanava"];
}
