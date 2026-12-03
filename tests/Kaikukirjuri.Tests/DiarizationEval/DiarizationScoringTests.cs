using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests.DiarizationEval;

public class DiarizationScoringTests
{
    [Fact]
    public void Assignment_picks_the_best_total_and_handles_rectangular_matrices()
    {
        Assert.Equal([0, 1], OptimalAssignment.Maximize(new double[,] { { 9, 1 }, { 2, 8 } }));
        Assert.Equal([1, 0], OptimalAssignment.Maximize(new double[,] { { 5, 6 }, { 5, 1 } }));
        Assert.Equal([2], OptimalAssignment.Maximize(new double[,] { { 1, 2, 3 } }));
        Assert.Equal([-1, 0], OptimalAssignment.Maximize(new double[,] { { 1 }, { 4 } }));
    }

    [Fact]
    public void Assignment_matches_brute_force_on_random_matrices()
    {
        var random = new Random(7);
        for (var round = 0; round < 50; round++)
        {
            var size = random.Next(1, 6);
            var gain = new double[size, size];
            for (var r = 0; r < size; r++)
                for (var c = 0; c < size; c++)
                    gain[r, c] = random.Next(0, 20);

            var assignment = OptimalAssignment.Maximize(gain);

            Assert.Equal(BestTotal(gain, size), assignment.Select((c, r) => gain[r, c]).Sum());
        }
    }

    [Fact]
    public void Rttm_round_trips_and_skips_other_rows()
    {
        var text = "SPKR-INFO f 1 <NA> <NA> <NA> unknown a <NA> <NA>\nSPEAKER f 1 1.500 2.250 <NA> <NA> a <NA> <NA>\n\nSPEAKER f 1 4.000 1.000 <NA> <NA> b <NA> <NA>\n";

        var segments = Rttm.Read(text);

        Assert.Equal([new RttmSegment("f", 1.5, 2.25, "a"), new RttmSegment("f", 4, 1, "b")], segments);
        Assert.Equal(segments, Rttm.Read(Rttm.Write(segments)));
        Assert.Contains("SPEAKER f 1 1.500 2.250 <NA> <NA> a <NA> <NA>", Rttm.Write(segments));
    }

    [Fact]
    public void Rttm_row_with_too_few_fields_is_an_error()
    {
        Assert.Throws<FormatException>(() => Rttm.Read("SPEAKER f 1 0.0 1.0"));
    }

    [Fact]
    public void Speaker_count_error_is_detected_minus_real()
    {
        var reference = Segments(("A", 0, 5), ("B", 5, 10));
        var hypothesis = Segments(("x", 0, 4), ("y", 4, 7), ("z", 7, 10));

        Assert.Equal(1, DiarizationScoring.SpeakerCountError(reference, hypothesis));
        Assert.Equal(-1, DiarizationScoring.SpeakerCountError(hypothesis, reference));
    }

    [Fact]
    public void Der_and_jer_are_zero_for_a_relabelled_copy()
    {
        var reference = Segments(("A", 0, 10), ("B", 10, 20));
        var hypothesis = Segments(("y", 0, 10), ("x", 10, 20));

        Assert.Equal(0, DiarizationScoring.Der(reference, hypothesis, 0).Der, 6);
        Assert.Equal(0, DiarizationScoring.Jer(reference, hypothesis, 0), 6);
    }

    [Fact]
    public void Der_counts_missed_speech_false_alarm_and_confusion()
    {
        var shifted = DiarizationScoring.Der(Segments(("A", 0, 10)), Segments(("x", 2, 12)), 0);
        Assert.Equal((2.0, 2.0, 0.0, 10.0), (shifted.Missed, shifted.FalseAlarm, shifted.Confusion, shifted.Reference));
        Assert.Equal(0.4, shifted.Der, 6);

        var merged = DiarizationScoring.Der(Segments(("A", 0, 10), ("B", 10, 20)), Segments(("x", 0, 20)), 0);
        Assert.Equal(10.0, merged.Confusion, 6);
        Assert.Equal(0.5, merged.Der, 6);
    }

