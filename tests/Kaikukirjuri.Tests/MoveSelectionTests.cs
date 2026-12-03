using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class MoveSelectionTests
{
    [Fact]
    public void A_selection_in_the_middle_splits_the_line_in_three()
    {
        var moved = MoveText(Line, "kaikille", "Puhuja 2");

        Assert.Equal(Heading + "[00:00:05] Puhuja 1: Terve\r\n[00:00:05] Puhuja 2: kaikille\r\n[00:00:05] Puhuja 1: tänne tulleet\r\n", moved);
    }

    [Fact]
    public void A_selection_at_the_start_splits_the_line_in_two()
    {
        var moved = MoveText(Line, "Terve kaikille", "Puhuja 2");

        Assert.Equal(Heading + "[00:00:05] Puhuja 2: Terve kaikille\r\n[00:00:05] Puhuja 1: tänne tulleet\r\n", moved);
    }

    [Fact]
    public void A_selection_at_the_end_splits_the_line_in_two()
    {
        var moved = MoveText(Line, "tänne tulleet", "Puhuja 2");

        Assert.Equal(Heading + "[00:00:05] Puhuja 1: Terve kaikille\r\n[00:00:05] Puhuja 2: tänne tulleet\r\n", moved);
    }

    [Fact]
    public void Selecting_the_whole_text_moves_the_whole_line_like_MoveLine()
    {
        var moved = MoveText(Line, "Terve kaikille tänne tulleet", "Puhuja 2");

        Assert.Equal(TranscriptBuilder.MoveLine(Transcript(Line), 2, "Puhuja 2"), moved);
    }

    [Fact]
    public void Selecting_the_label_and_the_text_moves_the_whole_line()
    {
        var moved = TranscriptBuilder.MoveSelection(Transcript(Line), 2, 0, Line.Length, "Puhuja 2");

        Assert.Equal(TranscriptBuilder.MoveLine(Transcript(Line), 2, "Puhuja 2"), moved);
    }

    [Fact]
    public void A_selection_that_reaches_into_the_label_is_cut_to_the_text()
    {
        var end = Line.IndexOf("Terve", StringComparison.Ordinal) + "Terve".Length;

        var moved = TranscriptBuilder.MoveSelection(Transcript(Line), 2, 3, end - 3, "Puhuja 2");

        Assert.Equal(Heading + "[00:00:05] Puhuja 2: Terve\r\n[00:00:05] Puhuja 1: kaikille tänne tulleet\r\n", moved);
    }

    [Theory]
    [InlineData("aikil", "kaikille")]
    [InlineData("ve kai", "Terve kaikille")]
    [InlineData("le tänn", "kaikille tänne")]
    public void A_selection_edge_inside_a_word_covers_the_whole_word(string selected, string movedWords)
    {
        var moved = MoveText(Line, selected, "Puhuja 2");

        Assert.Contains($"[00:00:05] Puhuja 2: {movedWords}\r\n", moved);
        Assert.Contains("Puhuja 1: ", moved);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void An_empty_selection_moves_the_whole_line(int length)
    {
        var moved = TranscriptBuilder.MoveSelection(Transcript(Line), 2, 30, length, "Puhuja 2");

        Assert.Equal(TranscriptBuilder.MoveLine(Transcript(Line), 2, "Puhuja 2"), moved);
    }

    [Fact]
    public void A_selection_of_only_spaces_moves_the_whole_line()
    {
        var space = Line.IndexOf(' ', Line.IndexOf("Terve", StringComparison.Ordinal));

        var moved = TranscriptBuilder.MoveSelection(Transcript(Line), 2, space, 1, "Puhuja 2");

        Assert.Equal(TranscriptBuilder.MoveLine(Transcript(Line), 2, "Puhuja 2"), moved);
    }

    [Fact]
    public void Lines_without_word_timings_all_keep_the_time_of_the_original_line()
    {
        var moved = MoveText(Line, "kaikille", "Puhuja 2", wordTracks: null);

        Assert.Equal(3, Lines(moved).Count(l => l.StartsWith("[00:00:05] ")));
    }

    [Fact]
    public void With_word_timings_each_new_line_starts_at_its_first_word()
    {
        var moved = MoveText(Line, "kaikille", "Puhuja 2", Tracks(Words("Terve", 5.2, "kaikille", 6.4, "tänne", 8.1, "tulleet", 9.0)));

        Assert.Equal(Heading + "[00:00:05] Puhuja 1: Terve\r\n[00:00:06] Puhuja 2: kaikille\r\n[00:00:08] Puhuja 1: tänne tulleet\r\n", moved);
    }

    [Fact]
    public void With_word_timings_a_selection_at_the_end_gets_the_time_of_its_first_word()
    {
        var moved = MoveText(Line, "tänne tulleet", "Puhuja 2", Tracks(Words("Terve", 5.2, "kaikille", 6.4, "tänne", 8.1, "tulleet", 9.0)));

        Assert.Equal(Heading + "[00:00:05] Puhuja 1: Terve kaikille\r\n[00:00:08] Puhuja 2: tänne tulleet\r\n", moved);
    }

    [Fact]
    public void A_word_that_starts_before_the_line_does_not_put_a_new_line_before_it()
    {
        var moved = MoveText(Line, "Terve", "Puhuja 2", Tracks(Words("Terve", 4.6, "kaikille", 6.4, "tänne", 8.1, "tulleet", 9.0)));

        Assert.Equal(Heading + "[00:00:05] Puhuja 2: Terve\r\n[00:00:06] Puhuja 1: kaikille tänne tulleet\r\n", moved);
    }

    [Fact]
    public void The_words_are_found_in_whichever_track_they_belong_to()
    {
        var other = Words("Terve", 5.0, "kaikki", 6.0);
        var own = Words("Terve", 5.2, "kaikille", 6.4, "tänne", 8.1, "tulleet", 9.0);

        var moved = MoveText(Line, "tänne", "Puhuja 2", Tracks(other, own));

        Assert.Contains("[00:00:08] Puhuja 2: tänne\r\n", moved);
    }

    [Fact]
    public void Words_that_do_not_match_the_line_leave_all_lines_at_the_time_of_the_original_line()
    {
        var moved = MoveText(Line, "kaikille", "Puhuja 2", Tracks(Words("Terve", 5.2, "kaikki", 6.4, "tänne", 8.1, "tulleet", 9.0)));

        Assert.Equal(3, Lines(moved).Count(l => l.StartsWith("[00:00:05] ")));
    }

    [Fact]
    public void Words_far_from_the_time_of_the_line_are_not_taken_for_its_words()
    {
        var moved = MoveText(Line, "kaikille", "Puhuja 2", Tracks(Words("Terve", 65.2, "kaikille", 66.4, "tänne", 68.1, "tulleet", 69.0)));

        Assert.Equal(3, Lines(moved).Count(l => l.StartsWith("[00:00:05] ")));
    }

    [Fact]
    public void Uncertainty_marks_stay_in_the_parts_and_do_not_disturb_the_selection_or_the_word_match()
    {
        var marked = $"[00:00:05] Puhuja 1: Terve {UncertainWords.Start}Matti{UncertainWords.End}, kuuluuko {UncertainWords.Start}hyvin{UncertainWords.End}?";
        var shown = UncertainWords.Clean(marked);
        var start = shown.IndexOf("kuuluuko", StringComparison.Ordinal);

        var moved = TranscriptBuilder.MoveSelection(Heading + marked + "\r\n", 2, start, "kuuluuko".Length, "Puhuja 2",
            Tracks(Words("Terve", 5.1, "Matti,", 5.6, "kuuluuko", 6.8, "hyvin?", 7.5)));

        Assert.Equal(
            $"{Heading}[00:00:05] Puhuja 1: Terve {UncertainWords.Start}Matti{UncertainWords.End},\r\n[00:00:06] Puhuja 2: kuuluuko\r\n[00:00:07] Puhuja 1: {UncertainWords.Start}hyvin{UncertainWords.End}?\r\n",
            moved);
    }

    [Fact]
    public void In_a_long_line_a_selection_near_the_end_gets_the_time_of_its_first_word()
    {
        var words = Enumerable.Range(0, 30).Select(i => $"sana{i}").ToList();
        var line = $"[00:00:05] Puhuja 1: {string.Join(' ', words)}";
        var cached = Words([.. words.SelectMany((w, i) => new object[] { w, 5.2 + i * 0.9 })]);

        var moved = MoveText(line, "sana27 sana28", "Puhuja 2", Tracks(cached));

        Assert.Equal(
            $"{Heading}[00:00:05] Puhuja 1: {string.Join(' ', words.Take(27))}\r\n[00:00:29] Puhuja 2: sana27 sana28\r\n[00:00:31] Puhuja 1: sana29\r\n",
            moved);
    }

    [Fact]
    public void When_the_words_occur_twice_near_the_line_the_one_closest_to_the_line_time_is_used()
    {
        var earlier = Words("Joo", 3.5, "kyllä", 4.0, "sitten", 4.5);
        var closer = Words("Joo", 5.1, "kyllä", 5.6, "sitten", 6.6);

        var moved = MoveText("[00:00:05] Puhuja 1: Joo kyllä sitten", "sitten", "Puhuja 2", Tracks(earlier, closer));

        Assert.Contains("[00:00:06] Puhuja 2: sitten\r\n", moved);
    }

    [Fact]
    public void Cached_words_that_carry_uncertainty_marks_match_the_line_words()
    {
        var marked = $"[00:00:05] Puhuja 1: Terve {UncertainWords.Start}Matti{UncertainWords.End} kuuluuko";
        var cached = Words("Terve", 5.1, $"{UncertainWords.Start}Matti{UncertainWords.End}", 5.6, "kuuluuko", 6.8);
        var start = UncertainWords.Clean(marked).IndexOf("kuuluuko", StringComparison.Ordinal);

        var moved = TranscriptBuilder.MoveSelection(Heading + marked + "\r\n", 2, start, "kuuluuko".Length, "Puhuja 2", Tracks(cached));

        Assert.Contains("[00:00:06] Puhuja 2: kuuluuko\r\n", moved);
    }

    [Fact]
    public void The_doubtful_mark_stays_with_the_original_speaker_and_the_moved_part_loses_it()
    {
        var text = $"{Heading}[00:00:05] Puhuja 1: Terve kaikille tänne{UncertainSpeakers.Mark}\r\n";
        var start = Line.IndexOf("kaikille", StringComparison.Ordinal);

        var moved = TranscriptBuilder.MoveSelection(text, 2, start, "kaikille".Length, "Puhuja 2");

        Assert.Equal($"{Heading}[00:00:05] Puhuja 1: Terve{UncertainSpeakers.Mark}\r\n[00:00:05] Puhuja 2: kaikille\r\n[00:00:05] Puhuja 1: tänne{UncertainSpeakers.Mark}\r\n", moved);
    }

    [Fact]
    public void A_Minä_line_splits_like_any_other_and_keeps_its_name_for_the_remaining_parts()
    {
        var line = "[00:00:09] Minä: Moi kaikille tänne";
        var moved = MoveText(line, "kaikille", "Puhuja 1");

        Assert.Equal(Heading + "[00:00:09] Minä: Moi\r\n[00:00:09] Puhuja 1: kaikille\r\n[00:00:09] Minä: tänne\r\n", moved);
    }

    [Fact]
    public void A_selection_on_a_Minä_line_can_move_to_a_new_name_with_surrounding_spaces_trimmed()
    {
        var moved = MoveText("[00:00:09] Minä: Moi kaikille", "kaikille", "  Matti Meikäläinen ");

        Assert.Equal(Heading + "[00:00:09] Minä: Moi\r\n[00:00:09] Matti Meikäläinen: kaikille\r\n", moved);
    }

    [Fact]
    public void The_neighbouring_lines_are_left_as_they_are_and_not_merged_with_the_moved_part()
    {
        var text = $"{Heading}[00:00:01] Puhuja 2: Ensin\r\n{Line}\r\n[00:00:20] Puhuja 2: Sitten\r\n";

        var moved = TranscriptBuilder.MoveSelection(text, 3, Line.IndexOf("kaikille", StringComparison.Ordinal), "kaikille".Length, "Puhuja 2");

        Assert.Equal(
            $"{Heading}[00:00:01] Puhuja 2: Ensin\r\n[00:00:05] Puhuja 1: Terve\r\n[00:00:05] Puhuja 2: kaikille\r\n[00:00:05] Puhuja 1: tänne tulleet\r\n[00:00:20] Puhuja 2: Sitten\r\n",
            moved);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(99)]
    public void An_index_that_is_not_a_speaker_line_leaves_the_text_unchanged(int lineIndex) =>
        Assert.Equal(Transcript(Line), TranscriptBuilder.MoveSelection(Transcript(Line), lineIndex, 25, 3, "Puhuja 2"));

    [Theory]
    [InlineData("")]
    [InlineData("Puhuja: 3")]
    [InlineData("Puhuja\r\n3")]
    public void A_speaker_name_that_would_break_the_line_format_is_refused(string speaker) =>
        Assert.Throws<ArgumentException>(() => TranscriptBuilder.MoveSelection(Transcript(Line), 2, 27, 8, speaker));

    [Fact]
    public void The_moved_text_is_found_again_when_the_transcript_is_read()
    {
        var moved = MoveText(Line, "kaikille", "Puhuja 2");

        Assert.Equal(["Puhuja 1", "Puhuja 2"], TranscriptBuilder.Speakers(moved));
        Assert.Equal(3, TranscriptBuilder.SpeakerLines(moved).Count);
    }

    [Fact]
    public void The_word_tracks_of_a_cache_hold_the_words_of_the_microphone_and_the_speakers_separately()
    {
        var words = Words("Moi", 1.0).ToList();
        var cached = new CachedTranscription(MeetingMode.Remote,
            [new Utterance(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "Minä", "Moi", words)],
            [new Utterance(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Muut", "Ei sanoja", null)]);

        var tracks = TranscriptBuilder.WordTracks(cached);

        Assert.Equal(2, tracks.Count);
        Assert.Equal(words, tracks[0]);
        Assert.Empty(tracks[1]);
    }

    private static string MoveText(string line, string selected, string speaker, IReadOnlyList<IReadOnlyList<TimedWord>>? wordTracks = null)
    {
        var start = line.IndexOf(selected, StringComparison.Ordinal);
        Assert.True(start >= 0, "the selected text must be in the line");
        return TranscriptBuilder.MoveSelection(Transcript(line), 2, start, selected.Length, speaker, wordTracks);
    }

    private static string Transcript(string line) => Heading + line + "\r\n";

    private static string[] Lines(string transcript) => transcript.TrimEnd('\r', '\n').Split("\r\n");

    private static List<TimedWord> Words(params object[] wordsAndSeconds)
    {
        var words = new List<TimedWord>();
        for (var i = 0; i < wordsAndSeconds.Length; i += 2)
        {
            var start = TimeSpan.FromSeconds((double)wordsAndSeconds[i + 1]);
            words.Add(new TimedWord(start, start + TimeSpan.FromMilliseconds(400), (string)wordsAndSeconds[i]));
        }
        return words;
    }

    private static IReadOnlyList<IReadOnlyList<TimedWord>> Tracks(params List<TimedWord>[] tracks) => tracks;

    private const string Heading = "Kaikukirjuri – nauhoitus 1.12.2026 klo 10:00, kesto 5 min\r\n\r\n";
    private const string Line = "[00:00:05] Puhuja 1: Terve kaikille tänne tulleet";
}
