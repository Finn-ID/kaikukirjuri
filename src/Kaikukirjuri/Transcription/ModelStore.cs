using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using Microsoft.VisualBasic.FileIO;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Mallitiedostojen sijainnit paikallisessa mallikansiossa ja niiden lataus verkosta.
/// Lataus ja mallipäivitysten tarkistus ovat ainoat verkkoyhteydet, jotka sovellus avaa.
/// </summary>
public static class ModelStore
{
    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kaikukirjuri", "models");

    /// <summary>The default speech model: the current file, or the one of an earlier app version until the current one has been downloaded.</summary>
    public static string WhisperPath => CurrentOrEarlier(PathOf(WhisperModels[0]), EarlierWhisperPath);
    public static string VadPath { get; } = Path.Combine(Folder, "ggml-silero-v6.2.0.bin");
    public static string SegmentationPath { get; } = Path.Combine(Folder, "pyannote-segmentation-3.0.onnx");
    public static string EmbeddingPath { get; } = Path.Combine(Folder, EmbeddingFileName);

    /// <summary>Valittavissa olevat Whisper-mallit; ensimmäinen on oletus.</summary>
    public static IReadOnlyList<WhisperModel> WhisperModels { get; } =
    [
        new("large-v3-turbo (oletus, nopein)", "ggml-large-v3-turbo-q8_0.bin", "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-large-v3-turbo-q8_0.bin", 0.9),
        new("Finnish-NLP large-v3 (suomeksi jatkokoulutettu, hidas)", "ggml-model-fi-large-v3.bin", FinnishNlpBase + "ggml-model-fi-large-v3.bin", 3.1),
        new("Finnish-NLP medium (kevyempi suomimalli)", "ggml-model-fi-medium.bin", FinnishNlpBase + "ggml-model-fi-medium.bin", 1.5),
        new("large-v3 (alkuperäinen täysikokoinen)", "ggml-large-v3.bin", "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-large-v3.bin", 3.1),
        new("large-v3-turbo (aiempi oletus, isompi tiedosto)", EarlierWhisperFileName, "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/" + EarlierWhisperFileName, 1.6),
    ];

    public static string PathOf(WhisperModel model) => Path.Combine(Folder, model.FileName);

