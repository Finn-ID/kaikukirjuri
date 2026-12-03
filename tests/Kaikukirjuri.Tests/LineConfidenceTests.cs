using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class LineConfidenceTests
{
    [Fact]
    public void Mean_is_weighted_by_duration()
    {
        var mean = TranscriptBuilder.MeanConfidence([(0.5, T(3)), (0.1, T(1))]);

        Assert.Equal(0.4, mean!.Value, 6);
    }

    [Fact]
    public void Unknown_confidences_are_left_out_and_all_unknown_gives_null()
    {
        Assert.Equal(0.5, TranscriptBuilder.MeanConfidence([(0.5, T(1)), (null, T(9))])!.Value, 6);
        Assert.Null(TranscriptBuilder.MeanConfidence([(null, T(1)), (null, T(2))]));
        Assert.Null(TranscriptBuilder.MeanConfidence([]));
    }

    [Fact]
    public void Words_of_zero_length_still_count()
    {
        var mean = TranscriptBuilder.MeanConfidence([(0.2, T(0)), (0.4, T(0))]);

        Assert.Equal(0.3, mean!.Value, 6);
    }

    [Fact]
    public void A_line_across_two_turns_of_the_same_speaker_gets_the_speech_weighted_mean()
    {
        var segment = Timed("Minä", (0.0, 0.8, "Terve"), (1.2, 1.4, "joo"));

        var line = TranscriptBuilder.AssignSpeakers([segment], [S(0, 1, 0, 0.5), S(1, 2, 0, 0.1)]).Single();

        Assert.Equal(0.42, line.Confidence!.Value, 6);
    }

    [Fact]
    public void Each_part_of_a_split_segment_gets_the_confidence_of_its_own_turn()
    {
        var segment = Timed("Minä", (0.0, 0.4, "Hei"), (0.5, 0.9, "Matti"), (1.0, 1.3, "joo"), (1.4, 1.8, "sanoi"));

        var parts = TranscriptBuilder.AssignSpeakers([segment], [S(0, 0.95, 0, 0.6), S(0.95, 2, 1, 0.03)]);

        Assert.Equal([0.6, 0.03], parts.Select(u => Math.Round(u.Confidence!.Value, 6)));
    }

    [Fact]
    public void A_turn_without_confidence_gives_a_line_without_confidence()
    {
        var segment = Timed("Minä", (0.0, 0.4, "Hei"), (0.5, 0.9, "Matti"));

        var line = TranscriptBuilder.AssignSpeakers([segment], [S(0, 2, 0, null)]).Single();

        Assert.Null(line.Confidence);
    }

    [Fact]
    public void Short_turns_without_confidence_do_not_dilute_the_known_ones()
    {
        var segment = Timed("Minä", (0.0, 0.8, "Terve"), (1.2, 1.4, "joo"));

        var line = TranscriptBuilder.AssignSpeakers([segment], [S(0, 1, 0, 0.5), S(1, 2, 0, null)]).Single();

        Assert.Equal(0.5, line.Confidence!.Value, 6);
    }

    [Fact]
    public void A_word_relabeled_by_smoothing_counts_as_unknown()
    {
        var segment = Timed("Minä", (0.0, 0.3, "a"), (0.4, 0.7, "b"), (0.8, 1.1, "c"), (1.2, 1.5, "d"), (1.6, 1.9, "e"));

        var line = TranscriptBuilder.AssignSpeakers([segment], [S(0, 0.75, 0, 0.5), S(0.75, 1.15, 1, 0.01), S(1.15, 2, 0, 0.3)]).Single();

        Assert.Equal("Puhuja 1", line.Speaker);
        Assert.Equal(0.4, line.Confidence!.Value, 6);
    }

    [Fact]
    public void A_segment_without_word_timings_takes_the_confidence_of_its_closest_turn()
    {
        var segment = new Utterance(T(0), T(2), "Minä", "Terve kaikille");

        var line = TranscriptBuilder.AssignSpeakers([segment], [S(0, 1.8, 0, 0.07), S(1.8, 2, 1, 0.9)]).Single();

        Assert.Equal(0.07, line.Confidence!.Value, 6);
    }

    [Fact]
    public void Merging_neighbours_of_one_speaker_averages_their_confidences_by_duration()
    {
        var first = new Utterance(T(0), T(2), "Puhuja 1", "a", Confidence: 0.5);
        var second = new Utterance(T(2), T(4), "Puhuja 1", "b", Confidence: 0.1);

        var merged = TranscriptBuilder.Merge([], [first, second]).Single();

        Assert.Equal(0.3, merged.Confidence!.Value, 6);
    }

    [Fact]
    public void Merging_keeps_the_known_confidence_when_the_neighbour_has_none()
    {
        var first = new Utterance(T(0), T(2), "Puhuja 1", "a", Confidence: 0.1);
        var second = new Utterance(T(2), T(4), "Puhuja 1", "b");

        var merged = TranscriptBuilder.Merge([], [first, second]).Single();

        Assert.Equal(0.1, merged.Confidence!.Value, 6);
    }

    [Fact]
    public void Collapsing_repeats_keeps_the_confidence()
    {
        var line = new Utterance(T(0), T(2), "Puhuja 1", "Hei kaikki.", Confidence: 0.2);

        Assert.Equal(0.2, TranscriptBuilder.CollapseRepeats([line]).Single().Confidence!.Value, 6);
    }

    private static Utterance Timed(string speaker, params (double Start, double End, string Text)[] words) =>
        new(T(words[0].Start), T(words[^1].End), speaker, string.Join(' ', words.Select(w => w.Text)),
            [.. words.Select(w => new TimedWord(T(w.Start), T(w.End), w.Text))]);

    private static TimeSpan T(double seconds) => TimeSpan.FromSeconds(seconds);

    private static SpeakerSpan S(double start, double end, int speaker, double? confidence) => new(T(start), T(end), speaker, confidence);
}
