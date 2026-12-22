using System.IO;
using System.Text;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Litteroi nauhoitetun stereo-WAV:n (vasen = mikrofoni, oikea = kaiuttimet) tekstitiedostoksi tallennuskansioon.
/// Vaiheet: puheen tunnistus, mikrofoni ja kaiuttimet (edistyminen prosentteina), puhujat, yhdistäminen
/// (keksittyjen fraasien ja toistosilmukoiden poisto), tallennus. Ajot jonotetaan, jotta näytönohjaimella
/// on kerrallaan yksi Whisper-ajo. Ulkoinen äänitiedosto (esim. MP3) litteroidaan kokonaan kaiutinraitana.
/// Neuvotteluhuonetilassa myös mikrofoniraidan puhujat erotellaan.
/// Tekstitiedoston nimi johdetaan äänitteen nimestä ("… nauhoitus (2).wav" → "… litterointi (2).txt",
/// "palaveri.mp3" → "palaveri litterointi.txt"), jotta äänite ja teksti kuuluvat yhteen.
/// </summary>
/// <example>
/// <code>
/// var (text, path) = await TranscriptionJob.RunAsync(wavPath, startedAt, new TranscriptionOptions(null, outputFolder), progress, ct);
/// </code>
/// </example>
public static class TranscriptionJob
{
    /// <param name="fraction">Whisper-vaiheen edistyminen 0–1 (esim. tehtäväpalkin edistymispalkkiin); valinnainen.</param>
    /// <param name="warnings">Problems that do not fail the run (the Whisper cache could not be saved, the speakers could not be separated), each reported once; the caller keeps them visible after the status messages have moved on. Null reports them through <paramref name="status"/>.</param>
    /// <returns>
    /// Teksti näkymää varten, jossa epävarmat sanat ja epävarmat puhujarivit on merkitty
    /// <see cref="UncertainWords"/>- ja <see cref="UncertainSpeakers"/>-merkeillä, ja
    /// tallennetun tiedoston polku; tiedostossa on sama teksti ilman merkkejä.
    /// </returns>
    public static async Task<(string Text, string Path)> RunAsync(string wavPath, DateTime startedAt, TranscriptionOptions options, IProgress<string> status, CancellationToken ct, IProgress<double>? fraction = null, IProgress<string>? warnings = null)
    {
        warnings ??= status;
        if (Queue.CurrentCount == 0)
            status.Report("Odottaa vuoroaan: edellinen litterointi on kesken");
        await Queue.WaitAsync(ct);
        using var stopDiarization = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pending = Task.CompletedTask;
        try
        {
            var (microphone, speakers) = ReadAudio(wavPath);
            var duration = TimeSpan.FromSeconds((double)speakers.Length / SampleRate);
            if (duration < MinimumDuration)
                return await WriteAsync(wavPath, options.OutputFolder, TranscriptBuilder.Format([], startedAt, duration, options.Title, options.Participants) + TooShortNote, ct);

            var room = options.Mode == MeetingMode.Room && microphone.Length > 0;
            // Puhujantunnistus kuormittaa prosessoria ja Whisper näytönohjainta, joten ne ajetaan rinnakkain.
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
            await SaveCacheAsync(wavPath, options.Mode, mine, theirs, warnings, ct);

            if (!diarization.IsCompleted)
                status.Report("Litteroi… puhe on tekstinä, erotellaan vielä puhujia");
            var (micSpans, speakerSpans) = await diarization;

            status.Report("Litteroi… yhdistetään");
            var merged = LabelAndMerge(mine, theirs, micSpans, speakerSpans, room);
            var text = TranscriptBuilder.Format(merged, startedAt, duration, options.Title, options.Participants);

            status.Report("Litteroi… tallennetaan");
            return await WriteAsync(wavPath, options.OutputFolder, text, ct);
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
        await ReplaceTextAsync(transcriptPath, text, ct);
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
    private static async Task SaveCacheAsync(string wavPath, MeetingMode mode, IReadOnlyList<Utterance> mine, IReadOnlyList<Utterance> theirs, IProgress<string> warnings, CancellationToken ct)
    {
        try
        {
            await WhisperCache.SaveAsync(wavPath, mode, mine, theirs, ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            warnings.Report($"Whisper-välimuistia ei tallennettu, joten puhujia ei voi erotella uudelleen: {e.Message}");
        }
    }

    /// <summary>
    /// Whisperin vihje: ensin osallistujat, sitten sanasto, pilkuilla eroteltuina; molempien puuttuessa null.
    /// Liian pitkästä vihjeestä whisper.cpp pitää vain lopun, joten vihje katkaistaan itse kokonaisiin termeihin
    /// niin, että osallistujat ja sanaston alku säilyvät.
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

    /// <summary>Palauttaa funktion, joka muuntaa käsitellyn puheen keston prosentiksi ja aika-arvioksi tilariville.</summary>
    private static Action<TimeSpan> ProgressReporter(TimeSpan totalSpeech, IProgress<string> status, IProgress<double>? fraction)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        return processed =>
        {
            status.Report(TranscriptionProgress.Describe(processed, totalSpeech, clock.Elapsed));
            fraction?.Report(TranscriptionProgress.Fraction(processed, totalSpeech));
        };
    }

    private static async Task<(string Text, string Path)> WriteAsync(string wavPath, string outputFolder, string text, CancellationToken ct)
    {
        Directory.CreateDirectory(outputFolder);
        var path = OutputFiles.NextFreePath(outputFolder, TextFileName(wavPath));
        await WriteTextAsync(path, text, ct);
        return (text, path);
    }

    /// <summary>Writes the transcript to the file as UTF-8 with a byte order mark and without the uncertain-word marks, replacing an existing file.</summary>
    private static Task WriteTextAsync(string path, string text, CancellationToken ct) =>
        File.WriteAllTextAsync(path, UncertainWords.Clean(text), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct);

    /// <summary>
    /// Replaces the transcript file in one step: the new text is written to a temporary file first, then swapped in, and
    /// the old file stays next to it as "… litterointi (ennen erottelua).txt" (or "(2)" and so on, so an earlier
    /// backup is never overwritten). A cancelled or failed write leaves the old file untouched. A transcript file that
    /// has been deleted is simply written again.
    /// </summary>
    private static async Task ReplaceTextAsync(string path, string text, CancellationToken ct)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await WriteTextAsync(temporary, text, ct);
            if (File.Exists(path))
                File.Replace(temporary, path, TranscriptFile.BackupPath(path));
            else
                File.Move(temporary, path);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>"2026-10-20 14-30 nauhoitus (2).wav" → "2026-10-20 14-30 litterointi (2).txt"; muu nimi saa päätteen " litterointi".</summary>
    /// <remarks>Vain viimeinen " nauhoitus" vaihdetaan, jotta sama sana otsikossa säilyy.</remarks>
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
    /// Erottelee puhujat peräkkäin prosessorilla: neuvotteluhuoneessa ensin mikrofoniraita, sitten kaiutinraita.
    /// Puhujamäärän yläraja koskee neuvotteluhuoneessa mikrofoniraitaa (käyttäjä mukaan lukien) ja muuten kaiutinraitaa
    /// (käyttäjää ei lasketa); toinen tunnistetaan automaattisesti. <paramref name="diarize"/> erottelee yhden raidan
    /// annetulla puhujarajalla.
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
    /// Lukee äänitteen mikrofoni- ja kaiutinraidoiksi. Sovelluksen oma äänite (2-kanavainen 16 kHz:n WAV) jaetaan
    /// kanaviin; muu tiedosto (MP3, M4A, WMA, muunlainen WAV) on ulkoinen äänite, joka miksataan monoksi 16 kHz:iin
    /// ja käsitellään kokonaan kaiutinraitana, jolloin mikrofoniraita on tyhjä ja puhujat erotellaan puhujantunnistuksella.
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

    /// <summary>Dekoodaa tiedoston Windowsin koodekeilla, miksaa kanavat monoksi ja resamploi 16 kHz:iin.</summary>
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

    /// <summary>Miksaa stereon monoksi puoliksi kummastakin kanavasta; useammasta kanavasta otetaan vain ensimmäinen.</summary>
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
    // shortcut: whisper.cpp käyttää vihjeestä enintään n_text_ctx/2 = 224 tokenia, ja Whisper.net ei tarjoa tokenisointia,
    // joten raja on merkkeinä (suomi ääkkösineen n. 1,5–3 merkkiä/token). Päivitetään tokenipohjaiseksi, jos Whisper.net
    // saa tokenisointirajapinnan tai vihjeen termejä huomataan katoavan.
    private const int MaxPromptLength = 300;
}

/// <summary>
/// Litterointiajon asetukset: Whisper-mallin polku (null = oletus), tekstitiedoston tallennuskansio,
/// valinnainen sanasto Whisperille vihjeeksi, puhujien enimmäismäärä (null = ylärajaa ei anneta; koskee
/// etäpalaverissa kaiutinraitaa ja neuvotteluhuoneessa mikrofoniraitaa; puhujia voi olla vähemmänkin), palaveritila
/// sekä palaverin valinnainen otsikko ja pilkuilla eroteltu osallistujalista (otsakkeeseen ja Whisperin vihjeeseen;
/// jos puhujamäärä puuttuu, osallistujien määrästä johdetaan yläraja, katso <see cref="TranscriptionJob.MaxSpeakers"/>).
/// </summary>
public sealed record TranscriptionOptions(
    string? WhisperModelPath,
    string OutputFolder,
    string? Vocabulary = null,
    int? SpeakerCount = null,
    MeetingMode Mode = MeetingMode.Remote,
    string? Title = null,
    string? Participants = null);

/// <summary>
/// Palaverin tyyppi. Etäpalaveri (Remote; Teams, Zoom, Meet, puhelu): mikrofonissa puhuu vain käyttäjä
/// ("Minä"), muut kuuluvat kaiuttimista. Neuvotteluhuone (Room): pöytämikrofoni kuulee kaikki paikalla
/// olijat, joten myös mikrofoniraidan puhujat erotellaan ("Huone 1", "Huone 2"…).
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(MeetingModeJsonConverter))]
public enum MeetingMode
{
    Remote,
    Room,
}

/// <summary>
/// Tallentaa palaveritilan nimenä ("Remote", "Room"). Aiempien versioiden nimi "Teams" luetaan etäpalaveriksi,
/// jotta vanha asetustiedosto säilyy. Tuntematon arvo antaa JsonExceptionin.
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