    /// <summary>Katalogin malli polun perusteella; null = oletus; tuntematon polku (oma tiedosto) → null-tulos.</summary>
    public static WhisperModel? FindWhisperModel(string? path) =>
        path is null ? WhisperModels[0] : WhisperModels.FirstOrDefault(m => string.Equals(PathOf(m), path, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether everything a transcription needs is on disk, the speech model possibly from an earlier app version.</summary>
    public static bool AllPresent() => File.Exists(WhisperPath) && RequiredFiles.Skip(1).All(file => File.Exists(file.Path));

    /// <summary>Whether nothing is left to download.</summary>
    public static bool UpToDate() => RequiredFiles.All(file => File.Exists(file.Path));

    /// <summary>Picks the current file, unless only the earlier one exists.</summary>
    internal static string CurrentOrEarlier(string current, string earlier) =>
        File.Exists(current) || !File.Exists(earlier) ? current : earlier;

    /// <summary>
    /// Downloads a speech model of the menu if it is missing, and returns the path to use. For the default model the file of
    /// an earlier app version is enough: the download at start fetches the current one, and a second download would fail.
    /// </summary>
    public static async Task<string> EnsureWhisperModelAsync(WhisperModel model, IProgress<(string File, double Fraction)> progress, CancellationToken ct)
    {
        if (model == WhisperModels[0] && File.Exists(WhisperPath)) return WhisperPath;
        Directory.CreateDirectory(Folder);
        using var http = new HttpClient();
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
        using var http = new HttpClient();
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
        using var http = new HttpClient();
        await DownloadAsync(http, model, ModelUpdates.FetchSha256Async, progress, ct);
    }

    /// <summary>
    /// The files in the model folder that the app does not use: replaced versions of the models, and speech models from
    /// the menu other than the default and the chosen one. Files that the app does not know are never listed. The default
    /// speech model of earlier app versions counts as replaced by the current default.
    /// </summary>
    /// <param name="chosenPath">The speech model in the settings; null means the default.</param>
    public static IReadOnlyList<UnusedModel> UnusedModels(string? chosenPath) =>
        UnusedModelsOf(UpdatableModels().Select(m => m.Path), WhisperModels.Skip(1).Select(PathOf), chosenPath ?? WhisperPath)
            .Select(m => m.Path == EarlierWhisperPath ? m with { ReplacedBy = PathOf(WhisperModels[0]) } : m).ToList();

    /// <summary>The unused files among the given ones, see <see cref="UnusedModels"/>.</summary>
    /// <param name="updatable">Models that may have a replaced version next to them.</param>
    /// <param name="optional">Models that are needed only when one of them is <paramref name="inUse"/>. A replaced version
    /// of one is listed even when the model itself has been removed.</param>
    internal static IReadOnlyList<UnusedModel> UnusedModelsOf(IEnumerable<string> updatable, IEnumerable<string> optional, string inUse) =>
    [
        .. updatable.Union(optional).Where(path => File.Exists(PreviousPathOf(path))).Select(path => new UnusedModel(PreviousPathOf(path), path)),
        .. optional.Where(path => File.Exists(path) && !IsSameFile(path, inUse)).Select(path => new UnusedModel(path, null)),
    ];

    /// <summary>
    /// The first replaced version that the app may suggest removing: the version that replaced it has been on this
    /// computer for <see cref="TrialPeriod"/>, so the user has had time to notice if the text got worse, and the user has
    /// not chosen to keep the file. Null when there is nothing to suggest.
    /// </summary>
    /// <param name="keptFiles">File names that the user has chosen to keep.</param>
    public static UnusedModel? SuggestedForRemoval(IEnumerable<UnusedModel> unused, IReadOnlyCollection<string> keptFiles, DateTime nowUtc) =>
        unused.FirstOrDefault(model => model.ReplacedBy is { } replacedBy && !keptFiles.Contains(model.FileName)
            && File.Exists(replacedBy) && File.GetLastWriteTimeUtc(replacedBy) <= nowUtc - TrialPeriod);

    /// <summary>
    /// Moves an unused model to the Recycle Bin. When the file does not fit there, Windows asks before deleting it for
    /// good. The checksum of a replaced version stays, so that a version the user has gone back from is not offered again.
    /// </summary>
    /// <returns>False when the user answered no to Windows, and the file is still there.</returns>
    /// <exception cref="IOException">The file is in use.</exception>
    public static Task<bool> MoveToRecycleBinAsync(UnusedModel model, CancellationToken ct) =>
        RemoveAsync(model, path => FileSystem.DeleteFile(path, UIOption.AllDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing), ct);

    /// <summary>Removes an unused model with <paramref name="delete"/>, which may leave the file in place.</summary>
    internal static async Task<bool> RemoveAsync(UnusedModel model, Action<string> delete, CancellationToken ct)
    {
        if (model.CanRestore) await ModelUpdates.TryLocalSha256Async(model.Path, ct);
        delete(model.Path);
        if (File.Exists(model.Path)) return false;
        if (!model.CanRestore) File.Delete(Sha256PathOf(model.Path));
        return true;
    }

    /// <summary>
    /// Swaps a model with its replaced version. The version that was in use becomes the replaced one, so a second call
    /// undoes the first. When the model itself has been removed, the replaced version takes its place. The checksums are
    /// deleted before the swap, because a crash in the middle must not leave a wrong one; they are calculated again when
    /// they are needed. The time of the restored file is set to now, so that its trial period starts again, see
    /// <see cref="SuggestedForRemoval"/>.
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
        if (File.Exists(path))
        {
            File.Replace(previous, path, rejected);
            File.Move(rejected, previous);
        }
        else
            File.Move(previous, path);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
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
    /// An update is refused while a replaced version is kept, because the swap would delete it without asking the user.
    /// </summary>
    /// <param name="fetchSha256">Returns the SHA-256 published for an address, or null when there is none.</param>
    /// <exception cref="InvalidDataException">The file does not match the published SHA-256; an earlier model stays in use.</exception>
    /// <exception cref="IOException">The user has to remove the replaced version first, or the download failed.</exception>
    internal static async Task DownloadAsync(HttpClient http, ModelFile file, Func<string, CancellationToken, Task<string?>> fetchSha256, IProgress<(string, double)> progress, CancellationToken ct)
    {
        if (File.Exists(file.Path) && File.Exists(PreviousPathOf(file.Path)))
            throw new IOException($"Poista ensin mallin {Path.GetFileName(file.Path)} edellinen versio asetusten kohdasta Käyttämättömät mallit");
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
        while ((read = await ReadOrGiveUpAsync(source, buffer, StallLimit, ct)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), ct);
            hash.AppendData(buffer, 0, read);
            done += read;
            progress.Report((Path.GetFileName(file.Path), total > 0 ? (double)done / total : -1));
        }
        // Without this a power cut soon after the download could leave a model full of zeros next to a checksum that says it is fine.
        await Task.Run(() => target.Flush(flushToDisk: true), ct);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>
    /// Reads the next piece of a download. A connection that sends nothing for <paramref name="limit"/> counts as broken,
    /// because it would otherwise keep the download waiting for ever.
    /// </summary>
    /// <exception cref="IOException">Nothing arrived within the limit.</exception>
    internal static async Task<int> ReadOrGiveUpAsync(Stream source, byte[] buffer, TimeSpan limit, CancellationToken ct)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stall.CancelAfter(limit);
        try
        {
            return await source.ReadAsync(buffer, stall.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new IOException("Lataus pysähtyi, tarkista verkkoyhteys");
        }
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

    /// <summary>
    /// Whether two paths lead to the same file. A file with the same name, size and time counts as the same, because the
    /// folder can also be reached through a link, which gives it another path.
    /// </summary>
    private static bool IsSameFile(string path, string other)
    {
        if (string.Equals(path, other, StringComparison.OrdinalIgnoreCase)) return true;
        var (a, b) = (new FileInfo(path), new FileInfo(other));
        return string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase) && b.Exists && a.Length == b.Length && a.LastWriteTimeUtc == b.LastWriteTimeUtc;
    }

    private static readonly TimeSpan StallLimit = TimeSpan.FromMinutes(1);

    /// <summary>How long a new model is used before the app suggests removing the one it replaced.</summary>
    internal static readonly TimeSpan TrialPeriod = TimeSpan.FromDays(14);

    private const string EarlierWhisperFileName = "ggml-large-v3-turbo.bin";
    private static readonly string EarlierWhisperPath = Path.Combine(Folder, EarlierWhisperFileName);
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

/// <summary>
/// A model file that the app does not use, and the model that has replaced it, or null when nothing has. Shown to the user
/// as the name and the size.
/// </summary>
public sealed record UnusedModel(string Path, string? ReplacedBy)
{
    public string FileName => System.IO.Path.GetFileName(Path);

    /// <summary>Whether the file is an earlier version of <see cref="ReplacedBy"/> and can take its place again.</summary>
    public bool CanRestore => ReplacedBy is not null && Path == ModelStore.PreviousPathOf(ReplacedBy);

    /// <summary>For example "ggml-large-v3.bin (3,10 Gt)" or "ggml-large-v3.bin, edellinen versio (3,10 Gt)".</summary>
    public override string ToString() =>
        $"{(CanRestore ? System.IO.Path.GetFileName(ReplacedBy) + ", edellinen versio" : FileName)} ({new FileInfo(Path).Length / 1e9:0.00} Gt)";
}
