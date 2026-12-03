using System.Diagnostics;
using System.Globalization;
using Kaikukirjuri.Transcription;
using Xunit.Abstractions;

namespace Kaikukirjuri.Tests;

public class DiarizerTests(ITestOutputHelper output)
{
    [SkippableFact, Trait("Category", "Integration")]
    public void Podcast_has_two_to_four_speakers()
    {
        Skip.If(!ModelStore.AllPresent(), "mallit puuttuvat");
        var embedding = Environment.GetEnvironmentVariable("KAIKUKIRJURI_EMBEDDING") ?? ModelStore.EmbeddingPath;
        var threshold = float.Parse(Environment.GetEnvironmentVariable("KAIKUKIRJURI_THRESHOLD") ?? Diarizer.DefaultClusteringThreshold.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        using var diarizer = new Diarizer(ModelStore.SegmentationPath, embedding, threshold);
        var samples = TestAudio.PodcastSamples(600);

        var watch = Stopwatch.StartNew();
        var spans = diarizer.Diarize(samples);
        output.WriteLine($"{Path.GetFileName(embedding)} kynnys {threshold}: {spans.Select(s => s.Speaker).Distinct().Count()} puhujaa, {spans.Count} jaksoa, {watch.Elapsed.TotalSeconds:F1} s");

        Assert.InRange(spans.Select(s => s.Speaker).Distinct().Count(), 2, 4);
        Assert.All(spans, s => Assert.True(s.End > s.Start));
    }

    [SkippableFact, Trait("Category", "Integration")]
    public void Podcast_has_three_speakers()
    {
        Skip.If(!ModelStore.AllPresent(), "mallit puuttuvat");
        using var diarizer = new Diarizer(ModelStore.SegmentationPath, ModelStore.EmbeddingPath);

        var spans = diarizer.Diarize(TestAudio.PodcastSamples(600));

        Assert.Equal(3, spans.Select(s => s.Speaker).Distinct().Count());
    }

    [SkippableTheory, Trait("Category", "Integration")]
    [InlineData(2)]
    [InlineData(1)]
    public void Maximum_speaker_count_caps_the_speakers(int maxSpeakers)
    {
        Skip.If(!ModelStore.AllPresent(), "mallit puuttuvat");
        using var diarizer = new Diarizer(ModelStore.SegmentationPath, ModelStore.EmbeddingPath, maxSpeakers: maxSpeakers);

        var spans = diarizer.Diarize(TestAudio.PodcastSamples(600));

        Assert.Equal(maxSpeakers, spans.Select(s => s.Speaker).Distinct().Count());
    }

    [SkippableFact, Trait("Category", "Integration")]
    public void Spans_carry_a_confidence_when_there_are_several_speakers()
    {
        Skip.If(!ModelStore.AllPresent(), "mallit puuttuvat");
        using var diarizer = new Diarizer(ModelStore.SegmentationPath, ModelStore.EmbeddingPath);

        var spans = diarizer.Diarize(TestAudio.PodcastSamples(600));

        Assert.Contains(spans, s => s.Confidence > 0);
    }

    [SkippableFact, Trait("Category", "Integration")]
    public void A_cancelled_token_stops_the_diarization()
    {
        Skip.If(!ModelStore.AllPresent(), "mallit puuttuvat");
        using var diarizer = new Diarizer(ModelStore.SegmentationPath, ModelStore.EmbeddingPath);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => diarizer.Diarize(TestAudio.Silence(10), cancellation.Token));
    }

    [SkippableFact, Trait("Category", "Integration")]
    public void Silence_gives_no_spans()
    {
        Skip.If(!ModelStore.AllPresent(), "mallit puuttuvat");
        using var diarizer = new Diarizer(ModelStore.SegmentationPath, ModelStore.EmbeddingPath);
        Assert.Empty(diarizer.Diarize(TestAudio.Silence(10)));
    }
}
