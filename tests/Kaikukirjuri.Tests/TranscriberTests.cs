using Kaikukirjuri.Transcription;
using Whisper.net;

namespace Kaikukirjuri.Tests;

public class TranscriberTests(ITestOutputHelper output)
{
    [Fact, Trait("Category", "Integration")]
    public async Task First_minute_mentions_forest_fire()
    {
        Assert.SkipWhen(!ModelStore.AllPresent(), "mallit puuttuvat");
        using var transcriber = new Transcriber(ModelStore.WhisperPath, ModelStore.VadPath);

        var result = await transcriber.TranscribeAsync(TestAudio.PodcastSamples(60), "Puhuja", null, CancellationToken.None);
        output.WriteLine($"runtime: {Transcriber.LoadedRuntime}");
        foreach (var u in result) output.WriteLine($"{u.Start:mm\\:ss}-{u.End:mm\\:ss} {u.Text}");

        Assert.Equal("Vulkan", Transcriber.LoadedRuntime);
        Assert.Contains(result, u => u.Text.Contains("metsäpalo", StringComparison.OrdinalIgnoreCase));
        Assert.All(result, u => Assert.Equal("Puhuja", u.Speaker));
        Assert.True(result[0].Start < TimeSpan.FromSeconds(5));
    }

    [Fact, Trait("Category", "Integration")]
    public async Task Vocabulary_prompt_is_accepted_and_transcription_still_works()
    {
        Assert.SkipWhen(!ModelStore.AllPresent(), "mallit puuttuvat");
        using var transcriber = new Transcriber(ModelStore.WhisperPath, ModelStore.VadPath, "Metsäkeskus, Markku Remes, Juho Kokkonen, Sara Perttunen");

        var result = await transcriber.TranscribeAsync(TestAudio.PodcastSamples(40), "Puhuja", null, CancellationToken.None);

        Assert.Contains(result, u => u.Text.Contains("Remes"));
    }

    [Fact, Trait("Category", "Integration")]
    public async Task Very_quiet_bleed_yields_nothing()
    {
        Assert.SkipWhen(!ModelStore.AllPresent(), "mallit puuttuvat");
        using var transcriber = new Transcriber(ModelStore.WhisperPath, ModelStore.VadPath);
        var bleed = TestAudio.PodcastSamples(20).Select(s => s * 0.003f).ToArray();

        Assert.Empty(await transcriber.TranscribeAsync(bleed, "Minä", null, CancellationToken.None));
    }

    [Fact, Trait("Category", "Integration")]
    public async Task Silence_yields_nothing()
    {
        Assert.SkipWhen(!ModelStore.AllPresent(), "mallit puuttuvat");
        using var transcriber = new Transcriber(ModelStore.WhisperPath, ModelStore.VadPath);
        Assert.Empty(await transcriber.TranscribeAsync(TestAudio.Silence(10), "Minä", null, CancellationToken.None));
    }

    [Theory]
    [InlineData(@"C:\m\ggml-large-v3-turbo.bin", WhisperAlignmentHeadsPreset.LargeV3Turbo)]
    [InlineData(@"C:\m\ggml-large-v3-turbo-q8_0.bin", WhisperAlignmentHeadsPreset.LargeV3Turbo)]
    [InlineData(@"C:\m\ggml-large-v3.bin", WhisperAlignmentHeadsPreset.LargeV3)]
    [InlineData(@"C:\m\ggml-model-fi-large-v3.bin", WhisperAlignmentHeadsPreset.None)]
    [InlineData(@"C:\m\ggml-model-fi-medium.bin", WhisperAlignmentHeadsPreset.None)]
    [InlineData(@"C:\m\own-model.bin", WhisperAlignmentHeadsPreset.None)]
    public void Dtw_preset_is_chosen_by_model_file_name(string path, WhisperAlignmentHeadsPreset expected)
        => Assert.Equal(expected, Transcriber.DtwPresetFor(path));

