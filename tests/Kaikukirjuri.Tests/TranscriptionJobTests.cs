using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class TranscriptionJobTests
{
    [Fact]
    public async Task The_next_job_waits_until_an_abandoned_speaker_separation_has_stopped()
    {
        using var queue = new SemaphoreSlim(0, 1);
        var separation = new TaskCompletionSource();
        TranscriptionJob.ReleaseAfter(separation.Task, queue);
        Assert.False(await queue.WaitAsync(50));

        separation.SetException(new InvalidOperationException());

        Assert.True(await queue.WaitAsync(5000));
    }

    [Fact]
    public void Prompt_lists_participants_first_then_vocabulary()
    {
        Assert.Equal("Matti, Liisa, Finn-ID, WMS", TranscriptionJob.Prompt(" Matti ,, Liisa", "Finn-ID, WMS, matti"));
        Assert.Null(TranscriptionJob.Prompt(" , ", null));
    }

    [Fact]
    public void Prompt_cuts_long_vocabulary_at_whole_terms_and_keeps_participants_and_its_start()
    {
        var vocabulary = string.Join(", ", Enumerable.Range(1, 100).Select(i => $"Termi{i:000}"));

        var prompt = TranscriptionJob.Prompt("Matti Meikäläinen, Maija Virtanen", vocabulary)!;

        Assert.InRange(prompt.Length, 250, 300);
        Assert.StartsWith("Matti Meikäläinen, Maija Virtanen, Termi001, Termi002", prompt);
        Assert.Matches(@"Termi\d\d\d$", prompt);
        Assert.DoesNotContain("Termi100", prompt);
    }

    [Fact]
    public void ReadAudio_splits_own_stereo_wav_into_channels()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var wav = Path.Combine(dir, "t.wav");
        TestAudio.WriteStereo(wav, TestAudio.Silence(2), TestAudio.Silence(2));

        var (microphone, speakers) = TranscriptionJob.ReadAudio(wav);

        Assert.Equal(32000, microphone.Length);
        Assert.Equal(32000, speakers.Length);
    }

    [Fact]
    public void ReadAudio_mixes_external_mp3_to_mono_speakers()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var mp3 = Path.Combine(dir, "palaveri.mp3");
        TestAudio.WriteMp3(mp3, TestAudio.Tone(2, 44100), 44100);

        var (microphone, speakers) = TranscriptionJob.ReadAudio(mp3);

        Assert.Empty(microphone);
        Assert.InRange(speakers.Length, 31000, 33000);
    }

    [Fact]
    public void ReadAudio_treats_wav_with_another_sample_rate_as_external()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var wav = Path.Combine(dir, "palaveri.wav");
        TestAudio.WriteMono(wav, TestAudio.Tone(2, 44100), 44100);

        var (microphone, speakers) = TranscriptionJob.ReadAudio(wav);

        Assert.Empty(microphone);
        Assert.InRange(speakers.Length, 31000, 33000);
    }

    [Fact]
    public async Task Cancelled_token_stops_the_job_before_it_starts()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var wav = Path.Combine(dir, "t.wav");
        TestAudio.WriteStereo(wav, TestAudio.Silence(2), TestAudio.Silence(2));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => TranscriptionJob.RunAsync(wav, DateTime.Now, new TranscriptionOptions(null, dir), new Progress<string>(), cts.Token));
        Assert.Empty(Directory.GetFiles(dir, "*.txt"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Transcription_waits_for_a_model_update_and_starts_whether_it_succeeded_or_failed(bool succeeds)
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var wav = Path.Combine(dir, "2026-10-20 14-30 nauhoitus.wav");
        TestAudio.WriteStereo(wav, new float[8000], new float[8000]);
        var update = new TaskCompletionSource();

        var job = TranscriptionJob.RunAsync(wav, DateTime.Now, new TranscriptionOptions(null, dir), new Progress<string>(), CancellationToken.None, modelUpdate: update.Task);
        await Task.Delay(300);
        Assert.False(job.IsCompleted);
        Assert.Empty(Directory.GetFiles(dir, "*.txt"));

        if (succeeds) update.SetResult();
        else update.SetException(new IOException());
        var (_, path) = await job.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Cancelling_a_transcription_that_waits_for_a_model_update_writes_nothing_and_lets_the_next_one_run()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var wav = Path.Combine(dir, "2026-10-20 14-30 nauhoitus.wav");
        TestAudio.WriteStereo(wav, new float[8000], new float[8000]);
        using var cts = new CancellationTokenSource();
        var options = new TranscriptionOptions(null, dir);
        var waiting = TranscriptionJob.RunAsync(wav, DateTime.Now, options, new Progress<string>(), cts.Token, modelUpdate: new TaskCompletionSource().Task);

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Empty(Directory.GetFiles(dir, "*.txt"));
        await TranscriptionJob.RunAsync(wav, DateTime.Now, options, new Progress<string>(), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Recording_shorter_than_a_second_gives_a_note_instead_of_transcription()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var wav = Path.Combine(dir, "2026-10-20 14-30 nauhoitus.wav");
        TestAudio.WriteStereo(wav, new float[8000], new float[8000]);

        var (text, path) = await TranscriptionJob.RunAsync(wav, new DateTime(2026, 10, 20, 14, 30, 0), new TranscriptionOptions(null, dir), new Progress<string>(), CancellationToken.None);

        Assert.StartsWith("Kaikukirjuri – nauhoitus 20.10.2026 klo 14:30", text);
        Assert.Contains("liian lyhyt", text);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Text_goes_to_the_fallback_folder_when_the_output_folder_cannot_be_used()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var fallback = Path.Combine(dir, "oletus");
        var wav = Path.Combine(dir, "2026-10-20 14-30 nauhoitus.wav");
        TestAudio.WriteStereo(wav, new float[8000], new float[8000]);
        var warnings = new Messages();

        var (text, path) = await TranscriptionJob.RunAsync(wav, DateTime.Now, new TranscriptionOptions(null, FolderInside(wav), FallbackFolder: fallback), new Progress<string>(), CancellationToken.None, warnings: warnings);

        Assert.Equal(Path.Combine(fallback, "2026-10-20 14-30 litterointi.txt"), path);
        Assert.Equal(text, File.ReadAllText(path!));
        Assert.EndsWith($"teksti tallennettiin kansioon {fallback}", Assert.Single(warnings));
    }

    [Fact]
    public async Task Text_that_cannot_be_saved_anywhere_is_still_returned_with_a_warning()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var wav = Path.Combine(dir, "2026-10-20 14-30 nauhoitus.wav");
        TestAudio.WriteStereo(wav, new float[8000], new float[8000]);
        var warnings = new Messages();

        var (text, path) = await TranscriptionJob.RunAsync(wav, DateTime.Now, new TranscriptionOptions(null, FolderInside(wav), FallbackFolder: FolderInside(wav) + "2"), new Progress<string>(), CancellationToken.None, warnings: warnings);

        Assert.Null(path);
        Assert.Contains("liian lyhyt", text);
        Assert.StartsWith("Tekstiä ei ole tallennettu", Assert.Single(warnings));
    }

    [Fact]
    public void Cancelled_text_is_not_saved_in_the_fallback_folder_either()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var file = Path.Combine(dir, "a.wav");
        File.WriteAllText(file, "");
        var options = new TranscriptionOptions(null, FolderInside(file), FallbackFolder: dir);

        Assert.Throws<OperationCanceledException>(() => TranscriptionJob.Write(file, options, "teksti", new Messages(), new CancellationToken(canceled: true)));
        Assert.Equal([file], Directory.GetFiles(dir));
    }

    [Fact]
    public void Options_carry_an_optional_speaker_count()
    {
        var options = new TranscriptionOptions(null, @"C:\x", Vocabulary: null, SpeakerCount: 6);

        Assert.Equal(6, options.SpeakerCount);
        Assert.Null(new TranscriptionOptions(null, @"C:\x").SpeakerCount);
    }

    [Theory]
    [InlineData(null, null, MeetingMode.Remote, true, null)]
    [InlineData(null, "Matti, Liisa, Pekka", MeetingMode.Remote, true, 2)]
    [InlineData(null, "Matti, Liisa, Pekka", MeetingMode.Room, true, 3)]
    [InlineData(null, "Matti, Liisa, Pekka", MeetingMode.Remote, false, 3)]
    [InlineData(null, "Matti, matti, Liisa", MeetingMode.Remote, true, 1)]
    [InlineData(null, "Matti", MeetingMode.Remote, true, null)]
    [InlineData(null, " , ", MeetingMode.Room, true, null)]
    [InlineData(5, "Matti, Liisa", MeetingMode.Remote, true, 5)]
    [InlineData(0, "Matti, Liisa, Pekka", MeetingMode.Remote, true, 2)]
    [InlineData(-1, null, MeetingMode.Remote, true, null)]
    public void Maximum_speakers_come_from_the_field_or_the_participant_list(int? field, string? participants, MeetingMode mode, bool hasMicrophone, int? expected)
    {
        var options = new TranscriptionOptions(null, @"C:\x", SpeakerCount: field, Mode: mode, Participants: participants);

        Assert.Equal(expected, TranscriptionJob.MaxSpeakers(options, hasMicrophone));
    }

    [Fact]
    public async Task Text_file_name_follows_the_wav_name_and_goes_to_the_output_folder()
    {
        var wavDir = Directory.CreateTempSubdirectory().FullName;
        var outDir = Directory.CreateTempSubdirectory().FullName;
        var wav = Path.Combine(wavDir, "2026-10-20 14-30 nauhoitus (2).wav");
        TestAudio.WriteStereo(wav, new float[8000], new float[8000]);

        var (_, path) = await TranscriptionJob.RunAsync(wav, new DateTime(2026, 10, 20, 14, 30, 0), new TranscriptionOptions(null, outDir), new Progress<string>(), CancellationToken.None);

        Assert.Equal(Path.Combine(outDir, "2026-10-20 14-30 litterointi (2).txt"), path);
    }

    [Fact]
    public async Task Title_containing_the_word_recording_keeps_it_in_the_text_file_name_and_header()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var wav = Path.Combine(dir, "2026-10-30 10-00 Uusi nauhoitus-ohje nauhoitus.wav");
        TestAudio.WriteStereo(wav, new float[8000], new float[8000]);
        var options = new TranscriptionOptions(null, dir, Title: "Uusi nauhoitus-ohje", Participants: "Matti, Liisa");

        var (text, path) = await TranscriptionJob.RunAsync(wav, new DateTime(2026, 10, 30, 10, 0, 0), options, new Progress<string>(), CancellationToken.None);

        Assert.Equal(Path.Combine(dir, "2026-10-30 10-00 Uusi nauhoitus-ohje litterointi.txt"), path);
        Assert.StartsWith("Uusi nauhoitus-ohje – nauhoitus 30.10.2026 klo 10:00, kesto 0 min\r\nOsallistujat: Matti, Liisa\r\n", text);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task Room_mode_labels_microphone_speakers_as_room()
    {
        Assert.SkipWhen(!ModelStore.AllPresent(), "mallit puuttuvat");
        var podcast = TestAudio.PodcastSamples(60);
        var dir = Directory.CreateTempSubdirectory().FullName;
        var wav = Path.Combine(dir, "2026-10-20 14-30 nauhoitus.wav");
        TestAudio.WriteStereo(wav, podcast, new float[podcast.Length]);

        var (text, _) = await TranscriptionJob.RunAsync(wav, new DateTime(2026, 10, 20, 14, 30, 0), new TranscriptionOptions(null, dir, Mode: MeetingMode.Room), new Progress<string>(), CancellationToken.None);

        Assert.Contains("] Huone ", text);
        Assert.DoesNotContain("] Minä: ", text);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task Stereo_wav_produces_me_and_speaker_lines()
    {
        Assert.SkipWhen(!ModelStore.AllPresent(), "mallit puuttuvat");
        var podcast = TestAudio.PodcastSamples(90);
        var left = podcast[..(16000 * 30)];
        var right = podcast[(16000 * 30)..];
        var dir = Directory.CreateTempSubdirectory().FullName;
        var wav = Path.Combine(dir, "2026-10-20 14-30 nauhoitus.wav");
        TestAudio.WriteStereo(wav, left, right);

        var (text, path) = await TranscriptionJob.RunAsync(wav, new DateTime(2026, 10, 20, 14, 30, 0), new TranscriptionOptions(null, dir), new Progress<string>(), CancellationToken.None);

        Assert.StartsWith("Kaikukirjuri – nauhoitus 20.10.2026 klo 14:30", text);
        Assert.Contains("] Minä: ", text);
        Assert.Contains("] Puhuja 1: ", text);
        Assert.Equal(UncertainWords.Clean(text), File.ReadAllText(path!));
        Assert.DoesNotContain(UncertainWords.Start, File.ReadAllText(path!));
        Assert.Equal([0xEF, 0xBB, 0xBF], File.ReadAllBytes(path!)[..3]);
        Assert.DoesNotContain('\n', text.Replace("\r\n", ""));
    }

    [Fact, Trait("Category", "Integration")]
    public async Task External_file_is_transcribed_without_me_lines()
    {
        Assert.SkipWhen(!ModelStore.AllPresent(), "mallit puuttuvat");
        var dir = Directory.CreateTempSubdirectory().FullName;
        var mp3 = Path.Combine(dir, "palaveri.mp3");
        TestAudio.WriteMp3(mp3, TestAudio.PodcastSamples(30), 16000);

        var (text, path) = await TranscriptionJob.RunAsync(mp3, new DateTime(2026, 10, 20, 14, 30, 0), new TranscriptionOptions(null, dir), new Progress<string>(), CancellationToken.None);

        Assert.Contains("] Puhuja ", text);
        Assert.DoesNotContain("] Minä: ", text);
        Assert.Equal(Path.Combine(dir, "palaveri litterointi.txt"), path);
    }

    /// <summary>A folder path that cannot be created, because its parent is a file.</summary>
    private static string FolderInside(string file) => Path.Combine(file, "kansio");

    /// <summary>Collects the reported messages at once, unlike <see cref="Progress{T}"/>, which reports them later on another thread.</summary>
    private sealed class Messages : List<string>, IProgress<string>
    {
        public void Report(string value) => Add(value);
    }
}