    [Fact]
    public void Der_counts_overlapping_reference_speech_per_speaker()
    {
        var result = DiarizationScoring.Der(Segments(("A", 0, 10), ("B", 0, 10)), Segments(("x", 0, 10)), 0);

        Assert.Equal(10.0, result.Missed, 6);
        Assert.Equal(0.5, result.Der, 6);
    }

    [Fact]
    public void Collar_leaves_out_time_next_to_reference_boundaries()
    {
        var reference = Segments(("A", 0, 10), ("B", 10, 20));
        var hypothesis = Segments(("x", 0, 10.2), ("y", 10.2, 20));

        Assert.Equal(0.2 / 20, DiarizationScoring.Der(reference, hypothesis, 0).Der, 6);
        Assert.Equal(0, DiarizationScoring.Der(reference, hypothesis, DiarizationScoring.StandardCollar).Der, 6);
    }

    [Fact]
    public void Jer_weighs_every_reference_speaker_equally_and_scores_an_unmatched_one_as_zero()
    {
        var reference = Segments(("A", 0, 10), ("B", 10, 20));
        var hypothesis = Segments(("x", 0, 20));

        Assert.Equal(0.75, DiarizationScoring.Jer(reference, hypothesis, 0), 6);
    }

    [Fact]
    public void Wder_is_the_share_of_words_under_the_wrong_matched_speaker()
    {
        var words = new List<(string, string)>
        {
            ("A", "x"), ("A", "x"), ("A", "x"), ("A", "x"), ("A", "y"),
            ("B", "y"), ("B", "y"), ("B", "y"), ("B", "y"), ("B", "y"),
        };
        Assert.Equal(0.1, DiarizationScoring.Wder(words), 6);

        var oversplit = new List<(string, string)> { ("B", "y"), ("B", "y"), ("B", "y"), ("B", "z"), ("B", "z") };
        Assert.Equal(0.4, DiarizationScoring.Wder(oversplit), 6);
        Assert.Equal(0, DiarizationScoring.Wder([]));
    }

    [Fact]
    public void Line_reference_skips_the_microphone_speaker_and_looks_up_the_speaker_by_time()
    {
        var transcript = TranscriptBuilder.Format(
            [
                new Utterance(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(8), "Minä", "Terve."),
                new Utterance(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20), "Matti", "Hei vaan."),
                new Utterance(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(40), "Liisa", "Moi."),
            ],
            new DateTime(2026, 10, 20, 14, 30, 0), TimeSpan.FromMinutes(1));

        var reference = new LineReference(transcript);

        Assert.Equal(["Matti", "Liisa"], reference.Speakers);
        Assert.Null(reference.SpeakerAt(TimeSpan.FromSeconds(9)));
        Assert.Equal("Matti", reference.SpeakerAt(TimeSpan.FromSeconds(29)));
        Assert.Equal("Liisa", reference.SpeakerAt(TimeSpan.FromSeconds(31)));
    }

    [Fact]
    public void Line_reference_pairs_words_with_the_reference_speaker_at_their_time()
    {
        var reference = new LineReference("[00:00:00] Matti: a\r\n[00:00:10] Liisa: b\r\n");
        var utterances = new[]
        {
            new Utterance(TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(12), "Puhuja 1", "yksi kaksi kolme neljä"),
        };

        Assert.Equal([("Matti", "Puhuja 1"), ("Matti", "Puhuja 1"), ("Liisa", "Puhuja 1"), ("Liisa", "Puhuja 1")], reference.PairWords(utterances));
    }

    private static double BestTotal(double[,] gain, int size) =>
        Permutations(Enumerable.Range(0, size).ToList()).Max(order => order.Select((c, r) => gain[r, c]).Sum());

    private static IEnumerable<List<int>> Permutations(List<int> items)
    {
        if (items.Count <= 1)
        {
            yield return items;
            yield break;
        }
        for (var i = 0; i < items.Count; i++)
        {
            var rest = items.Where((_, index) => index != i).ToList();
            foreach (var tail in Permutations(rest))
                yield return [items[i], .. tail];
        }
    }

    private static List<RttmSegment> Segments(params (string Speaker, double Start, double End)[] rows) =>
        [.. rows.Select(r => new RttmSegment("f", r.Start, r.End - r.Start, r.Speaker))];
}
