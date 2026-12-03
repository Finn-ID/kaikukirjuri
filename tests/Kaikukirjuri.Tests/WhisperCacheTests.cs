using System.Text.Json;
using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class WhisperCacheTests
{
    [Fact]
    public async Task Cache_round_trips_segments_of_both_tracks_with_umlauts_readable_in_the_file()
    {
        var folder = NewFolder();
        var wav = @"C:\Meetings\x nauhoitus.wav";
        var microphone = new[] { new Utterance(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2.5), "Minä", "Terve, kuuluuko?") };
        var speakers = new[]
        {
            new Utterance(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6), "Muut", "Kuuluu hyvin, ääni on selkeä."),
            new Utterance(TimeSpan.FromSeconds(7), TimeSpan.FromSeconds(9), "Muut", "Jatketaan."),
        };

        await WhisperCache.SaveAsync(wav, MeetingMode.Remote, microphone, speakers, CancellationToken.None, folder);
        var cached = await WhisperCache.LoadAsync(wav, CancellationToken.None, folder);

        Assert.Contains("ääni on selkeä", await File.ReadAllTextAsync(WhisperCache.PathFor(wav, folder)));
        Assert.NotNull(cached);
        Assert.Equal(MeetingMode.Remote, cached.Mode);
        Assert.Equal(microphone, cached.Microphone);
        Assert.Equal(speakers, cached.Speakers);
    }

    [Theory]
    [InlineData(MeetingMode.Remote, "Minä")]
    [InlineData(MeetingMode.Room, "Huone")]
    public async Task Reloading_labels_the_microphone_track_as_the_original_run_did_and_the_other_track_Muut(MeetingMode mode, string microphoneLabel)
    {
        var folder = NewFolder();
        var wav = @"C:\Meetings\x.wav";
        var microphone = new[] { new Utterance(TimeSpan.Zero, TimeSpan.FromSeconds(1), microphoneLabel, "Minä puhun.") };
        var speakers = new[] { new Utterance(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3), "Muut", "Muut puhuvat.") };

        await WhisperCache.SaveAsync(wav, mode, microphone, speakers, CancellationToken.None, folder);
        var cached = await WhisperCache.LoadAsync(wav, CancellationToken.None, folder);

        Assert.Equal(mode, cached!.Mode);
        Assert.Equal(microphoneLabel, cached.Microphone.Single().Speaker);
        Assert.Equal("Muut", cached.Speakers.Single().Speaker);
    }

    [Fact]
    public void Cache_file_is_in_the_app_cache_folder_named_by_the_hash_of_the_full_path()
    {
        var path = WhisperCache.PathFor(@"C:\Meetings\x.wav");

        Assert.Equal(WhisperCache.Folder, Path.GetDirectoryName(path));
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kaikukirjuri", "cache"), WhisperCache.Folder);
        Assert.Matches("^[0-9a-f]{64}\\.whisper\\.json$", Path.GetFileName(path));
        Assert.DoesNotContain("Meetings", path);
    }

    [Fact]
    public void Key_is_the_same_for_the_same_file_however_the_path_is_written()
    {
        Assert.Equal(WhisperCache.KeyOf(@"C:\Meetings\a.wav"), WhisperCache.KeyOf(@"c:\meetings\.\sub\..\A.WAV"));
    }

    [Fact]
    public void Key_differs_for_files_with_the_same_stem_or_name_in_other_folders()
    {
        var keys = new[] { @"C:\Meetings\palaveri.mp3", @"C:\Meetings\palaveri.wav", @"C:\Other\palaveri.wav" }.Select(WhisperCache.KeyOf);

        Assert.Equal(3, keys.Distinct().Count());
    }

    [Fact]
    public async Task Same_stem_recordings_keep_separate_caches()
    {
        var folder = NewFolder();
        await WhisperCache.SaveAsync(@"C:\M\palaveri.mp3", MeetingMode.Remote, [], [new Utterance(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Muut", "Mp3.")], CancellationToken.None, folder);
        await WhisperCache.SaveAsync(@"C:\M\palaveri.wav", MeetingMode.Remote, [], [new Utterance(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Muut", "Wav.")], CancellationToken.None, folder);

        Assert.Equal("Mp3.", (await WhisperCache.LoadAsync(@"C:\M\palaveri.mp3", CancellationToken.None, folder))!.Speakers.Single().Text);
        Assert.Equal("Wav.", (await WhisperCache.LoadAsync(@"C:\M\palaveri.wav", CancellationToken.None, folder))!.Speakers.Single().Text);
    }

    [Fact]
    public async Task A_cache_file_stored_for_another_path_is_rejected_without_naming_either_path()
    {
        var folder = NewFolder();
        var utterances = new[] { new Utterance(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Muut", "Terve.") };
        await WhisperCache.SaveAsync(@"C:\Meetings\Salainen\a.wav", MeetingMode.Remote, [], utterances, CancellationToken.None, folder);
        File.Copy(WhisperCache.PathFor(@"C:\Meetings\Salainen\a.wav", folder), WhisperCache.PathFor(@"C:\Meetings\b.wav", folder));

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => WhisperCache.LoadAsync(@"C:\Meetings\b.wav", CancellationToken.None, folder));

        Assert.DoesNotContain("Salainen", error.ToString());
        Assert.DoesNotContain("Meetings", error.ToString());
    }

    [Fact]
    public async Task The_source_path_is_stored_in_the_file_and_a_different_spelling_of_it_loads()
    {
        var folder = NewFolder();
        await WhisperCache.SaveAsync(@"C:\Meetings\a.wav", MeetingMode.Remote, [], [], CancellationToken.None, folder);

        using var file = JsonDocument.Parse(await File.ReadAllTextAsync(WhisperCache.PathFor(@"C:\Meetings\a.wav", folder)));

        Assert.Equal(@"C:\Meetings\a.wav", file.RootElement.GetProperty("Source").GetString());
        Assert.NotNull(await WhisperCache.LoadAsync(@"c:\MEETINGS\a.wav", CancellationToken.None, folder));
    }

    [Fact]
    public async Task Cache_keeps_word_timings_and_reads_a_cache_without_them()
    {
        var folder = NewFolder();
        var wav = @"C:\Meetings\x.wav";
        var words = new TimedWord[] { new(TimeSpan.FromSeconds(1.2), TimeSpan.FromSeconds(1.5), "Terve,"), new(TimeSpan.FromSeconds(1.6), TimeSpan.FromSeconds(2), "kuuluuko?") };
        var speakers = new[] { new Utterance(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2.5), "Muut", "Terve, kuuluuko?", words) };

        await WhisperCache.SaveAsync(wav, MeetingMode.Remote, [], speakers, CancellationToken.None, folder);
        var cached = await WhisperCache.LoadAsync(wav, CancellationToken.None, folder);

        Assert.Equal(words, cached!.Speakers.Single().Words);

        var source = JsonSerializer.Serialize(wav);
        await File.WriteAllTextAsync(WhisperCache.PathFor(wav, folder), $$"""{"Version":2,"Source":{{source}},"Mode":"Remote","Microphone":[],"Speakers":[{"Start":"00:00:01","End":"00:00:02","Text":"Terve","Words":null}]}""");
        Assert.Null((await WhisperCache.LoadAsync(wav, CancellationToken.None, folder))!.Speakers.Single().Words);
    }

    [Fact]
    public async Task Loading_without_a_cache_gives_null_and_a_wrong_version_is_an_error()
    {
        var folder = NewFolder();
        var wav = @"C:\Meetings\x.wav";
        Assert.Null(await WhisperCache.LoadAsync(wav, CancellationToken.None, folder));
        Assert.False(WhisperCache.Exists(wav, folder));

        await File.WriteAllTextAsync(WhisperCache.PathFor(wav, folder), """{"Version":99,"Microphone":[],"Speakers":[]}""");

        Assert.True(WhisperCache.Exists(wav, folder));
        await Assert.ThrowsAsync<InvalidDataException>(() => WhisperCache.LoadAsync(wav, CancellationToken.None, folder));
    }

    [Theory]
    [InlineData("""{"Version":2,"Source":"x","Mode":"Remote","Microphone":[],"Speakers":[{"Start":"00:00:01","End":""")]
    [InlineData("null")]
    [InlineData("""{"Version":2,"Source":"x","Mode":"Remote","Microphone":null,"Speakers":[]}""")]
    [InlineData("""{"Version":2,"Mode":"Remote","Microphone":[],"Speakers":[]}""")]
    public async Task A_truncated_or_incomplete_cache_is_an_invalid_data_error(string content)
    {
        var folder = NewFolder();
        var wav = @"C:\Meetings\x.wav";
        await File.WriteAllTextAsync(WhisperCache.PathFor(wav, folder), content);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => WhisperCache.LoadAsync(wav, CancellationToken.None, folder));

        Assert.DoesNotContain("whisper.json", error.ToString());
        Assert.DoesNotContain("Meetings", error.ToString());
    }

    [Fact]
    public async Task A_failed_save_leaves_no_temporary_copy_of_the_transcript_behind()
    {
        var folder = NewFolder();
        var wav = @"C:\Meetings\x.wav";
        Directory.CreateDirectory(WhisperCache.PathFor(wav, folder));
        var speakers = new[] { new Utterance(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "Muut", "Terve.") };

        var error = await Record.ExceptionAsync(() => WhisperCache.SaveAsync(wav, MeetingMode.Remote, [], speakers, CancellationToken.None, folder));

        Assert.True(error is IOException or UnauthorizedAccessException, $"unexpected: {error}");

        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task Saving_again_replaces_the_earlier_cache()
    {
        var folder = NewFolder();
        var wav = @"C:\Meetings\x.wav";
        await WhisperCache.SaveAsync(wav, MeetingMode.Remote, [], [new Utterance(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Muut", "Ensimmäinen.")], CancellationToken.None, folder);
        await WhisperCache.SaveAsync(wav, MeetingMode.Remote, [], [new Utterance(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Muut", "Toinen.")], CancellationToken.None, folder);

        var cached = await WhisperCache.LoadAsync(wav, CancellationToken.None, folder);

        Assert.Equal("Toinen.", cached!.Speakers.Single().Text);
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task Saving_creates_the_cache_folder_when_it_is_missing()
    {
        var folder = Path.Combine(NewFolder(), "cache");

        await WhisperCache.SaveAsync(@"C:\Meetings\x.wav", MeetingMode.Remote, [], [], CancellationToken.None, folder);

        Assert.True(WhisperCache.Exists(@"C:\Meetings\x.wav", folder));
    }

    [Fact]
    public void Cleanup_deletes_caches_and_leftover_temporary_copies_older_than_30_days_and_keeps_newer_files()
    {
        var folder = NewFolder();
        var now = new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        var oldCache = Touch(folder, "old.whisper.json", now.AddDays(-31));
        var oldTemporary = Touch(folder, "old.whisper.json.0123abcd.tmp", now.AddDays(-31));
        var recentCache = Touch(folder, "recent.whisper.json", now.AddDays(-29));
        var otherFile = Touch(folder, "notes.txt", now.AddDays(-400));

        var deleted = WhisperCache.DeleteExpired(now, folder);

        Assert.Equal(2, deleted);
        Assert.False(File.Exists(oldCache));
        Assert.False(File.Exists(oldTemporary));
        Assert.True(File.Exists(recentCache));
        Assert.True(File.Exists(otherFile));
    }

    [Fact]
    public void Cleanup_keeps_a_cache_that_is_exactly_30_days_old()
    {
        var folder = NewFolder();
        var now = new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        var cache = Touch(folder, "edge.whisper.json", now - WhisperCache.MaxAge);

        Assert.Equal(0, WhisperCache.DeleteExpired(now, folder));
        Assert.True(File.Exists(cache));
    }

    [Fact]
    public void Cleanup_of_a_missing_folder_does_nothing()
    {
        Assert.Equal(0, WhisperCache.DeleteExpired(DateTime.UtcNow, Path.Combine(NewFolder(), "missing")));
    }

    [Fact]
    public void Cleanup_skips_a_file_it_cannot_delete_and_still_deletes_the_others()
    {
        var folder = NewFolder();
        var now = new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        var locked = Touch(folder, "a-locked.whisper.json", now.AddDays(-40));
        var other = Touch(folder, "b-other.whisper.json", now.AddDays(-40));
        using var hold = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);

        var deleted = WhisperCache.DeleteExpired(now, folder);

        Assert.Equal(1, deleted);
        Assert.True(File.Exists(locked));
        Assert.False(File.Exists(other));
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

    private static string NewFolder() => Directory.CreateTempSubdirectory().FullName;

    private static string Touch(string folder, string name, DateTime lastWriteUtc)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, "{}");
        File.SetLastWriteTimeUtc(path, lastWriteUtc);
        return path;
    }
}
