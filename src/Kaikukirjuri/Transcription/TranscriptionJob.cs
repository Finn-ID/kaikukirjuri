using System.IO;
using System.Text;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Transcribes a recorded stereo WAV (left = microphone, right = speakers) into a text file in the output folder.
/// Stages: speech detection, transcribing the microphone and speaker tracks (progress in percent), speaker separation, merging
/// (removal of hallucinated phrases and repetition loops), saving. Runs are queued, so that the graphics card
/// has only one Whisper run at a time. An external audio file (e.g. MP3) is transcribed whole as the speaker track.
/// In room meeting mode the speakers of the microphone track are separated too.
/// The text file name is derived from the recording name ("… nauhoitus (2).wav" → "… litterointi (2).txt",
/// "palaveri.mp3" → "palaveri litterointi.txt"), so that the recording and the text belong together.
/// </summary>
/// <example>
/// <code>
/// var (text, path) = await TranscriptionJob.RunAsync(wavPath, startedAt, new TranscriptionOptions(null, outputFolder), progress, ct);
/// </code>
/// </example>
public static class TranscriptionJob
{
    /// <param name="fraction">Progress of the Whisper stage 0–1 (e.g. for the taskbar progress bar); optional.</param>
    /// <param name="warnings">Problems that do not fail the run (the Whisper cache could not be saved, the speakers could not be separated, the text could not be saved in the output folder), each reported once; the caller keeps them visible after the status messages have moved on. Null reports them through <paramref name="status"/>.</param>
    /// <param name="modelUpdate">An update that is replacing model files; no model is read before it has ended, whether it succeeded or failed. Null when there is none.</param>
    /// <returns>
    /// The text for the view, with uncertain words and uncertain speaker lines marked with the
    /// <see cref="UncertainWords"/> and <see cref="UncertainSpeakers"/> marks, and the path of the
    /// saved file, or null when the text could not be saved; the file has the same text without the marks.
    /// </returns>
    public static async Task<(string Text, string? Path)> RunAsync(string wavPath, DateTime startedAt, TranscriptionOptions options, IProgress<string> status, CancellationToken ct, IProgress<double>? fraction = null, IProgress<string>? warnings = null, Task? modelUpdate = null)
    {
        warnings ??= status;
        if (Queue.CurrentCount == 0)
            status.Report("Odottaa vuoroaan: edellinen litterointi on kesken");
        await Queue.WaitAsync(ct);
        using var stopDiarization = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pending = Task.CompletedTask;
        try
        {
            if (modelUpdate is { IsCompleted: false })
            {
                status.Report("Litterointi odottaa mallin päivitystä ja alkaa itsestään sen jälkeen");
                await modelUpdate.WaitAsync(ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                ct.ThrowIfCancellationRequested();
            }
            var (microphone, speakers) = ReadAudio(wavPath);
            var duration = TimeSpan.FromSeconds((double)speakers.Length / SampleRate);
            if (duration < MinimumDuration)
                return Write(wavPath, options, TranscriptBuilder.Format([], startedAt, duration, options.Title, options.Participants) + TooShortNote, warnings, ct);

            var room = options.Mode == MeetingMode.Room && microphone.Length > 0;
            // Speaker separation loads the processor and Whisper the graphics card, so they are run in parallel.
            Func<float[], int?, List<SpeakerSpan>> diarizeTolerantly = (samples, maxSpeakers) => DiarizeOrEmpty(samples, maxSpeakers, warnings, stopDiarization.Token);
            var diarization = Task.Run(() => DiarizeTracks(microphone, speakers, room, MaxSpeakers(options, microphone.Length > 0), diarizeTolerantly), stopDiarization.Token);
            pending = diarization;

            using var transcriber = new Transcriber(options.WhisperModelPath ?? ModelStore.WhisperPath, ModelStore.VadPath, Prompt(options.Participants, options.Vocabulary));
            status.Report("Litteroi… etsitään puhetta");
            var micSpeech = await transcriber.DetectSpeechAsync(microphone, ct);
            var speakerSpeech = await transcriber.DetectSpeechAsync(speakers, ct);
            var report = ProgressReporter(SpeechDuration(micSpeech) + SpeechDuration(speakerSpeech), status, fraction);
            var micDuration = SpeechDuration(micSpeech);
            var mine = await transcriber.TranscribeAsync(microphone, micSpeech, TranscriptBuilder.MicrophoneLabel(options.Mode), report, ct);
            var theirs = await transcriber.TranscribeAsync(speakers, speakerSpeech, TranscriptBuilder.Others, done => report(micDuration + done), ct);
            SaveCache(wavPath, options.Mode, mine, theirs, warnings, ct);

            if (!diarization.IsCompleted)
                status.Report("Litteroi… puhe on tekstinä, erotellaan vielä puhujia");
            var (micSpans, speakerSpans) = await diarization.WaitAsync(ct);

            status.Report("Litteroi… yhdistetään");
            var merged = LabelAndMerge(mine, theirs, micSpans, speakerSpans, room);
            var text = TranscriptBuilder.Format(merged, startedAt, duration, options.Title, options.Participants);

            status.Report("Litteroi… tallennetaan");
            return Write(wavPath, options, text, warnings, ct);
        }
        finally
        {
            stopDiarization.Cancel();
            ReleaseAfter(pending, Queue);
        }
    }

    /// <summary>
    /// Lets the next transcription start once the speaker separation has really stopped. Sherpa's native call cannot be
    /// interrupted, so after a cancelled or failed transcription it can still use the processor for a while.
    /// The user does not wait for it, only the next transcription does.
    /// </summary>
    internal static void ReleaseAfter(Task diarization, SemaphoreSlim queue) =>
        diarization.ContinueWith(finished =>
        {
            _ = finished.Exception;
            queue.Release();
        }, TaskScheduler.Default);

    /// <summary>
    /// Separates the speakers of a finished transcription again without transcribing: the recording is diarized again
    /// (with the speaker limit of <paramref name="options"/>, in the meeting mode of the cached run) and the transcript is
    /// rebuilt from the cached Whisper output, keeping its heading, then written over <paramref name="transcriptPath"/>
    /// in the same format as a normal run. The replaced file is kept next to it as a backup, because the user may have
    /// corrected its text by hand. Nothing is written when the diarization fails or is cancelled, so the
    /// earlier transcript stays as it was. Speaker names the user gave to diarized speakers do not carry over, because
    /// the new numbering ("Puhuja 1"…) may mean other people; the name of the microphone track does, see
    /// <paramref name="microphoneName"/>.
    /// </summary>
    /// <param name="previousText">The transcript being replaced; only its heading is used.</param>
    /// <param name="microphoneName">The name the user gave to the microphone's "Minä" track, or null; that track is not diarized in a remote meeting, so the name stays valid.</param>
    /// <param name="diarize">Test seam: replaces the diarization of one track (samples and speaker limit); null runs the real <see cref="Diarizer"/>, which reports a failure instead of hiding it.</param>
    /// <returns>The new transcript text for the view, with uncertain words marked.</returns>
    /// <exception cref="FileNotFoundException">The recording has no Whisper cache.</exception>
    /// <exception cref="InvalidDataException">The Whisper cache is unusable, see <see cref="WhisperCache.LoadAsync"/>.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
    internal static async Task<string> ReseparateAsync(string audioPath, string transcriptPath, string previousText, TranscriptionOptions options, string? microphoneName, IProgress<string> status, CancellationToken ct, Func<float[], int?, List<SpeakerSpan>>? diarize = null, string? cacheFolder = null)
    {
        ct.ThrowIfCancellationRequested();
        var cached = await WhisperCache.LoadAsync(audioPath, ct, cacheFolder) ?? throw new FileNotFoundException("Whisper-välimuistia ei löydy.");
        var (microphone, speakers) = ReadAudio(audioPath);
        var room = cached.Mode == MeetingMode.Room && microphone.Length > 0;
        var maxSpeakers = MaxSpeakers(options with { Mode = cached.Mode }, microphone.Length > 0);

        status.Report("Erotellaan puhujia uudelleen…");
        var (micSpans, speakerSpans) = DiarizeTracks(microphone, speakers, room, maxSpeakers, diarize ?? ((samples, max) => DiarizeTrack(samples, max, ct)));

        status.Report("Erotellaan puhujia uudelleen… tallennetaan");
        var text = RebuildTranscript(previousText, cached, micSpans, speakerSpans, room, microphoneName);
        ct.ThrowIfCancellationRequested();
        AtomicFile.Write(transcriptPath, UncertainWords.Clean(text), AtomicFile.Utf8WithBom, TranscriptFile.BackupPath(transcriptPath));
        return text;
    }

    /// <summary>
    /// The transcript text built from cached Whisper output and fresh diarization: the heading of the previous
    /// transcript followed by the merged, speaker-labeled lines, with the microphone track's own name if it had one.
    /// </summary>
    internal static string RebuildTranscript(string previousText, CachedTranscription cached, IReadOnlyList<SpeakerSpan> micSpans, IReadOnlyList<SpeakerSpan> speakerSpans, bool room, string? microphoneName)
    {
        var merged = LabelAndMerge(cached.Microphone, cached.Speakers, micSpans, speakerSpans, room);
        var text = TranscriptBuilder.Header(previousText) + TranscriptBuilder.FormatLines(merged);
        return microphoneName is null
            ? text
            : TranscriptBuilder.RenameSpeakers(text, new Dictionary<string, string> { [TranscriptBuilder.Me] = microphoneName });
    }

    /// <summary>Labels the speakers of both tracks (see <see cref="LabelTracks"/>), merges the tracks in time order and collapses repeated phrases.</summary>
    private static List<Utterance> LabelAndMerge(IReadOnlyList<Utterance> microphone, IReadOnlyList<Utterance> speakers, IReadOnlyList<SpeakerSpan> micSpans, IReadOnlyList<SpeakerSpan> speakerSpans, bool room)
    {
        var (mine, theirs) = LabelTracks(microphone, speakers, micSpans, speakerSpans, room);
        return TranscriptBuilder.CollapseRepeats(TranscriptBuilder.Merge(mine, theirs));
    }

    /// <summary>
    /// Cleans the raw Whisper output of both tracks and names the speakers: removes hallucinated phrases, assigns the
    /// diarization speakers to the speaker track (and to the microphone track in a room meeting) and drops microphone
    /// echo of the speakers. Works on cached Whisper output as well, so speaker experiments need no transcription.
    /// </summary>
    internal static (List<Utterance> Microphone, List<Utterance> Speakers) LabelTracks(IReadOnlyList<Utterance> microphone, IReadOnlyList<Utterance> speakers, IReadOnlyList<SpeakerSpan> micSpans, IReadOnlyList<SpeakerSpan> speakerSpans, bool room)
    {
        var mine = TranscriptBuilder.RemoveHallucinations(microphone);
        var theirs = TranscriptBuilder.AssignSpeakers(TranscriptBuilder.RemoveHallucinations(speakers), speakerSpans);
        if (room)
            mine = TranscriptBuilder.AssignSpeakers(mine, micSpans, TranscriptBuilder.Room, TranscriptBuilder.Room);
        return (TranscriptBuilder.RemoveEcho(mine, theirs), theirs);
    }

    /// <summary>
    /// Saves the Whisper output next to the recording; a failure is reported as a warning but does not fail the transcription.
    /// </summary>
    private static void SaveCache(string wavPath, MeetingMode mode, IReadOnlyList<Utterance> mine, IReadOnlyList<Utterance> theirs, IProgress<string> warnings, CancellationToken ct)
    {
        try
        {
            WhisperCache.Save(wavPath, mode, mine, theirs, ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            warnings.Report($"Whisper-välimuistia ei tallennettu, joten puhujia ei voi erotella uudelleen: {e.Message}");
        }
    }

    /// <summary>
    /// The prompt for Whisper: first the participants, then the vocabulary, separated by commas; null when both are missing.
    /// Of a prompt that is too long, whisper.cpp keeps only the end, so the prompt is cut here after a whole term,
    /// so that the participants and the start of the vocabulary are kept.
    /// </summary>
    /// <example>
    /// <code>
    /// Prompt("Matti, Liisa", "Finn-ID, WMS") // "Matti, Liisa, Finn-ID, WMS"
    /// </code>
    /// </example>
    internal static string? Prompt(string? participants, string? vocabulary)
    {
        var prompt = new StringBuilder();
        foreach (var term in Terms(participants).Concat(Terms(vocabulary)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var separator = prompt.Length == 0 ? "" : ", ";
            if (prompt.Length + separator.Length + term.Length > MaxPromptLength)
                break;
            prompt.Append(separator).Append(term);
        }
        return prompt.Length == 0 ? null : prompt.ToString();
    }

    private static string[] Terms(string? list) =>
        (list ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static TimeSpan SpeechDuration(IEnumerable<(TimeSpan Start, TimeSpan End)> spans) =>
        spans.Aggregate(TimeSpan.Zero, (sum, s) => sum + (s.End - s.Start));

    /// <summary>Returns a function that turns the duration of the processed speech into a percentage and a time estimate for the status line.</summary>
    private static Action<TimeSpan> ProgressReporter(TimeSpan totalSpeech, IProgress<string> status, IProgress<double>? fraction)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        return processed =>
        {
            status.Report(TranscriptionProgress.Describe(processed, totalSpeech, clock.Elapsed));
            fraction?.Report(TranscriptionProgress.Fraction(processed, totalSpeech));
        };
    }

    /// <summary>
    /// Saves the text in the output folder, or in the fallback folder when that fails. If neither works, the path is null
    /// and the text is still returned, because making it again can take long. Both cases are reported as a warning.
    /// </summary>
    internal static (string Text, string? Path) Write(string wavPath, TranscriptionOptions options, string text, IProgress<string> warnings, CancellationToken ct)
    {
        string? problem = null;
        foreach (var folder in new[] { options.OutputFolder, options.FallbackFolder }.OfType<string>().Distinct())
        {
            try
            {
                Directory.CreateDirectory(folder);
                var path = NewTextPath(folder, wavPath);
                ct.ThrowIfCancellationRequested();
                AtomicFile.Write(path, UncertainWords.Clean(text), AtomicFile.Utf8WithBom);
                if (problem is not null)
                    warnings.Report($"Tallennuskansioon ei voitu tallentaa, teksti tallennettiin kansioon {folder}");
                return (text, path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                problem = e.Message;
            }
        }
        warnings.Report($"Tekstiä ei ole tallennettu ({problem}). Kopioi se heti talteen napista Kopioi leikepöydälle");
        return (text, null);
    }

    /// <summary>A path in the folder for the text of the recording that no file has yet.</summary>
    internal static string NewTextPath(string folder, string wavPath) => OutputFiles.NextFreePath(folder, TextFileName(wavPath));

    /// <summary>"2026-10-20 14-30 nauhoitus (2).wav" → "2026-10-20 14-30 litterointi (2).txt"; any other name gets the ending " litterointi".</summary>
    /// <remarks>Only the last " nauhoitus" is replaced, so that the same word in the title is kept.</remarks>
    private static string TextFileName(string wavPath)
    {
        var stem = Path.GetFileNameWithoutExtension(wavPath);
        var at = stem.LastIndexOf(RecordingSuffix, StringComparison.Ordinal);
        return (at < 0 ? stem + TranscriptSuffix : stem[..at] + TranscriptSuffix + stem[(at + RecordingSuffix.Length)..]) + ".txt";
    }

    /// <summary>
    /// The most speakers the diarized track may have: the speaker-count field when it is filled, else the number of
    /// names in the participant list, and null (no limit) when neither gives a usable number (a
    /// field value below 1 counts as empty). In a remote meeting
    /// with a microphone track the user is not counted, because that track is "Minä"; in a room meeting, and in an
    /// external file that has no microphone track, every participant is on the diarized track and is counted.
    /// </summary>
    /// <example>
    /// <code>
    /// MaxSpeakers(new TranscriptionOptions(null, folder, Participants: "Matti, Liisa, Pekka"), hasMicrophone: true) // 2 in a remote meeting
    /// </code>
    /// </example>
    internal static int? MaxSpeakers(TranscriptionOptions options, bool hasMicrophone)
    {
        if (options.SpeakerCount is >= 1 and var count)
            return count;
        var names = Terms(options.Participants).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var others = options.Mode == MeetingMode.Remote && hasMicrophone ? names - 1 : names;
        return others >= 1 ? others : null;
    }

    /// <summary>
    /// Separates the speakers one track after the other on the processor: in a room meeting first the microphone track, then the speaker track.
    /// The speaker limit applies to the microphone track in a room meeting (the user included) and otherwise to the speaker track
    /// (the user is not counted); the other track is detected automatically. <paramref name="diarize"/> separates one track
    /// with the given speaker limit.
    /// </summary>
    private static (List<SpeakerSpan> Microphone, List<SpeakerSpan> Speakers) DiarizeTracks(float[] microphone, float[] speakers, bool room, int? maxSpeakers, Func<float[], int?, List<SpeakerSpan>> diarize) =>
        room
            ? (diarize(microphone, maxSpeakers), diarize(speakers, null))
            : ([], diarize(speakers, maxSpeakers));

    /// <summary>
    /// Diarizes one track; a failure is reported as a warning and gives no spans, so that the transcription still
    /// finishes (all speakers get the neutral label). A cancellation is not a failure and propagates.
    /// </summary>
    private static List<SpeakerSpan> DiarizeOrEmpty(float[] speakers, int? maxSpeakers, IProgress<string> warnings, CancellationToken ct)
    {
        try
        {
            return DiarizeTrack(speakers, maxSpeakers, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            warnings.Report($"Puhujia ei eroteltu: {e.Message}");
            return [];
        }
    }

    /// <summary>Diarizes one track with the app's models; throws on failure, and <see cref="OperationCanceledException"/> on cancellation.</summary>
    private static List<SpeakerSpan> DiarizeTrack(float[] speakers, int? maxSpeakers, CancellationToken ct)
    {
        using var diarizer = new Diarizer(ModelStore.SegmentationPath, ModelStore.EmbeddingPath, maxSpeakers: maxSpeakers);
        return diarizer.Diarize(speakers, ct);
    }

    /// <summary>
    /// Reads a recording into a microphone track and a speaker track. The app's own recording (2-channel 16 kHz WAV) is split
    /// into its channels; any other file (MP3, M4A, WMA, a different kind of WAV) is an external audio file, which is mixed to mono at 16 kHz
    /// and handled whole as the speaker track, so the microphone track is empty and the speakers are told apart by speaker separation.
    /// </summary>
    internal static (float[] Microphone, float[] Speakers) ReadAudio(string path) =>
        IsOwnRecording(path) ? ReadStereo(path) : ([], ReadMono16k(path));

    private static bool IsOwnRecording(string path)
    {
        try
        {
            using var reader = new WaveFileReader(path);
            return reader.WaveFormat.Channels == 2 && reader.WaveFormat.SampleRate == SampleRate;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Decodes the file with the Windows codecs, mixes the channels to mono and resamples to 16 kHz.</summary>
    private static float[] ReadMono16k(string path)
    {
        using var reader = new MediaFoundationReader(path);
        var resampled = new WdlResamplingSampleProvider(MixToMono(reader.ToSampleProvider()), SampleRate);
        var samples = new List<float>((int)(reader.TotalTime.TotalSeconds * SampleRate) + SampleRate);
        var buffer = new float[SampleRate];
        int read;
        while ((read = resampled.Read(buffer)) > 0)
            samples.AddRange(buffer.AsSpan(0, read));
        return [.. samples];
    }

    /// <summary>Mixes stereo to mono, half from each channel; of more than two channels only the first is taken.</summary>
    internal static ISampleProvider MixToMono(ISampleProvider source) =>
        source.WaveFormat.Channels switch
        {
            1 => source,
            2 => source.ToMono(),
            _ => new MultiplexingSampleProvider([source], 1),
        };

    internal static (float[] Left, float[] Right) ReadStereo(string wavPath)
    {
        using var reader = new WaveFileReader(wavPath);
        if (reader.WaveFormat.Channels != 2 || reader.WaveFormat.SampleRate != SampleRate)
            throw new InvalidDataException($"Odotettiin 2-kanavaista {SampleRate} Hz:n WAV-tiedostoa, saatiin {reader.WaveFormat.Channels} kanavaa, {reader.WaveFormat.SampleRate} Hz.");
        var frames = (int)reader.SampleCount;
        var left = new float[frames];
        var right = new float[frames];
        var buffer = new float[2 * 4096];
        var sampleProvider = reader.ToSampleProvider();
        var frame = 0;
        int read;
        while ((read = sampleProvider.Read(buffer)) > 0)
            for (var i = 0; i + 1 < read && frame < frames; i += 2, frame++)
            {
                left[frame] = buffer[i];
                right[frame] = buffer[i + 1];
            }
        return (left, right);
    }

    private static readonly SemaphoreSlim Queue = new(1, 1);
    private static readonly TimeSpan MinimumDuration = TimeSpan.FromSeconds(1);
    private const string TooShortNote = "Nauhoitus on liian lyhyt litteroitavaksi.\r\n";
    private const string RecordingSuffix = " nauhoitus";
    private const string TranscriptSuffix = " litterointi";
    private const int SampleRate = 16000;
    // shortcut: whisper.cpp uses at most n_text_ctx/2 = 224 tokens of the prompt, and Whisper.net offers no tokenization,
    // so the limit is in characters (Finnish with its umlauts about 1.5–3 characters/token). Change to a token-based limit if Whisper.net
    // gets a tokenization interface or prompt terms are noticed to get lost.
    private const int MaxPromptLength = 300;
}

/// <summary>
/// The options of a transcription run: the path of the Whisper model (null = default), the folder where the text file is saved,
/// an optional vocabulary as a prompt for Whisper, the maximum number of speakers (null = no limit is given; applies
/// to the speaker track in a remote meeting and to the microphone track in a room meeting; there may also be fewer speakers), the meeting mode,
/// and the optional title and comma-separated participant list of the meeting (for the heading and the Whisper prompt;
/// if the speaker count is missing, a limit is derived from the number of participants, see <see cref="TranscriptionJob.MaxSpeakers"/>),
/// and the folder where the text is saved when the output folder cannot be used (null = there is none).
/// </summary>
public sealed record TranscriptionOptions(
    string? WhisperModelPath,
    string OutputFolder,
    string? Vocabulary = null,
    int? SpeakerCount = null,
    MeetingMode Mode = MeetingMode.Remote,
    string? Title = null,
    string? Participants = null,
    string? FallbackFolder = null);

/// <summary>
/// The type of meeting. Remote meeting (Remote; Teams, Zoom, Meet, phone call): only the user speaks into the microphone
/// ("Minä"), the others are heard from the speakers. Room meeting (Room): the table microphone hears everyone
/// present, so the speakers of the microphone track are separated too ("Huone 1", "Huone 2"…).
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(MeetingModeJsonConverter))]
public enum MeetingMode
{
    Remote,
    Room,
}

/// <summary>
/// Saves the meeting mode by name ("Remote", "Room"). The name "Teams" of earlier versions is read as a remote meeting,
/// so that an old settings file is preserved. An unknown value throws a JsonException.
/// </summary>
internal sealed class MeetingModeJsonConverter : System.Text.Json.Serialization.JsonConverter<MeetingMode>
{
    public override MeetingMode Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        var name = reader.TokenType == System.Text.Json.JsonTokenType.String ? reader.GetString() : null;
        if (name == LegacyRemoteName) return MeetingMode.Remote;
        return Enum.TryParse<MeetingMode>(name, out var mode) && Enum.IsDefined(mode)
            ? mode
            : throw new System.Text.Json.JsonException($"Tuntematon palaveritila: {name}");
    }

    public override void Write(System.Text.Json.Utf8JsonWriter writer, MeetingMode value, System.Text.Json.JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());

    private const string LegacyRemoteName = "Teams";
}
