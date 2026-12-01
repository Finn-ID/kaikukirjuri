using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Mallitiedostojen sijainnit paikallisessa mallikansiossa ja niiden lataus verkosta.
/// Lataus ja mallipäivitysten tarkistus ovat ainoat verkkoyhteydet, jotka sovellus avaa.
/// </summary>
public static class ModelStore
{
    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kaikukirjuri", "models");

    public static string WhisperPath { get; } = Path.Combine(Folder, "ggml-large-v3-turbo.bin");
    public static string VadPath { get; } = Path.Combine(Folder, "ggml-silero-v6.2.0.bin");
    public static string SegmentationPath { get; } = Path.Combine(Folder, "pyannote-segmentation-3.0.onnx");
    public static string EmbeddingPath { get; } = Path.Combine(Folder, EmbeddingFileName);

    /// <summary>Valittavissa olevat Whisper-mallit; ensimmäinen on oletus.</summary>
    public static IReadOnlyList<WhisperModel> WhisperModels { get; } =
    [
        new("large-v3-turbo (oletus, nopein)", "ggml-large-v3-turbo.bin", "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-large-v3-turbo.bin", 1.6),
        new("Finnish-NLP large-v3 (suomeksi jatkokoulutettu, hidas)", "ggml-model-fi-large-v3.bin", FinnishNlpBase + "ggml-model-fi-large-v3.bin", 3.1),
        new("Finnish-NLP medium (kevyempi suomimalli)", "ggml-model-fi-medium.bin", FinnishNlpBase + "ggml-model-fi-medium.bin", 1.5),
        new("large-v3 (alkuperäinen täysikokoinen)", "ggml-large-v3.bin", "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-large-v3.bin", 3.1),
    ];

    public static string PathOf(WhisperModel model) => Path.Combine(Folder, model.FileName);

    /// <summary>Katalogin malli polun perusteella; null = oletus; tuntematon polku (oma tiedosto) → null-tulos.</summary>
    public static WhisperModel? FindWhisperModel(string? path) =>
        path is null ? WhisperModels[0] : WhisperModels.FirstOrDefault(m => string.Equals(PathOf(m), path, StringComparison.OrdinalIgnoreCase));

    public static bool AllPresent() =>
        File.Exists(WhisperPath) && File.Exists(VadPath) && File.Exists(SegmentationPath) && File.Exists(EmbeddingPath);

