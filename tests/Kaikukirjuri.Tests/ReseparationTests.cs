using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class ReseparationTests
{
    [Fact]
    public async Task Reseparating_rebuilds_the_transcript_from_the_cache_keeps_the_heading_and_overwrites_the_file()
    {
        var recording = await NewRecordingAsync(MeetingMode.Remote);
        List<int?> limits = [];

        var text = await TranscriptionJob.ReseparateAsync(recording.Audio, recording.Transcript, recording.PreviousText, Options(speakerCount: 2), null, new Progress<string>(), CancellationToken.None,
            (_, limit) => { limits.Add(limit); return TwoSpeakers(); }, recording.CacheFolder);

        var expectedLines = "[00:00:00] Minä: Terve kaikille.\r\n[00:00:03] Puhuja 1: Ensimmäinen puhuu tässä.\r\n[00:00:06] Puhuja 2: Toinen vastaa nyt.\r\n";
        Assert.Equal(TranscriptBuilder.Header(recording.PreviousText) + expectedLines, text);
        Assert.Equal(text, await File.ReadAllTextAsync(recording.Transcript));
        Assert.Equal([0xEF, 0xBB, 0xBF], (await File.ReadAllBytesAsync(recording.Transcript)).Take(3));
        Assert.Equal([2], limits);
        Assert.Contains("Osallistujat: Matti, Liisa", text);
    }

    [Fact]
    public async Task The_replaced_transcript_is_kept_as_a_backup_with_the_users_hand_made_corrections_and_no_temporary_file_is_left()
    {
        var recording = await NewRecordingAsync(MeetingMode.Remote);
        var edited = recording.PreviousText.Replace("Terve kaikille.", "Hei kaikki, korjattu käsin.");
        await File.WriteAllTextAsync(recording.Transcript, edited);

        await Reseparate(recording);

        var backup = Path.Combine(Path.GetDirectoryName(recording.Transcript)!, "2026-12-03 10-00 Viikkopalaveri litterointi (ennen erottelua).txt");
        Assert.Equal(edited, await File.ReadAllTextAsync(backup));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(recording.Transcript)!, "*.tmp"));
    }

    [Fact]
    public async Task A_second_reseparation_keeps_the_first_backup()
    {
        var recording = await NewRecordingAsync(MeetingMode.Remote);
        var firstText = await Reseparate(recording);

        await Reseparate(recording);

        var folder = Path.GetDirectoryName(recording.Transcript)!;
        var backups = Directory.GetFiles(folder, "*ennen erottelua*");
        Assert.Equal(2, backups.Length);
        Assert.Contains(recording.PreviousText, backups.Select(File.ReadAllText));
        Assert.Contains(firstText, backups.Select(File.ReadAllText));
    }

    [Fact]
    public async Task A_transcript_file_the_user_has_deleted_is_written_again_without_a_backup()
    {
        var recording = await NewRecordingAsync(MeetingMode.Remote);
        File.Delete(recording.Transcript);

        var text = await Reseparate(recording);

        Assert.Equal(text, await File.ReadAllTextAsync(recording.Transcript));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(recording.Transcript)!, "*ennen erottelua*"));
    }

    [Fact]
    public async Task Reseparating_in_a_room_meeting_diarizes_the_microphone_track_with_the_limit_and_the_speaker_track_without()
    {
        var recording = await NewRecordingAsync(MeetingMode.Room);
        List<int?> limits = [];

        var text = await TranscriptionJob.ReseparateAsync(recording.Audio, recording.Transcript, recording.PreviousText, Options(speakerCount: 3, mode: MeetingMode.Remote), null, new Progress<string>(), CancellationToken.None,
            (_, limit) => { limits.Add(limit); return limits.Count == 1 ? OneSpeaker() : TwoSpeakers(); }, recording.CacheFolder);

        Assert.Equal([3, null], limits);
        Assert.Contains("[00:00:00] Huone 1: Terve kaikille.", text);
        Assert.Contains("Puhuja 2: Toinen vastaa nyt.", text);
    }

    [Fact]
    public async Task The_name_of_the_microphone_track_survives_but_names_of_diarized_speakers_do_not()
    {
        var recording = await NewRecordingAsync(MeetingMode.Remote);

        var text = await TranscriptionJob.ReseparateAsync(recording.Audio, recording.Transcript, recording.PreviousText, Options(), "Matti Meikäläinen", new Progress<string>(), CancellationToken.None,
            (_, _) => TwoSpeakers(), recording.CacheFolder);

        Assert.Contains("[00:00:00] Matti Meikäläinen: Terve kaikille.", text);
        Assert.Contains("] Puhuja 1: ", text);
        Assert.Contains("] Puhuja 2: ", text);
        Assert.DoesNotContain("Maija", text);
    }

    [Fact]
    public void Another_speaker_limit_gives_another_split_of_the_same_cached_words()
    {
        var words = new TimedWord[]
        {
            new(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10.3), "Hei"), new(TimeSpan.FromSeconds(10.4), TimeSpan.FromSeconds(11), "kaikille."),
            new(TimeSpan.FromSeconds(11.5), TimeSpan.FromSeconds(11.8), "Kyllä"), new(TimeSpan.FromSeconds(11.9), TimeSpan.FromSeconds(12.4), "kiitos."),
        };
        var cached = new CachedTranscription(MeetingMode.Remote, [], [new Utterance(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(12.4), "Muut", "Hei kaikille. Kyllä kiitos.", words)]);
        const string heading = "Kaikukirjuri – nauhoitus 3.12.2026 klo 10:00, kesto 1 min\r\n\r\n";
        var two = new[] { new SpeakerSpan(TimeSpan.FromSeconds(9.5), TimeSpan.FromSeconds(11.2), 0), new SpeakerSpan(TimeSpan.FromSeconds(11.3), TimeSpan.FromSeconds(13), 1) };
        var one = new[] { new SpeakerSpan(TimeSpan.FromSeconds(9.5), TimeSpan.FromSeconds(13), 0) };

        var split = TranscriptionJob.RebuildTranscript(heading + "[00:00:10] Puhuja 1: vanha\r\n", cached, [], two, room: false, microphoneName: null);
        var merged = TranscriptionJob.RebuildTranscript(heading + "[00:00:10] Puhuja 1: vanha\r\n", cached, [], one, room: false, microphoneName: null);

        Assert.Equal(heading + "[00:00:10] Puhuja 1: Hei kaikille.\r\n[00:00:11] Puhuja 2: Kyllä kiitos.\r\n", split);
        Assert.Equal(heading + "[00:00:10] Puhuja 1: Hei kaikille. Kyllä kiitos.\r\n", merged);
    }

    [Fact]
    public async Task A_failed_diarization_leaves_the_earlier_transcript_untouched_and_reports_the_failure()
    {
        var recording = await NewRecordingAsync(MeetingMode.Remote);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => TranscriptionJob.ReseparateAsync(recording.Audio, recording.Transcript, recording.PreviousText, Options(), null, new Progress<string>(), CancellationToken.None,
            (_, _) => throw new InvalidOperationException("malli puuttuu"), recording.CacheFolder));

        Assert.Equal("malli puuttuu", error.Message);
        Assert.Equal(recording.PreviousText, await File.ReadAllTextAsync(recording.Transcript));
    }

    [Fact]
    public async Task A_cancelled_token_stops_the_reseparation_before_it_diarizes_or_writes()
    {
        var recording = await NewRecordingAsync(MeetingMode.Remote);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var diarized = false;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => TranscriptionJob.ReseparateAsync(recording.Audio, recording.Transcript, recording.PreviousText, Options(), null, new Progress<string>(), cancellation.Token,
            (_, _) => { diarized = true; return []; }, recording.CacheFolder));

        Assert.False(diarized);
        Assert.Equal(recording.PreviousText, await File.ReadAllTextAsync(recording.Transcript));
    }

    [Fact]
    public async Task Cancelling_during_the_diarization_stops_the_reseparation_before_the_file_is_written()
    {
        var recording = await NewRecordingAsync(MeetingMode.Remote);
        using var cancellation = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => TranscriptionJob.ReseparateAsync(recording.Audio, recording.Transcript, recording.PreviousText, Options(), null, new Progress<string>(), cancellation.Token,
            (_, _) => { cancellation.Cancel(); return TwoSpeakers(); }, recording.CacheFolder));

        Assert.Equal(recording.PreviousText, await File.ReadAllTextAsync(recording.Transcript));
    }

    [Fact]
    public async Task A_recording_without_a_cache_cannot_be_reseparated()
    {
        var recording = await NewRecordingAsync(MeetingMode.Remote);

        await Assert.ThrowsAsync<FileNotFoundException>(() => TranscriptionJob.ReseparateAsync(recording.Audio, recording.Transcript, recording.PreviousText, Options(), null, new Progress<string>(), CancellationToken.None,
            (_, _) => [], NewFolder()));
    }

    [Fact]
    public void Header_is_everything_before_the_first_speaker_line_and_a_transcript_without_speech_is_all_header()
    {
        var heading = "Kaikukirjuri – nauhoitus 3.12.2026 klo 10:00, kesto 1 min\r\nOsallistujat: Matti\r\n\r\n";

        Assert.Equal(heading, TranscriptBuilder.Header(heading + "[00:00:01] Minä: Terve.\r\n"));
        Assert.Equal(heading, TranscriptBuilder.Header(heading));
    }

    [Fact]
    public void FormatLines_writes_the_lines_below_the_heading_of_Format()
    {
        Utterance[] utterances = [new(TimeSpan.FromSeconds(65), TimeSpan.FromSeconds(70), "Minä", "Terve.")];
        var started = new DateTime(2026, 12, 3, 10, 0, 0);

        var full = TranscriptBuilder.Format(utterances, started, TimeSpan.FromMinutes(5), "Palaveri", "Matti");

        Assert.Equal(TranscriptBuilder.Header(full) + TranscriptBuilder.FormatLines(utterances), full);
        Assert.Equal("[00:01:05] Minä: Terve.\r\n", TranscriptBuilder.FormatLines(utterances));
    }

    [Fact]
    public void EmbedEach_stops_between_spans_when_cancelled()
    {
        using var cancellation = new CancellationTokenSource();
        var spans = Enumerable.Range(0, 5).Select(i => new SpeakerSpan(TimeSpan.FromSeconds(i * 2), TimeSpan.FromSeconds(i * 2 + 1.5), 0)).ToList();
        var embedded = 0;

        Assert.Throws<OperationCanceledException>(() => Diarizer.EmbedEach(spans, _ =>
        {
            if (++embedded == 2)
                cancellation.Cancel();
            return [1f];
        }, cancellation.Token));

        Assert.Equal(2, embedded);
    }

    [Fact]
    public void EmbedEach_returns_one_embedding_per_span_in_order_when_not_cancelled()
    {
        var spans = Enumerable.Range(0, 3).Select(i => new SpeakerSpan(TimeSpan.FromSeconds(i), TimeSpan.FromSeconds(i + 0.5), 0)).ToList();

        var embeddings = Diarizer.EmbedEach(spans, span => span.Start.TotalSeconds < 1 ? null : [(float)span.Start.TotalSeconds], CancellationToken.None);

        Assert.Equal(3, embeddings.Count);
        Assert.Null(embeddings[0]);
        Assert.Equal([2f], embeddings[2]!);
    }

    private static async Task<Recording> NewRecordingAsync(MeetingMode mode)
    {
        var folder = NewFolder();
        var audio = Path.Combine(folder, "2026-12-03 10-00 Viikkopalaveri nauhoitus.wav");
        TestAudio.WriteStereo(audio, TestAudio.Silence(10), TestAudio.Silence(10));
        var cacheFolder = Path.Combine(folder, "cache");
        Utterance[] microphone = [new(TimeSpan.Zero, TimeSpan.FromSeconds(2), TranscriptBuilder.MicrophoneLabel(mode), "Terve kaikille.")];
        Utterance[] speakers =
        [
            new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5), TranscriptBuilder.Others, "Ensimmäinen puhuu tässä."),
            new(TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(8), TranscriptBuilder.Others, "Toinen vastaa nyt."),
        ];
        await WhisperCache.SaveAsync(audio, mode, microphone, speakers, CancellationToken.None, cacheFolder);

        var previous = TranscriptBuilder.Format([], new DateTime(2026, 12, 3, 10, 0, 0), TimeSpan.FromSeconds(10), "Viikkopalaveri", "Matti, Liisa")
            + "[00:00:00] Minä: Terve kaikille.\r\n[00:00:03] Maija: Ensimmäinen puhuu tässä.\r\n[00:00:06] Maija: Toinen vastaa nyt.\r\n";
        var transcript = Path.Combine(folder, "2026-12-03 10-00 Viikkopalaveri litterointi.txt");
        await File.WriteAllTextAsync(transcript, previous);
        return new Recording(audio, transcript, previous, cacheFolder);
    }

    private static Task<string> Reseparate(Recording recording) =>
        TranscriptionJob.ReseparateAsync(recording.Audio, recording.Transcript, recording.PreviousText, Options(), null, new Progress<string>(), CancellationToken.None,
            (_, _) => TwoSpeakers(), recording.CacheFolder);

    private static TranscriptionOptions Options(int? speakerCount = null, MeetingMode mode = MeetingMode.Remote) =>
        new(null, "", SpeakerCount: speakerCount, Mode: mode, Participants: "Matti, Liisa");

    private static List<SpeakerSpan> TwoSpeakers() =>
        [new(TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(5.5), 0), new(TimeSpan.FromSeconds(5.6), TimeSpan.FromSeconds(8.5), 1)];

    private static List<SpeakerSpan> OneSpeaker() => [new(TimeSpan.Zero, TimeSpan.FromSeconds(2.5), 0)];

    private static string NewFolder() => Directory.CreateTempSubdirectory().FullName;

    private sealed record Recording(string Audio, string Transcript, string PreviousText, string CacheFolder);
}
