using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class SpeakerClusteringTests
{
    private static readonly float[] VoiceA = [1, 0, 0];
    private static readonly float[] VoiceANear = [1, 0.2f, 0];
    private static readonly float[] VoiceB = [0, 1, 0];
    private static readonly float[] VoiceBNear = [0.3f, 1, 0];
    private static readonly float[] VoiceC = [0, 0, 1];
    private static readonly SpeakerRefinement NoSmallCutoff = new(0.9, 0, 0);

    [Fact]
    public void Speakers_with_similar_voices_are_merged()
    {
        var spans = Spans((0, 10, 0), (10, 20, 1), (20, 30, 2), (30, 40, 0));
        var embeddings = new[] { VoiceA, VoiceB, VoiceANear, VoiceA };

        var result = SpeakerClustering.Refine(spans, embeddings, NoSmallCutoff with { MergeSimilarity = 0.9 });

        Assert.Equal([0, 1, 0, 0], result.Select(s => s.Speaker));
    }

    [Fact]
    public void Speakers_with_different_voices_stay_apart()
    {
        var spans = Spans((0, 10, 0), (10, 20, 1), (20, 30, 2));

        var result = SpeakerClustering.Refine(spans, [VoiceA, VoiceB, VoiceC], NoSmallCutoff);

        Assert.Equal([0, 1, 2], result.Select(s => s.Speaker));
    }

    [Fact]
    public void Merging_continues_until_no_pair_reaches_the_limit()
    {
        var spans = Spans((0, 10, 0), (10, 20, 1), (20, 30, 2), (30, 40, 3));

        var result = SpeakerClustering.Refine(spans, [VoiceA, VoiceANear, VoiceB, VoiceBNear], NoSmallCutoff);

        Assert.Equal([0, 0, 1, 1], result.Select(s => s.Speaker));
    }

    [Fact]
    public void Speaker_with_little_speech_joins_the_nearest_speaker()
    {
        var spans = Spans((0, 40, 0), (40, 80, 1), (80, 82, 2), (82, 90, 0));
        var nearB = new float[] { 0.5f, 1, 0 };

        var result = SpeakerClustering.Refine(spans, [VoiceA, VoiceB, nearB, VoiceA], new SpeakerRefinement(0.99, 0.05, 0));

        Assert.Equal([0, 1, 1, 0], result.Select(s => s.Speaker));
    }

    [Fact]
    public void Speaker_below_the_second_cutoff_joins_the_nearest_speaker()
    {
        var spans = Spans((0, 100, 0), (100, 200, 1), (200, 204, 2));

        var result = SpeakerClustering.Refine(spans, [VoiceA, VoiceB, VoiceBNear], new SpeakerRefinement(0.99, 0, 5));

        Assert.Equal([0, 1, 1], result.Select(s => s.Speaker));
    }

    [Fact]
    public void Speaker_with_enough_speech_is_kept()
    {
        var spans = Spans((0, 100, 0), (100, 200, 1), (200, 210, 2));

        var result = SpeakerClustering.Refine(spans, [VoiceA, VoiceB, VoiceC], new SpeakerRefinement(0.99, 0.03, 5));

        Assert.Equal(3, result.Select(s => s.Speaker).Distinct().Count());
    }

    [Fact]
    public void Default_keeps_a_speaker_with_a_few_seconds_in_a_short_recording_and_folds_one_with_less()
    {
        var spans = Spans((0, 30, 0), (30, 56, 1), (56, 60, 2), (60, 62, 3));
        var nearC = new float[] { 0.7f, 0.7f, 1 };

        var result = SpeakerClustering.Refine(spans, [VoiceA, VoiceB, VoiceC, nearC], SpeakerRefinement.Default);

        Assert.Equal([0, 1, 2, 2], result.Select(s => s.Speaker));
    }

    [Fact]
    public void Maximum_merges_the_most_similar_speakers_even_below_the_limit()
    {
        var spans = Spans((0, 10, 0), (10, 20, 1), (20, 30, 2));

        var result = SpeakerClustering.Refine(spans, [VoiceA, VoiceB, VoiceBNear], NoSmallCutoff with { MergeSimilarity = 0.999 }, maxSpeakers: 2);

        Assert.Equal([0, 1, 1], result.Select(s => s.Speaker));
    }

    [Fact]
    public void Maximum_of_one_gives_a_single_speaker()
    {
        var spans = Spans((0, 10, 0), (10, 20, 1), (20, 30, 2));

        var result = SpeakerClustering.Refine(spans, [VoiceA, VoiceB, VoiceC], NoSmallCutoff, maxSpeakers: 1);

        Assert.All(result, s => Assert.Equal(0, s.Speaker));
    }

    [Fact]
    public void Maximum_above_the_found_speakers_changes_nothing()
    {
        var spans = Spans((0, 10, 0), (10, 20, 1));

        var result = SpeakerClustering.Refine(spans, [VoiceA, VoiceB], NoSmallCutoff, maxSpeakers: 5);

        Assert.Equal([0, 1], result.Select(s => s.Speaker));
    }

    [Fact]
    public void Short_span_without_embedding_keeps_its_speaker()
    {
        var spans = Spans((0, 10, 0), (10, 10.5, 1), (11, 20, 1), (20, 30, 2));

        var result = SpeakerClustering.Refine(spans, [VoiceA, null, VoiceB, VoiceC], NoSmallCutoff);

        Assert.Equal([0, 1, 1, 2], result.Select(s => s.Speaker));
        Assert.Null(result[1].Confidence);
    }

    [Fact]
    public void Speaker_with_only_short_spans_takes_the_speaker_of_the_nearest_span()
    {
        var spans = Spans((0, 10, 0), (18, 18.5, 1), (18.8, 30, 2));

        var result = SpeakerClustering.Refine(spans, [VoiceA, null, VoiceB], NoSmallCutoff);

        Assert.Equal([0, 1, 1], result.Select(s => s.Speaker));
    }

    [Fact]
    public void Spans_without_any_embedding_are_returned_renumbered()
    {
        var spans = Spans((0, 0.5, 4), (1, 1.5, 7), (2, 2.5, 4));

        var result = SpeakerClustering.Refine(spans, [null, null, null], SpeakerRefinement.Default);

        Assert.Equal([0, 1, 0], result.Select(s => s.Speaker));
        Assert.All(result, s => Assert.Null(s.Confidence));
    }

    [Fact]
    public void Speakers_are_numbered_in_order_of_first_appearance()
    {
        var spans = Spans((0, 10, 5), (10, 20, 2), (20, 30, 5));

        var result = SpeakerClustering.Refine(spans, [VoiceA, VoiceB, VoiceA], NoSmallCutoff);

        Assert.Equal([0, 1, 0], result.Select(s => s.Speaker));
    }

    [Fact]
    public void Clear_span_has_a_high_confidence_and_a_doubtful_one_a_low_confidence()
    {
        var spans = Spans((0, 10, 0), (10, 20, 0), (20, 30, 1), (30, 31, 1));
        var between = new float[] { 1, 1, 0 };

        var result = SpeakerClustering.Refine(spans, [VoiceA, VoiceA, VoiceB, between], NoSmallCutoff);

        Assert.InRange(result[0].Confidence!.Value, 0.5, 1.0);
        Assert.InRange(result[3].Confidence!.Value, -0.2, 0.2);
        Assert.True(result[0].Confidence > result[3].Confidence);
    }

    [Fact]
    public void Embedding_with_non_finite_values_is_ignored()
    {
        var spans = Spans((0, 10, 0), (10, 20, 1), (20, 30, 0));

        var result = SpeakerClustering.Refine(spans, [VoiceA, [float.NaN, 1, 0], VoiceA], NoSmallCutoff);

        Assert.Equal([0, 0, 0], result.Select(s => s.Speaker));
        Assert.All(result, s => Assert.Null(s.Confidence));
    }

    [Fact]
    public void Only_embedded_span_of_a_speaker_has_no_confidence()
    {
        var spans = Spans((0, 10, 0), (10, 20, 0), (20, 30, 1));

        var result = SpeakerClustering.Refine(spans, [VoiceA, VoiceA, VoiceB], NoSmallCutoff);

        Assert.NotNull(result[0].Confidence);
        Assert.Null(result[2].Confidence);
    }

    [Fact]
    public void Single_speaker_has_no_confidence()
    {
        var spans = Spans((0, 10, 0), (10, 20, 1));

        var result = SpeakerClustering.Refine(spans, [VoiceA, VoiceANear], NoSmallCutoff with { MergeSimilarity = 0.9 });

        Assert.All(result, s => Assert.Null(s.Confidence));
    }

    [Fact]
    public void Empty_input_gives_an_empty_result()
    {
        Assert.Empty(SpeakerClustering.Refine([], [], SpeakerRefinement.Default));
    }

    [Fact]
    public void Span_and_embedding_counts_must_match()
    {
        Assert.Throws<ArgumentException>(() => SpeakerClustering.Refine(Spans((0, 10, 0)), [], SpeakerRefinement.Default));
    }

    [Fact]
    public void Times_are_preserved()
    {
        var spans = Spans((1.5, 4.25, 3));

        var result = SpeakerClustering.Refine(spans, [VoiceA], NoSmallCutoff);

        Assert.Equal(TimeSpan.FromSeconds(1.5), result[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(4.25), result[0].End);
    }

    [Fact]
    public void Maximum_applies_even_when_every_span_is_too_short_to_embed()
    {
        var spans = Spans((0, 0.5, 0), (1, 1.5, 1), (2, 2.5, 2), (3, 3.5, 0), (4, 4.5, 2));

        var result = SpeakerClustering.Refine(spans, [null, null, null, null, null], SpeakerRefinement.Default, maxSpeakers: 2);

        Assert.Equal(2, result.Select(s => s.Speaker).Distinct().Count());
        Assert.Equal(result[0].Speaker, result[3].Speaker);
        Assert.Equal(result[2].Speaker, result[4].Speaker);
        Assert.All(result, s => Assert.Null(s.Confidence));
    }

    [Fact]
    public void Without_embeddings_the_speakers_with_the_most_speech_stay_and_the_others_join_the_nearest_span_in_time()
    {
        var spans = Spans((0, 0.9, 0), (1, 1.9, 0), (2, 2.4, 1), (2.5, 2.9, 2), (10, 10.9, 0));

        var result = SpeakerClustering.Refine(spans, [null, null, null, null, null], SpeakerRefinement.Default, maxSpeakers: 1);

        Assert.All(result, s => Assert.Equal(0, s.Speaker));
    }

    [Fact]
    public void Without_embeddings_a_maximum_of_zero_still_leaves_one_speaker()
    {
        var spans = Spans((0, 0.5, 0), (1, 1.5, 1));

        var result = SpeakerClustering.Refine(spans, [null, null], SpeakerRefinement.Default, maxSpeakers: 0);

        Assert.Equal([0, 0], result.Select(s => s.Speaker));
    }

    [Fact]
    public void Without_embeddings_and_without_a_maximum_the_speakers_are_kept()
    {
        var spans = Spans((0, 0.5, 4), (1, 1.5, 7), (2, 2.5, 9));

        var result = SpeakerClustering.Refine(spans, [null, null, null], SpeakerRefinement.Default);

        Assert.Equal([0, 1, 2], result.Select(s => s.Speaker));
    }

    private static List<SpeakerSpan> Spans(params (double Start, double End, int Speaker)[] spans) =>
        [.. spans.Select(s => new SpeakerSpan(TimeSpan.FromSeconds(s.Start), TimeSpan.FromSeconds(s.End), s.Speaker))];
}