    /// <summary>Lataa katalogin Whisper-mallin, jos se puuttuu, ja palauttaa sen polun.</summary>
    public static async Task<string> EnsureWhisperModelAsync(WhisperModel model, IProgress<(string File, double Fraction)> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Folder);
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        await DownloadIfMissingAsync(http, model.Url, PathOf(model), progress, ct);
        return PathOf(model);
    }

    /// <summary>
    /// Lataa puuttuvat mallit tiedosto kerrallaan. Edistyminen raportoidaan tiedostonimenä ja osuutena 0–1,
    /// tai -1, kun lähde ei kerro kokoa.
    /// Keskeneräinen lataus kirjoitetaan .part-nimellä ja nimetään valmistuttua, joten puolikas tiedosto
    /// ei koskaan näytä valmiilta mallilta.
    /// </summary>
    public static async Task EnsureDownloadedAsync(IProgress<(string File, double Fraction)> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Folder);
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        await DownloadIfMissingAsync(http, WhisperUrl, WhisperPath, progress, ct);
        await DownloadIfMissingAsync(http, SegmentationUrl, SegmentationPath, progress, ct);
        await DownloadIfMissingAsync(http, EmbeddingUrl, EmbeddingPath, progress, ct);
        await DownloadIfMissingAsync(http, VadUrl, VadPath, progress, ct);
    }

    // shortcut: puhujaupotusmalli (GitHub-julkaisu) ei ole mukana, koska sen asset-tiedoissa digest on null ja ETag on Azure-blobin läpinäkymätön versio; lisätään, jos julkaisu saa sha256-digestin.
    /// <summary>
    /// Mallikansiossa olevat mallit, joiden lähde kertoo tiedoston sha256-tunnisteen (Hugging Face):
    /// katalogin Whisper-mallit sekä VAD- ja segmentointimalli.
    /// </summary>
    public static IReadOnlyList<ModelFile> UpdatableModels() =>
        WhisperModels.Select(m => new ModelFile(PathOf(m), m.Url))
            .Append(new ModelFile(VadPath, VadUrl))
            .Append(new ModelFile(SegmentationPath, SegmentationUrl))
            .Where(m => File.Exists(m.Path))
            .ToList();

    /// <summary>
    /// Lataa mallin uuden version .part-tiedostoon ja vaihtaa sen vanhan tilalle vasta valmiina.
    /// Epäonnistunut lataus jättää vanhan mallin käyttöön.
    /// </summary>
    public static async Task UpdateAsync(ModelFile model, IProgress<(string File, double Fraction)> progress, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        await DownloadAsync(http, model.Url, model.Path, progress, ct);
    }

    /// <summary>Sivutiedosto, johon mallin sha256 tallennetaan heksamerkkijonona.</summary>
    public static string Sha256PathOf(string modelPath) => modelPath + ".sha256";

    private static async Task DownloadIfMissingAsync(HttpClient http, string url, string path, IProgress<(string, double)> progress, CancellationToken ct)
    {
        if (File.Exists(path)) return;
        await DownloadAsync(http, url, path, progress, ct);
    }

    private static async Task DownloadAsync(HttpClient http, string url, string path, IProgress<(string, double)> progress, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? -1;
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        await CopyToFileAsync(source, path, total, progress, ct);
    }

    /// <summary>
    /// Kirjoittaa virran .part-tiedostoon, laskee samalla sha256:n ja vaihtaa tiedoston valmiina.
    /// Vanha tunniste poistetaan ennen vaihtoa, jotta keskeytynyt vaihto ei jätä väärää tunnistetta.
    /// </summary>
    private static async Task CopyToFileAsync(Stream source, string path, long total, IProgress<(string, double)> progress, CancellationToken ct)
    {
        var partPath = path + ".part";
        var name = Path.GetFileName(path);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            await using (var target = File.Create(partPath))
            {
                var buffer = new byte[1 << 20];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, ct)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), ct);
                    hash.AppendData(buffer, 0, read);
                    done += read;
                    progress.Report((name, total > 0 ? (double)done / total : -1));
                }
            }
            File.Delete(Sha256PathOf(path));
            File.Move(partPath, path, overwrite: true);
            await File.WriteAllTextAsync(Sha256PathOf(path), Convert.ToHexStringLower(hash.GetHashAndReset()), ct);
        }
        finally
        {
            File.Delete(partPath);
        }
    }

    private const string WhisperUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-large-v3-turbo.bin";
    private const string VadUrl = "https://huggingface.co/sandrohanea/whisper.net/resolve/v4/vad/ggml-silero-v6.2.0.bin";
    private const string FinnishNlpBase = "https://huggingface.co/Finnish-NLP/Finnish-finetuned-whisper-models-ggml-format/resolve/main/";
    private const string SegmentationUrl = "https://huggingface.co/csukuangfj/sherpa-onnx-pyannote-segmentation-3-0/resolve/main/model.onnx";
    private const string EmbeddingFileName = "3dspeaker_speech_campplus_sv_zh-cn_16k-common.onnx";
    private const string EmbeddingUrl = "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/" + EmbeddingFileName;
}

/// <summary>
/// Katalogin Whisper-malli: käyttäjälle näytettävä nimi, tiedostonimi mallikansiossa, latausosoite ja koko gigatavuina.
/// </summary>
public sealed record WhisperModel(string Name, string FileName, string Url, double SizeGb)
{
    public override string ToString() => $"{Name} – {SizeGb:0.0} Gt";
}

/// <summary>Mallikansion tiedosto ja osoite, josta se ladataan.</summary>
public sealed record ModelFile(string Path, string Url);
