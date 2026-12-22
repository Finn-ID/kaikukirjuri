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

    public static bool AllPresent() => RequiredFiles.All(file => File.Exists(file.Path));

    /// <summary>Lataa katalogin Whisper-mallin, jos se puuttuu, ja palauttaa sen polun.</summary>
    public static async Task<string> EnsureWhisperModelAsync(WhisperModel model, IProgress<(string File, double Fraction)> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Folder);
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        await DownloadIfMissingAsync(http, FileOf(model), progress, ct);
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
        foreach (var file in RequiredFiles)
            await DownloadIfMissingAsync(http, file, progress, ct);
    }

    /// <summary>
    /// Downloaded models whose source publishes the file's sha256: the catalogue's Whisper models and the VAD and
    /// segmentation models (Hugging Face), and the speaker embedding model (GitHub release asset digest).
    /// </summary>
    public static IReadOnlyList<ModelFile> UpdatableModels() =>
        WhisperModels.Select(FileOf).Union(RequiredFiles).Where(m => File.Exists(m.Path)).ToList();

    /// <summary>
    /// Downloads the new version of a model and takes it into use when it is complete. The replaced version stays next to
    /// it, see <see cref="RestorePrevious"/>. A failed download leaves the old model in use.
    /// </summary>
    public static async Task UpdateAsync(ModelFile model, IProgress<(string File, double Fraction)> progress, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        await DownloadAsync(http, model, ModelUpdates.FetchSha256Async, progress, ct);
    }

    /// <summary>Models whose replaced version is still on disk, so that the user can go back to it.</summary>
    public static IReadOnlyList<PreviousModel> PreviousModels() => PreviousModelsOf(UpdatableModels().Select(m => m.Path));

    /// <summary>The models among <paramref name="paths"/> that have a replaced version next to them.</summary>
    internal static IReadOnlyList<PreviousModel> PreviousModelsOf(IEnumerable<string> paths) =>
        paths.Where(path => File.Exists(PreviousPathOf(path))).Select(path => new PreviousModel(path)).ToList();

    /// <summary>
    /// Swaps a model with its replaced version. The version that was in use becomes the replaced one, so a second call
    /// undoes the first. The checksums are deleted before the swap, because a crash in the middle must not leave a wrong
    /// one; they are calculated again when they are needed.
    /// </summary>
    /// <example>
    /// <code>
    /// ModelStore.RestorePrevious(ModelStore.WhisperPath); // the model from before the last update is in use again
    /// </code>
    /// </example>
    /// <exception cref="IOException">A file is missing or in use.</exception>
    public static void RestorePrevious(string path)
    {
        var previous = PreviousPathOf(path);
        var rejected = path + ".rejected";
        File.Delete(Sha256PathOf(path));
        File.Delete(Sha256PathOf(previous));
        File.Replace(previous, path, rejected);
        File.Move(rejected, previous);
    }

    /// <summary>Where the replaced version of a model is kept.</summary>
    public static string PreviousPathOf(string modelPath) => modelPath + ".previous";

    /// <summary>Sivutiedosto, johon mallin sha256 tallennetaan heksamerkkijonona.</summary>
    public static string Sha256PathOf(string modelPath) => modelPath + ".sha256";

    private static async Task DownloadIfMissingAsync(HttpClient http, ModelFile file, IProgress<(string, double)> progress, CancellationToken ct)
    {
        if (File.Exists(file.Path)) return;
        await DownloadAsync(http, file, ModelUpdates.FetchSha256Async, progress, ct);
    }

    /// <summary>
    /// Downloads the file under a ".part" name and takes it into use only when its SHA-256 is the one its source
    /// publishes, so that a file damaged on the way never becomes a model. A source that publishes none is trusted.
    /// </summary>
    /// <param name="fetchSha256">Returns the SHA-256 published for an address, or null when there is none.</param>
    /// <exception cref="InvalidDataException">The file does not match the published SHA-256; an earlier model stays in use.</exception>
    internal static async Task DownloadAsync(HttpClient http, ModelFile file, Func<string, CancellationToken, Task<string?>> fetchSha256, IProgress<(string, double)> progress, CancellationToken ct)
    {
        var partPath = file.Path + ".part";
        try
        {
            var published = await fetchSha256(file.Url, ct);
            var downloaded = await DownloadPartAsync(http, file, partPath, progress, ct);
            if (published is not null && published != downloaded)
                throw new InvalidDataException($"Ladattu tiedosto {Path.GetFileName(file.Path)} on vioittunut, yritä uudelleen");
            TakeIntoUse(partPath, file.Path);
            await File.WriteAllTextAsync(Sha256PathOf(file.Path), downloaded, ct);
        }
        finally
        {
            File.Delete(partPath);
        }
    }

    /// <summary>Writes the file to <paramref name="partPath"/> and returns its SHA-256 as lowercase hexadecimal.</summary>
    private static async Task<string> DownloadPartAsync(HttpClient http, ModelFile file, string partPath, IProgress<(string, double)> progress, CancellationToken ct)
    {
        using var response = await http.GetAsync(file.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? -1;
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        await using var target = File.Create(partPath);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 20];
        long done = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, ct)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), ct);
            hash.AppendData(buffer, 0, read);
            done += read;
            progress.Report((Path.GetFileName(file.Path), total > 0 ? (double)done / total : -1));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>
    /// Puts a downloaded file in the place of the model and keeps the model it replaces. The checksums are deleted first,
    /// so that an interrupted swap does not leave a wrong one.
    /// </summary>
    private static void TakeIntoUse(string downloadedPath, string path)
    {
        File.Delete(Sha256PathOf(path));
        if (!File.Exists(path))
        {
            File.Move(downloadedPath, path);
            return;
        }
        File.Delete(Sha256PathOf(PreviousPathOf(path)));
        File.Replace(downloadedPath, path, PreviousPathOf(path));
    }

    private static ModelFile FileOf(WhisperModel model) => new(PathOf(model), model.Url);

    private const string VadUrl = "https://huggingface.co/sandrohanea/whisper.net/resolve/v4/vad/ggml-silero-v6.2.0.bin";
    private const string FinnishNlpBase = "https://huggingface.co/Finnish-NLP/Finnish-finetuned-whisper-models-ggml-format/resolve/main/";
    private const string SegmentationUrl = "https://huggingface.co/csukuangfj/sherpa-onnx-pyannote-segmentation-3-0/resolve/main/model.onnx";
    private const string EmbeddingFileName = "3dspeaker_speech_campplus_sv_zh_en_16k-common_advanced.onnx";
    private const string EmbeddingUrl = "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/" + EmbeddingFileName;

    /// <summary>The files every transcription needs, in download order.</summary>
    private static readonly IReadOnlyList<ModelFile> RequiredFiles =
        [FileOf(WhisperModels[0]), new(SegmentationPath, SegmentationUrl), new(EmbeddingPath, EmbeddingUrl), new(VadPath, VadUrl)];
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

/// <summary>A model whose replaced version is still on disk; shown to the user as the file name and the size.</summary>
public sealed record PreviousModel(string ModelPath)
{
    public string Name => Path.GetFileName(ModelPath);

    public override string ToString() => $"{Name}, edellinen versio – {new FileInfo(ModelStore.PreviousPathOf(ModelPath)).Length / 1e9:0.00} Gt";
}
