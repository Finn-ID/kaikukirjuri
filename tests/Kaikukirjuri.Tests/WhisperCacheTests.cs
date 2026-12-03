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
    public async Task Cache_keeps_word_timings_and_reads_an_older_cache_without_them()
    {
        var wav = Path.Combine(Directory.CreateTempSubdirectory().FullName, "x nauhoitus.wav");
        var words = new TimedWord[] { new(TimeSpan.FromSeconds(1.2), TimeSpan.FromSeconds(1.5), "Terve,"), new(TimeSpan.FromSeconds(1.6), TimeSpan.FromSeconds(2), "kuuluuko?") };
        var speakers = new[] { new Utterance(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2.5), "Muut", "Terve, kuuluuko?", words) };

        await WhisperCache.SaveAsync(wav, [], speakers, CancellationToken.None);
        var cached = await WhisperCache.LoadAsync(wav, CancellationToken.None);

        Assert.Equal(words, cached!.Speakers.Single().Words);

        await File.WriteAllTextAsync(WhisperCache.PathFor(wav), """{"Version":1,"Microphone":[],"Speakers":[{"Start":"00:00:01","End":"00:00:02","Text":"Terve","Words":null}]}""");
        Assert.Null((await WhisperCache.LoadAsync(wav, CancellationToken.None))!.Speakers.Single().Words);
    }

    [Fact]
    public async Task Loading_without_a_cache_gives_null_and_a_wrong_version_is_an_error()
    {
        var wav = Path.Combine(Directory.CreateTempSubdirectory().FullName, "x.wav");
        Assert.Null(await WhisperCache.LoadAsync(wav, CancellationToken.None));

        await File.WriteAllTextAsync(WhisperCache.PathFor(wav), """{"Version":99,"Microphone":[],"Speakers":[]}""");

        await Assert.ThrowsAsync<InvalidDataException>(() => WhisperCache.LoadAsync(wav, CancellationToken.None));
    }

    [Theory]
    [InlineData("""{"Version":1,"Microphone":[],"Speakers":[{"Start":"00:00:01","End":""")]
    [InlineData("null")]
    [InlineData("""{"Version":1,"Microphone":null,"Speakers":[]}""")]
    public async Task A_truncated_or_incomplete_cache_is_an_invalid_data_error(string content)
    {
        var wav = Path.Combine(Directory.CreateTempSubdirectory().FullName, "x.wav");
        await File.WriteAllTextAsync(WhisperCache.PathFor(wav), content);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => WhisperCache.LoadAsync(wav, CancellationToken.None));

        Assert.DoesNotContain("whisper.json", error.ToString());
        Assert.DoesNotContain(Path.GetDirectoryName(wav)!, error.ToString());
    }

    [Fact]
    public async Task A_failed_save_leaves_no_temporary_copy_of_the_transcript_behind()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var wav = Path.Combine(folder, "x.wav");
        Directory.CreateDirectory(WhisperCache.PathFor(wav));
        var speakers = new[] { new Utterance(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "Muut", "Terve.") };

        var error = await Record.ExceptionAsync(() => WhisperCache.SaveAsync(wav, [], speakers, CancellationToken.None));

        Assert.True(error is IOException or UnauthorizedAccessException, $"unexpected: {error}");

        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task Saving_again_replaces_the_earlier_cache()
    {
        var wav = Path.Combine(Directory.CreateTempSubdirectory().FullName, "x.wav");
        await WhisperCache.SaveAsync(wav, [], [new Utterance(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Muut", "Ensimmäinen.")], CancellationToken.None);
        await WhisperCache.SaveAsync(wav, [], [new Utterance(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Muut", "Toinen.")], CancellationToken.None);

        var cached = await WhisperCache.LoadAsync(wav, CancellationToken.None);

        Assert.Equal("Toinen.", cached!.Speakers.Single().Text);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(wav)!));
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
