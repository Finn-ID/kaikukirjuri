using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class WhisperCacheTests
{
    [Fact]
    public async Task Cache_round_trips_segments_of_both_tracks_with_umlauts_readable_in_the_file()
    {
        var wav = Path.Combine(Directory.CreateTempSubdirectory().FullName, "x nauhoitus.wav");
        var microphone = new[] { new Utterance(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2.5), "Minä", "Terve, kuuluuko?") };
        var speakers = new[]
        {
            new Utterance(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6), "Muut", "Kuuluu hyvin, ääni on selkeä."),
            new Utterance(TimeSpan.FromSeconds(7), TimeSpan.FromSeconds(9), "Muut", "Jatketaan."),
        };

        await WhisperCache.SaveAsync(wav, microphone, speakers, CancellationToken.None);
        var cached = await WhisperCache.LoadAsync(wav, CancellationToken.None);

        Assert.EndsWith("x nauhoitus.whisper.json", WhisperCache.PathFor(wav));
        Assert.Contains("ääni on selkeä", await File.ReadAllTextAsync(WhisperCache.PathFor(wav)));
        Assert.NotNull(cached);
        Assert.Equal(microphone.Select(u => u with { Speaker = "Muut" }), cached.Microphone);
        Assert.Equal(speakers, cached.Speakers);
    }

    [Fact]
    public async Task Loading_without_a_cache_gives_null_and_a_wrong_version_is_an_error()
    {
        var wav = Path.Combine(Directory.CreateTempSubdirectory().FullName, "x.wav");
        Assert.Null(await WhisperCache.LoadAsync(wav, CancellationToken.None));

        await File.WriteAllTextAsync(WhisperCache.PathFor(wav), """{"Version":99,"Microphone":[],"Speakers":[]}""");

        await Assert.ThrowsAsync<InvalidDataException>(() => WhisperCache.LoadAsync(wav, CancellationToken.None));
    }

    [Fact]
    public void LabelTracks_names_speaker_track_by_spans_and_drops_microphone_echo()
    {
        var microphone = new[] { new Utterance(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), "Minä", "Kuuluuko tämä hyvin nyt") };
        var speakers = new[]
        {
            new Utterance(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), "Muut", "Kuuluuko tämä hyvin nyt"),
            new Utterance(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(12), "Muut", "Toinen puhuja täällä."),
        };
        var spans = new[]
        {
            new SpeakerSpan(TimeSpan.FromSeconds(0), TimeSpan.FromSeconds(4), 0),
            new SpeakerSpan(TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(13), 1),
        };

        var (mine, theirs) = TranscriptionJob.LabelTracks(microphone, speakers, [], spans, room: false);

        Assert.Empty(mine);
        Assert.Equal(["Puhuja 1", "Puhuja 2"], theirs.Select(u => u.Speaker));
    }
}
