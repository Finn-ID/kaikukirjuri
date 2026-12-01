using Whisper.net;
using Whisper.net.LibraryLoader;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Litteroi yhden 16 kHz:n monokanavan suomeksi Whisperillä. Hiljaisuus suodatetaan ensin pois
/// Silero VAD:lla, jotta Whisper ei keksi tekstiä tyhjään kohtaan tai jää toistamaan samaa lausetta.
/// Näytönohjain (Vulkan) on ensisijainen, prosessori varalla.
/// </summary>
/// <example>
/// <code>
/// using var transcriber = new Transcriber(ModelStore.WhisperPath, ModelStore.VadPath);
/// var utterances = await transcriber.TranscribeAsync(samples, "Minä", progress, ct);
/// </code>
/// </example>
public sealed class Transcriber : IDisposable
{
    /// <param name="vocabulary">Nimet ja termit Whisperille vihjeeksi; tyhjä = ei vihjettä.</param>
    public Transcriber(string whisperModelPath, string vadModelPath, string? vocabulary = null)
    {
        RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu];
        whisperFactory = WhisperFactory.FromPath(whisperModelPath);
        vadFactory = WhisperVadFactory.FromPath(vadModelPath);
        this.vocabulary = string.IsNullOrWhiteSpace(vocabulary) ? null : vocabulary.Trim();
    }

    /// <summary>Ladatun ajoympäristön nimi ("Vulkan" tai "Cpu"); tyhjä ennen ensimmäistä mallin latausta.</summary>
    public static string LoadedRuntime => RuntimeOptions.LoadedLibrary?.ToString() ?? "";

    /// <summary>
    /// Palauttaa puheenvuorot koko kanavan aikajanalla annetulla puhujanimellä. Tilaviestit muotoa "Litteroidaan Minä: 3/12".
    /// Epävarmat sanat on merkitty tekstiin <see cref="UncertainWords"/>-merkeillä.
    /// </summary>
    public async Task<List<Utterance>> TranscribeAsync(float[] samples16k, string speaker, IProgress<string>? status, CancellationToken ct)
    {
        var speechSpans = await DetectSpeechAsync(samples16k, ct);
        return await TranscribeAsync(samples16k, speechSpans, speaker,
            processed => status?.Report($"Litteroidaan {speaker}: {processed:hh\\:mm\\:ss}"), ct);
    }

    /// <summary>
    /// Litteroi valmiiksi tunnistetut puhejaksot. <paramref name="speechProcessed"/> saa jokaisen Whisper-pätkän
    /// jälkeen tähän mennessä käsitellyn puheen keston, jotta kutsuja voi laskea edistymisen.
    /// </summary>
    public async Task<List<Utterance>> TranscribeAsync(float[] samples16k, IReadOnlyList<(TimeSpan Start, TimeSpan End)> speechSpans, string speaker, Action<TimeSpan>? speechProcessed, CancellationToken ct)
    {
        if (speechSpans.Count == 0)
            return [];
        var builder = whisperFactory.CreateBuilder().WithLanguage("fi").WithProbabilities();
        if (vocabulary is not null)
            builder = builder.WithPrompt(vocabulary);
        await using var processor = builder.Build();
        var utterances = new List<Utterance>();
        var done = TimeSpan.Zero;
        foreach (var (start, end) in speechSpans)
        {
            await foreach (var segment in processor.ProcessAsync(Slice(samples16k, start, end), ct))
            {
                var text = UncertainWords.Mark(segment.Text, segment.Tokens.Select(t => (t.Text ?? "", t.Probability))).Trim();
                if (HasLetters(text))
                    utterances.Add(new Utterance(start + segment.Start, start + segment.End, speaker, text));
                speechProcessed?.Invoke(done + Min(segment.End, end - start));
            }
            done += end - start;
            speechProcessed?.Invoke(done);
        }
        return utterances;
    }

    public void Dispose()
    {
        vadFactory.Dispose();
        whisperFactory.Dispose();
    }

    /// <summary>
    /// Tunnistaa puhejaksot ja yhdistää ne, joiden väli on alle sekunnin, jotta Whisper saa kokonaisia lauseita.
    /// Jaksoihin lisätään pieni marginaali molempiin päihin. Jaksot, joiden huipputaso jää alle -40 dBFS,
    /// ohitetaan: ne ovat kuulokkeista mikrofoniin vuotanutta ääntä tai kohinaa, jonka Whisper muuten
    /// vahvistaisi ja litteroisi sotkuna.
    /// </summary>
    public async Task<List<(TimeSpan Start, TimeSpan End)>> DetectSpeechAsync(float[] samples, CancellationToken ct)
    {
        if (samples.Length == 0)
            return [];
        using var vad = vadFactory.CreateBuilder().Build();
        var total = TimeSpan.FromSeconds((double)samples.Length / SampleRate);
        var merged = new List<(TimeSpan Start, TimeSpan End)>();
        foreach (var segment in await vad.DetectSpeechAsync(samples, ct))
        {
            var start = Max(segment.Start - Margin, TimeSpan.Zero);
            var end = Min(segment.End + Margin, total);
            if (Peak(Slice(samples, start, end)) < MinSpeechPeak)
                continue;
            if (merged.Count > 0 && start - merged[^1].End < MergeGap)
                merged[^1] = (merged[^1].Start, end);
            else
                merged.Add((start, end));
        }
        return merged;
    }

    private static float[] Slice(float[] samples, TimeSpan start, TimeSpan end) =>
        samples[(int)(start.TotalSeconds * SampleRate)..(int)(end.TotalSeconds * SampleRate)];

    private static float Peak(ReadOnlySpan<float> samples)
    {
        var peak = 0f;
        foreach (var s in samples) peak = Math.Max(peak, Math.Abs(s));
        return peak;
    }

    private static bool HasLetters(string text) => text.Any(char.IsLetter);
    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private readonly WhisperFactory whisperFactory;
    private readonly WhisperVadFactory vadFactory;
    private readonly string? vocabulary;
    private const int SampleRate = 16000;
    private static readonly TimeSpan Margin = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan MergeGap = TimeSpan.FromSeconds(1);
    // shortcut: kiinteä -40 dBFS:n portti; jos käyttäjän mikrofonin taso on tätä hiljaisempi, puhe jää pois
    // (tasopalkki paljastaa sen). Päivitetään kaiutinraitaan suhteutetuksi, jos käsitesteissä puhetta katoaa.
    public const float MinSpeechPeak = 0.01f;
}
