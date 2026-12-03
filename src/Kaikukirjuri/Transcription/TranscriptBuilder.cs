using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Yhdistää mikrofoni- ja kaiutinraitojen litteroinnit yhdeksi puhujittain merkityksi tekstiksi.
/// Puhdasta logiikkaa ilman ääni- tai mallikirjastoja.
/// </summary>
public static partial class TranscriptBuilder
{
    public const string Me = "Minä";
    public const string Others = "Muut";

    /// <summary>Kaiutinraidan puhujien tunnisteen alku: "Puhuja 1", "Puhuja 2"…</summary>
    public const string RemoteSpeaker = "Puhuja";

    /// <summary>Neuvotteluhuoneen mikrofoniraidan puhujien tunnisteen alku ("Huone 1"…) ja nimi, jos puhujia ei eroteltu.</summary>
    public const string Room = "Huone";

    /// <summary>
    /// Poistaa puheenvuorot, jotka koostuvat pelkästään Whisperin tunnetuista keksityistä fraaseista
    /// ("Kiitos kun katsoit!", "Tekstitys: …"). Ne syntyvät hiljaisuuteen tai kohinaan, eivät puheesta.
    /// Tavallinen "Kiitos." säilyy.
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
    /// Supistaa toistosilmukat: kun sama vähintään kahden sanan lause tai lauseke toistuu peräkkäin vähintään
    /// neljästi, siitä jää yksi. Aito puheen toisto ("Ihan hyvä, ihan hyvä, ihan hyvä") jää yleensä kolmeen,
    /// Whisperin silmukka jatkuu pidempään. Ajetaan yhdistettyihin kappaleisiin, jolloin myös peräkkäiset saman
    /// puhujan pätkät tulevat käsitellyiksi.
    /// </summary>
    public static List<Utterance> CollapseRepeats(IReadOnlyList<Utterance> utterances) =>
        [.. utterances.Select(u => u with { Text = CollapseRepeats(u.Text), Words = null })];

    /// <summary>
    /// Supistaa yhden tekstin toistosilmukat; teksti ilman toistoja palautetaan sellaisenaan.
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
    /// Pudottaa mikrofonipätkät, jotka ovat kaiuttimista kuuluneen puheen kaikua: ajallisesti päällekkäinen
    /// kaiutinpätkä, jonka sanoista riittävän suuri osuus on samoja. Lyhyt vastaus ("Joo.") pudotetaan vain,
    /// jos teksti on täsmälleen sama, jotta oikeat lyhyet repliikit eivät katoa toisen pidemmän lauseen sisään.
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
    /// Järjestää molempien raitojen puheenvuorot alkuajan mukaan ja yhdistää peräkkäiset saman puhujan vuorot kappaleiksi.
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
    /// Muotoilee tekstitiedoston sisällön: otsikkorivi, valinnainen osallistujarivi, tyhjä rivi ja rivit
    /// "[hh:mm:ss] Puhuja: teksti" CRLF-rivinvaihdoin. Otsikko korvaa otsikkorivin alun "Kaikukirjuri".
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

    /// <summary>Puhujanimet valmiista tekstistä esiintymisjärjestyksessä ("Minä", "Puhuja 1" …).</summary>
    public static List<string> Speakers(string transcript) =>
        [.. SpeakerLine().Matches(transcript).Select(m => m.Groups["speaker"].Value).Distinct()];

    /// <summary>
    /// Korvaa puhujanimet valmiin tekstin riveillä annetun kartan mukaan ("Puhuja 1" → "Matti").
    /// Vain rivin alun "[hh:mm:ss] Nimi:" muutetaan, ei puheen sisältöä.
    /// </summary>
    public static string RenameSpeakers(string transcript, IReadOnlyDictionary<string, string> names) =>
        SpeakerLine().Replace(transcript, m =>
            names.TryGetValue(m.Groups["speaker"].Value, out var name) && !string.IsNullOrWhiteSpace(name)
                ? $"{m.Groups["time"].Value}{name.Trim()}:"
                : m.Value);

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
        if (string.IsNullOrWhiteSpace(speaker) || speaker.IndexOfAny([':', '\r', '\n']) >= 0)
            throw new ArgumentException("The speaker name must not be blank or contain a colon or a line break.", nameof(speaker));
        var lines = transcript.Split("\r\n");
        if (lineIndex < 0 || lineIndex >= lines.Length || SpeakerLine().Match(lines[lineIndex]) is not { Success: true } match)
            return transcript;
        lines[lineIndex] = $"{match.Groups["time"].Value}{speaker.Trim()}:{lines[lineIndex][match.Length..].Replace(UncertainSpeakers.Mark.ToString(), "")}";
        return string.Join("\r\n", lines);
    }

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
    /// Puheenvuororivin alkuaika äänitteessä rivin alun aikaleimasta; muu rivi (otsikko, tyhjä) antaa null.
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
    /// Siistii pilkuilla erotellun osallistujalistan muotoon "Matti, Liisa"; tyhjä lista antaa null.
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

    [GeneratedRegex(@".+?(?:[.!?…]+|$)", RegexOptions.Singleline)]
    private static partial Regex Sentence();

    [GeneratedRegex(@".+?(?:[.!?,…]+|$)", RegexOptions.Singleline)]
    private static partial Regex Clause();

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
    /// Osuus mikrofonipätkän sanoista, jotka esiintyvät myös vertailutekstissä (0–1).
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
    private const string SubtitleCredit = "Tekstitys:";
    private static readonly char[] ClauseEnds = ['.', '!', '?', ',', '…', ' '];

    /// <summary>Whisperin suomenkielisistä tekstityksistä oppimat lopputekstit, normalisoituina (pienet kirjaimet, ei välimerkkejä).</summary>
    private static readonly HashSet<string> HallucinatedPhrases =
        ["kiitos kun katsoit", "kiitos kun katsoitte", "kiitos katsomisesta", "suomenkieliset tekstit", "tilaa kanava"];
}
