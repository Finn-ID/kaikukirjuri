using Kaikukirjuri.Transcription;
using Whisper.net;
using Xunit.Abstractions;

namespace Kaikukirjuri.Tests;

public class TranscriberTests(ITestOutputHelper output)
{
    [SkippableFact, Trait("Category", "Integration")]
    public async Task First_minute_mentions_forest_fire()
    {
        Skip.If(!ModelStore.AllPresent(), "mallit puuttuvat");
        using var transcriber = new Transcriber(ModelStore.WhisperPath, ModelStore.VadPath);

        var result = await transcriber.TranscribeAsync(TestAudio.PodcastSamples(60), "Puhuja", null, CancellationToken.None);
        output.WriteLine($"runtime: {Transcriber.LoadedRuntime}");
        foreach (var u in result) output.WriteLine($"{u.Start:mm\\:ss}-{u.End:mm\\:ss} {u.Text}");

        Assert.Equal("Vulkan", Transcriber.LoadedRuntime);
        Assert.Contains(result, u => u.Text.Contains("metsäpalo", StringComparison.OrdinalIgnoreCase));
        Assert.All(result, u => Assert.Equal("Puhuja", u.Speaker));
        Assert.True(result[0].Start < TimeSpan.FromSeconds(5));
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task Vocabulary_prompt_is_accepted_and_transcription_still_works()
    {
        Skip.If(!ModelStore.AllPresent(), "mallit puuttuvat");
        using var transcriber = new Transcriber(ModelStore.WhisperPath, ModelStore.VadPath, "Metsäkeskus, Markku Remes, Juho Kokkonen, Sara Perttunen");

        var result = await transcriber.TranscribeAsync(TestAudio.PodcastSamples(40), "Puhuja", null, CancellationToken.None);

        Assert.Contains(result, u => u.Text.Contains("Remes"));
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task Very_quiet_bleed_yields_nothing()
    {
        Skip.If(!ModelStore.AllPresent(), "mallit puuttuvat");
        using var transcriber = new Transcriber(ModelStore.WhisperPath, ModelStore.VadPath);
        var bleed = TestAudio.PodcastSamples(20).Select(s => s * 0.003f).ToArray();

        Assert.Empty(await transcriber.TranscribeAsync(bleed, "Minä", null, CancellationToken.None));
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task Silence_yields_nothing()
    {
        Skip.If(!ModelStore.AllPresent(), "mallit puuttuvat");
        using var transcriber = new Transcriber(ModelStore.WhisperPath, ModelStore.VadPath);
        Assert.Empty(await transcriber.TranscribeAsync(TestAudio.Silence(10), "Minä", null, CancellationToken.None));
    }

    [Theory]
    [InlineData(@"C:\m\ggml-large-v3-turbo.bin", WhisperAlignmentHeadsPreset.LargeV3Turbo)]
    [InlineData(@"C:\m\ggml-large-v3.bin", WhisperAlignmentHeadsPreset.LargeV3)]
    [InlineData(@"C:\m\ggml-model-fi-large-v3.bin", WhisperAlignmentHeadsPreset.None)]
    [InlineData(@"C:\m\ggml-model-fi-medium.bin", WhisperAlignmentHeadsPreset.None)]
    [InlineData(@"C:\m\own-model.bin", WhisperAlignmentHeadsPreset.None)]
    public void Dtw_preset_is_chosen_by_model_file_name(string path, WhisperAlignmentHeadsPreset expected)
        => Assert.Equal(expected, Transcriber.DtwPresetFor(path));

    [SkippableFact, Trait("Category", "Integration")]
    public async Task Utterances_carry_timed_words_that_match_their_text_and_lie_inside_the_audio()
    {
        Skip.If(!ModelStore.AllPresent(), "mallit puuttuvat");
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

    [SkippableFact, Trait("Category", "Integration")]
    public async Task Word_timings_can_be_switched_off()
    {
        Skip.If(!ModelStore.AllPresent(), "mallit puuttuvat");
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
}
