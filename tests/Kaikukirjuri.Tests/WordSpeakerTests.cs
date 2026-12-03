using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class WordSpeakerTests
{
    [Fact]
    public void Segment_is_split_where_the_speaker_changes_and_each_part_has_its_own_times()
    {
        var segment = Timed("Minä", (0.0, 0.4, "Hei"), (0.5, 0.9, "Matti"), (1.0, 1.3, "joo"), (1.4, 1.8, "sanoi"));

        var result = TranscriptBuilder.AssignSpeakers([segment], [S(0, 0.95, 0), S(0.95, 2, 1)]);

        Assert.Equal(["Puhuja 1", "Puhuja 2"], result.Select(u => u.Speaker));
        Assert.Equal(["Hei Matti", "joo sanoi"], result.Select(u => u.Text));
        Assert.Equal([T(0.0), T(1.0)], result.Select(u => u.Start));
        Assert.Equal([T(0.9), T(1.8)], result.Select(u => u.End));
        Assert.All(result, u => Assert.Null(u.Words));
    }

    [Fact]
    public void Segment_with_one_speaker_keeps_its_text_and_times()
    {
        var segment = Timed("Minä", (0.2, 0.4, "Hei"), (0.5, 0.9, "Matti."));
        segment = segment with { Start = T(0.0), End = T(1.0) };

        var result = TranscriptBuilder.AssignSpeakers([segment], [S(0, 2, 2)]).Single();

        Assert.Equal("Puhuja 3", result.Speaker);
        Assert.Equal(("Hei Matti.", T(0.0), T(1.0)), (result.Text, result.Start, result.End));
    }

    [Fact]
    public void Word_takes_the_turn_with_the_largest_overlap()
    {
        var segment = Timed("Minä", (1.00, 1.30, "joo"));

        var result = TranscriptBuilder.AssignSpeakers([segment], [S(0, 1.28, 0), S(1.28, 3, 1)]);

        Assert.Equal("Puhuja 1", result.Single().Speaker);
    }

    [Fact]
    public void Word_in_a_gap_takes_the_nearest_turn_within_a_second()
    {
        var segment = Timed("Minä", (5.5, 5.8, "joo"));

        var result = TranscriptBuilder.AssignSpeakers([segment], [S(0, 1, 0), S(6.2, 8, 1)]);

        Assert.Equal("Puhuja 2", result.Single().Speaker);
    }

    [Fact]
    public void Word_far_from_every_turn_takes_the_previous_words_speaker()
    {
        var segment = Timed("Minä", (0.2, 0.6, "hei"), (3.0, 3.4, "joo"));

        var result = TranscriptBuilder.AssignSpeakers([segment], [S(0, 1, 0), S(1.2, 1.6, 1)]);

        Assert.Equal("Puhuja 1", result.Single().Speaker);
    }

    [Fact]
    public void First_word_far_from_every_turn_takes_the_nearest_turn()
    {
        var result = TranscriptBuilder.AssignSpeakers([Timed("Minä", (20.0, 20.4, "joo"))], [S(0, 1, 0), S(5, 6, 1)]);

        Assert.Equal("Puhuja 2", result.Single().Speaker);
    }

    [Fact]
    public void Previous_word_of_an_earlier_segment_counts_as_the_previous_word()
    {
        var first = Timed("Minä", (0.2, 0.6, "hei"));
        var second = Timed("Minä", (3.0, 3.4, "joo"));

        var result = TranscriptBuilder.AssignSpeakers([first, second], [S(0, 1, 0), S(1.2, 1.6, 1)]);

        Assert.Equal(["Puhuja 1", "Puhuja 1"], result.Select(u => u.Speaker));
    }

    [Fact]
    public void Short_run_between_two_runs_of_the_same_speaker_joins_them()
    {
        var segment = Seconds("a", "b", "c", "d", "e", "f", "g");

        var result = TranscriptBuilder.AssignSpeakers([segment], [S(0, 3, 0), S(3, 5, 1), S(5, 7, 0)]);

        var single = Assert.Single(result);
        Assert.Equal(("Puhuja 1", "a b c d e f g"), (single.Speaker, single.Text));
    }

    [Fact]
    public void Run_of_three_words_between_two_runs_of_the_same_speaker_stays()
    {
        var segment = Seconds("a", "b", "c", "d", "e", "f", "g", "h", "i");

        var result = TranscriptBuilder.AssignSpeakers([segment], [S(0, 3, 0), S(3, 6, 1), S(6, 9, 0)]);

        Assert.Equal(["Puhuja 1", "Puhuja 2", "Puhuja 1"], result.Select(u => u.Speaker));
    }

    [Fact]
    public void Run_at_the_start_of_a_track_is_not_smoothed()
    {
        var segment = Seconds("a", "b", "c", "d");

        var result = TranscriptBuilder.AssignSpeakers([segment], [S(0, 1, 1), S(1, 4, 0)]);

        Assert.Equal(["Puhuja 2", "Puhuja 1"], result.Select(u => u.Speaker));
    }

    [Fact]
    public void Segment_without_word_timings_gets_one_speaker_by_the_largest_overlap()
    {
        var result = TranscriptBuilder.AssignSpeakers([new Utterance(T(0), T(10), "Minä", "ei sanoja")], [S(0, 3, 0), S(3, 10, 1)]);

        Assert.Equal("Puhuja 2", result.Single().Speaker);
    }

    [Fact]
    public void Segment_without_word_timings_is_not_smoothed_away_between_word_segments()
    {
        var before = Seconds("a", "b", "c");
        var plain = new Utterance(T(3), T(4), "Minä", "pitkä lause ilman sanoja");
        var after = Timed("Minä", (4.0, 4.9, "d"), (5.0, 5.9, "e"), (6.0, 6.9, "f"));

        var result = TranscriptBuilder.AssignSpeakers([before, plain, after], [S(0, 3, 0), S(3, 4, 1), S(4, 7, 0)]);

        Assert.Equal(["Puhuja 1", "Puhuja 2", "Puhuja 1"], result.Select(u => u.Speaker));
    }

    [Fact]
    public void Without_turns_every_utterance_gets_the_fallback_and_is_not_split()
    {
        var result = TranscriptBuilder.AssignSpeakers([Seconds("a", "b")], []);

        var single = Assert.Single(result);
        Assert.Equal(("Muut", "a b"), (single.Speaker, single.Text));
    }

    [Fact]
    public void Smoothing_relabels_runs_of_at_most_two_and_never_a_locked_entry()
    {
        var shortRun = new[] { 0, 0, 1, 1, 0, 0 };
        var longRun = new[] { 0, 0, 1, 1, 1, 0, 0 };
        var locked = new[] { 0, 1, 0 };

        TranscriptBuilder.SmoothMicroTurns(shortRun, new bool[6]);
        TranscriptBuilder.SmoothMicroTurns(longRun, new bool[7]);
        TranscriptBuilder.SmoothMicroTurns(locked, [false, true, false]);

        Assert.Equal([0, 0, 0, 0, 0, 0], shortRun);
        Assert.Equal([0, 0, 1, 1, 1, 0, 0], longRun);
        Assert.Equal([0, 1, 0], locked);
    }

    [Fact]
    public void Merge_and_CollapseRepeats_never_join_text_across_a_speaker_change()
    {
        var clauses = Enumerable.Repeat(new[] { "Mennään", "vielä", "eteenpäin." }, 4).ToList();
        var words = clauses.SelectMany((clause, c) => clause.Select((text, i) => (c * 3.0 + i, c * 3.0 + i + 0.9, text))).ToArray();
        var segment = Timed("Minä", words);

        var theirs = TranscriptBuilder.AssignSpeakers([segment], [S(0, 3, 0), S(3, 6, 1), S(6, 9, 0), S(9, 12, 1)]);
        var merged = TranscriptBuilder.CollapseRepeats(TranscriptBuilder.Merge([], theirs));

        Assert.Equal(["Puhuja 1", "Puhuja 2", "Puhuja 1", "Puhuja 2"], merged.Select(u => u.Speaker));
        Assert.All(merged, u => Assert.Equal("Mennään vielä eteenpäin.", u.Text));
    }

    [Fact]
    public void Merge_still_joins_consecutive_parts_of_the_same_speaker()
    {
        var first = TranscriptBuilder.AssignSpeakers([Seconds("a", "b")], [S(0, 9, 0)]);
        var second = TranscriptBuilder.AssignSpeakers([Seconds("c", "d") with { Start = T(2), End = T(4) }], [S(0, 9, 0)]);

        var merged = TranscriptBuilder.Merge([], [.. first, .. second]);

        Assert.Equal("a b c d", Assert.Single(merged).Text);
    }

    [Fact]
    public void LabelTracks_splits_a_speaker_segment_at_the_turn_change()
    {
        var speakers = new[] { Timed("Muut", (10.0, 10.4, "Joo,"), (10.5, 10.9, "totta"), (11.5, 11.9, "Niinpä"), (12.0, 12.4, "kyllä")) };

        var (mine, theirs) = TranscriptionJob.LabelTracks([], speakers, [], [S(9, 11, 0), S(11.2, 13, 1)], room: false);

        Assert.Empty(mine);
        Assert.Equal([("Puhuja 1", "Joo, totta"), ("Puhuja 2", "Niinpä kyllä")], theirs.Select(u => (u.Speaker, u.Text)));
    }

    /// <summary>One-second words starting at 0, 1, 2… s, each lasting 0.9 s.</summary>
    private static Utterance Seconds(params string[] texts) =>
        Timed("Minä", texts.Select((text, i) => ((double)i, i + 0.9, text)).ToArray());

    private static Utterance Timed(string speaker, params (double Start, double End, string Text)[] words) =>
        new(T(words[0].Start), T(words[^1].End), speaker, string.Join(' ', words.Select(w => w.Text)),
            [.. words.Select(w => new TimedWord(T(w.Start), T(w.End), w.Text))]);

    private static TimeSpan T(double seconds) => TimeSpan.FromSeconds(seconds);

    private static SpeakerSpan S(double start, double end, int speaker) => new(T(start), T(end), speaker);
}