    [Fact, Trait("Category", "Integration")]
    public async Task Utterances_carry_timed_words_that_match_their_text_and_lie_inside_the_audio()
    {
        Assert.SkipWhen(!ModelStore.AllPresent(), "mallit puuttuvat");
        using var transcriber = new Transcriber(ModelStore.WhisperPath, ModelStore.VadPath);

        var result = await transcriber.TranscribeAsync(TestAudio.PodcastSamples(40), "Puhuja", null, CancellationToken.None);

        Assert.NotEmpty(result);
        Assert.All(result, u =>
        {
            Assert.NotNull(u.Words);
            Assert.Equal(u.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries), u.Words.Select(w => w.Text));
            Assert.All(u.Words, w => Assert.True(w.Start >= TimeSpan.Zero && w.End >= w.Start && w.End <= TimeSpan.FromSeconds(45)));
            Assert.Equal(u.Words.OrderBy(w => w.Start), u.Words);
        });
    }

    [Fact, Trait("Category", "Integration")]
    public async Task Word_timings_can_be_switched_off()
    {
        Assert.SkipWhen(!ModelStore.AllPresent(), "mallit puuttuvat");
        using var transcriber = new Transcriber(ModelStore.WhisperPath, ModelStore.VadPath, wordTimings: false);

        var result = await transcriber.TranscribeAsync(TestAudio.PodcastSamples(20), "Puhuja", null, CancellationToken.None);

        Assert.NotEmpty(result);
        Assert.All(result, u => Assert.Null(u.Words));
    }

    [Fact]
    public void QuietestPoint_finds_the_pause_inside_the_search_range()
    {
        var samples = TestAudio.Tone(30, 16000);
        Array.Clear(samples, (int)(26.0 * 16000), (int)(0.3 * 16000));

        var cut = Transcriber.QuietestPoint(samples, TimeSpan.FromSeconds(22), TimeSpan.FromSeconds(28));

        Assert.InRange(cut.TotalSeconds, 26.0, 26.3);
    }

    [Fact]
    public void SplitSpan_leaves_no_tiny_remainder_when_the_quietest_point_is_near_the_window_end()
    {
        var samples = TestAudio.Tone(30, 16000);
        Array.Clear(samples, (int)(27.9 * 16000), (int)(0.3 * 16000));

        var pieces = Transcriber.SplitSpan(samples, TimeSpan.Zero, TimeSpan.FromSeconds(28.14)).ToList();

        Assert.Equal(2, pieces.Count);
        Assert.All(pieces, p => Assert.True(p.End - p.Start >= TimeSpan.FromSeconds(1)));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(28)]
    public void SplitSpan_keeps_a_span_that_fits_in_one_window_whole(double seconds)
    {
        var end = TimeSpan.FromSeconds(seconds);

        Assert.Equal([(TimeSpan.Zero, end)], Transcriber.SplitSpan(TestAudio.Tone(30, 16000), TimeSpan.Zero, end));
    }

    [Theory]
    [InlineData(28.001)]
    [InlineData(28.14)]
    [InlineData(29)]
    [InlineData(40)]
    [InlineData(56)]
    [InlineData(56.5)]
    [InlineData(84)]
    public void SplitSpan_pieces_are_contiguous_between_one_and_twenty_eight_seconds(double seconds)
    {
        var start = TimeSpan.FromSeconds(3);
        var end = start + TimeSpan.FromSeconds(seconds);
        var samples = TestAudio.Tone(90, 16000);

        var pieces = Transcriber.SplitSpan(samples, start, end).ToList();

        Assert.Equal(start, pieces[0].Start);
        Assert.Equal(end, pieces[^1].End);
        Assert.Equal(pieces.Select(p => p.End), pieces.Skip(1).Select(p => p.Start).Append(end));
        Assert.All(pieces, p => Assert.InRange((p.End - p.Start).TotalSeconds, 1, 28));
    }

    [Theory]
    [InlineData(0.165, 0.25)]
    [InlineData(0.1, 0.25)]
    [InlineData(0.2499, 0.25)]
    [InlineData(0.25, 0.25)]
    [InlineData(3, 3)]
    public void PrepareForDtw_pads_chunks_the_DTW_cannot_handle_and_leaves_the_rest(double seconds, double expectedSeconds)
    {
        var chunk = Enumerable.Repeat(0.5f, (int)(seconds * 16000)).ToArray();

        var result = Transcriber.PrepareForDtw(chunk)!;

        Assert.Equal((int)(expectedSeconds * 16000), result.Length);
        Assert.Equal(chunk, result.Take(chunk.Length));
        Assert.All(result.Skip(chunk.Length), s => Assert.Equal(0f, s));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    [InlineData(1599)]
    public void PrepareForDtw_drops_chunks_under_a_tenth_of_a_second(int samples)
    {
        Assert.Null(Transcriber.PrepareForDtw(new float[samples]));
    }

    [Fact]
    public void PackSpans_joins_neighbours_that_fit_in_one_window_and_keeps_the_rest_apart()
    {
        var groups = Transcriber.PackSpans([Span(0, 3), Span(5, 9), Span(20, 28), Span(29.5, 31), Span(33, 80), Span(82, 83)]);

        Assert.Equal([[Span(0, 3), Span(5, 9), Span(20, 28)], [Span(29.5, 31)], [Span(33, 80)], [Span(82, 83)]], groups);
    }

    [Fact]
    public void SilenceGaps_mutes_only_what_is_between_the_spans()
    {
        var audio = Enumerable.Repeat(0.5f, 10 * 16000).ToArray();

        Transcriber.SilenceGaps(audio, TimeSpan.FromSeconds(100), [Span(100, 103), Span(105, 110)]);

        Assert.All(audio[..(3 * 16000)], s => Assert.Equal(0.5f, s));
        Assert.All(audio[(3 * 16000)..(5 * 16000)], s => Assert.Equal(0f, s));
        Assert.All(audio[(5 * 16000)..], s => Assert.Equal(0.5f, s));
    }

    [Fact]
    public void SplitAtGaps_cuts_a_line_at_a_gap_and_moves_a_word_that_starts_in_a_gap_to_the_next_span()
    {
        var group = new[] { Span(100, 101), Span(120, 124) };

        var parts = Transcriber.SplitAtGaps(Line(100, 121, Word(100.2, "Joo."), Word(103, "Mennään"), Word(120.6, "eteenpäin.")), group).ToList();
        var early = Transcriber.SplitAtGaps(Line(101, 123, Word(121, "Kiitos.")), group);

        Assert.Equal([("Joo.", Span(100, 101)), ("Mennään eteenpäin.", Span(120, 121))], parts.Select(p => (p.Text, (p.Start, p.End))));
        Assert.Equal(["Mennään", "eteenpäin."], parts[1].Words!.Select(w => w.Text));
        Assert.All(parts[1].Words!, w => Assert.InRange(w.Start.TotalSeconds, 120, 124));
        Assert.Equal(Span(120, 123), early.Select(p => (p.Start, p.End)).Single());
    }

    [Fact]
    public void SpansToRetry_picks_only_the_spans_of_a_packed_group_that_got_no_line()
    {
        List<(TimeSpan Start, TimeSpan End)> group = [Span(100, 101), Span(105, 107), Span(110, 111)];

        Assert.Equal([Span(105, 107)], Transcriber.SpansToRetry(group, [Line(100, 101), Line(110, 110)]));
        Assert.Equal(group, Transcriber.SpansToRetry(group, []));
        Assert.Empty(Transcriber.SpansToRetry(group, [Line(100, 110)]));
        Assert.Empty(Transcriber.SpansToRetry([Span(100, 101)], []));
    }

    private static Utterance Line(double start, double end, params TimedWord[] words) =>
        new(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end), "Minä", string.Join(' ', words.Select(w => w.Text)), words);

    private static TimedWord Word(double start, string text) => new(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(start + 0.4), text);

    private static (TimeSpan Start, TimeSpan End) Span(double start, double end) => (TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end));
}
