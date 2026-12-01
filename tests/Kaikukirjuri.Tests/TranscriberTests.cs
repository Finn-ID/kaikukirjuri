using Kaikukirjuri.Transcription;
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
}
