using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Stores the raw Whisper output of a recording as JSON in the app's own cache folder, so that speaker separation can
/// be rerun (for experiments or "re-separate speakers") without transcribing again. The cache holds the segments of
/// both tracks before hallucination removal, speaker assignment and merging, and the meeting mode, so that a reload
/// labels the tracks exactly as the original run did. Each cache file is named by a hash of the full path of the audio
/// file, so recordings with the same name stem ("palaveri.mp3", "palaveri.wav") never share one, and the path is also
/// stored in the file and checked on loading. A cache lives only while its transcript is open in the app: it is deleted when the transcript is replaced or the app closes (<see cref="Delete"/>), and whatever a crash left behind is deleted at the next start (<see cref="DeleteAll"/>).
/// </summary>
/// <example>
/// <code>
/// await WhisperCache.SaveAsync(wavPath, MeetingMode.Remote, microphone, speakers, ct);
/// var cached = await WhisperCache.LoadAsync(wavPath, ct); // null when the recording has no cache
/// </code>
/// </example>
public static class WhisperCache
{
    /// <summary>The cache folder, <c>%LOCALAPPDATA%\Kaikukirjuri\cache</c>, next to the models and the settings.</summary>
    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kaikukirjuri", "cache");

    /// <summary>
    /// The cache key of an audio file: the SHA-256 of its full path, with relative parts resolved and the case ignored
    /// (Windows paths are case-insensitive), as lowercase hexadecimal.
    /// </summary>
    /// <example>
    /// <code>
    /// KeyOf(@"C:\Meetings\a.wav") == KeyOf(@"c:\meetings\.\A.WAV") // true
    /// </code>
    /// </example>
    public static string KeyOf(string audioPath) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(audioPath).ToUpperInvariant())));

    /// <summary>The cache file of the audio file in <paramref name="folder"/> (the app's cache folder by default): "&lt;key&gt;.whisper.json".</summary>
    public static string PathFor(string audioPath, string? folder = null) => Path.Combine(folder ?? Folder, KeyOf(audioPath) + Extension);

    /// <summary>Whether the audio file has a cache file; it may still turn out unreadable when loaded.</summary>
    public static bool Exists(string audioPath, string? folder = null) => File.Exists(PathFor(audioPath, folder));

    /// <summary>
    /// Writes the cache file for the recording, replacing an earlier one. The text goes to a temporary file first, so a
    /// failed or cancelled write neither destroys the earlier cache nor leaves a half-written one or a stray temporary
    /// copy of the transcript behind.
    /// </summary>
    /// <param name="mode">The meeting mode of the run; it decides how the microphone track is labeled when the cache is loaded.</param>
    public static async Task SaveAsync(string audioPath, MeetingMode mode, IReadOnlyList<Utterance> microphone, IReadOnlyList<Utterance> speakers, CancellationToken ct, string? folder = null)
    {
        var cache = new CacheFile(CurrentVersion, Path.GetFullPath(audioPath), mode, [.. microphone.Select(ToSegment)], [.. speakers.Select(ToSegment)]);
        var path = PathFor(audioPath, folder);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(cache, JsonOptions), ct);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>
    /// Reads the cache of the audio file; null when none exists. The microphone utterances carry the label of the
    /// cached meeting mode ("Minä" or "Huone") and the speaker utterances the neutral label "Muut" until the caller
    /// assigns speakers.
    /// </summary>
    /// <exception cref="InvalidDataException">The file was written by an incompatible version, is unreadable, or belongs to
    /// another audio file. The messages leave out the file path, because recording names can reveal who met about what.</exception>
    public static async Task<CachedTranscription?> LoadAsync(string audioPath, CancellationToken ct, string? folder = null)
    {
        var path = PathFor(audioPath, folder);
        if (!File.Exists(path))
            return null;
        var cache = Parse(await File.ReadAllTextAsync(path, ct));
        if (cache.Version != CurrentVersion)
            throw new InvalidDataException($"The Whisper cache has version {cache.Version}, expected {CurrentVersion}.");
        if (!string.Equals(cache.Source, Path.GetFullPath(audioPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The Whisper cache belongs to another recording.");
        var microphoneLabel = TranscriptBuilder.MicrophoneLabel(cache.Mode);
        return new CachedTranscription(
            cache.Mode,
            [.. cache.Microphone.Select(s => ToUtterance(s, microphoneLabel))],
            [.. cache.Speakers.Select(s => ToUtterance(s, TranscriptBuilder.Others))]);
    }

    /// <summary>
    /// Deletes the cache of the audio file, unless it is the cache of <paramref name="keptAudioPath"/> (the recording
    /// whose transcript stays on screen). Nothing happens when <paramref name="audioPath"/> is null or has no cache. A
    /// file that cannot be deleted (in use, no permission) is reported to the trace log without its name and left for
    /// the next start.
    /// </summary>
    /// <example>
    /// <code>
    /// WhisperCache.Delete(previousWav, keptAudioPath: newWav); // a new transcript replaced the previous one
    /// WhisperCache.Delete(shownWav);                           // the app is closing
    /// </code>
    /// </example>
    /// <returns>True when a cache file was deleted.</returns>
    public static bool Delete(string? audioPath, string? keptAudioPath = null, string? folder = null)
    {
        if (audioPath is null || (keptAudioPath is not null && KeyOf(audioPath) == KeyOf(keptAudioPath)))
            return false;
        return TryDelete(PathFor(audioPath, folder));
    }

    /// <summary>
    /// Deletes the leftovers of an earlier run at startup with <see cref="DeleteAll"/>, unless another instance of the
    /// app is running: the cache folder is shared by all instances, and the other one may still need its cache to
    /// separate speakers again or to move text between speakers.
    /// </summary>
    /// <param name="anotherInstanceIsRunning">Tells whether another instance of the app is running right now.</param>
    /// <returns>The number of files deleted; 0 when another instance is running.</returns>
    public static int DeleteLeftovers(Func<bool> anotherInstanceIsRunning, string? folder = null) =>
        anotherInstanceIsRunning() ? 0 : DeleteAll(folder);

    /// <summary>
    /// Deletes every file in the cache folder, because a cache is only needed while its transcript is open in the app:
    /// what is left at the next start is a leftover of a crash or of a transcript that was never closed properly,
    /// including temporary copies of a write that was cut short. Only the folder itself is touched, not subfolders.
    /// A file that cannot be deleted is left for the next start, so one stuck file does not keep the others from being
    /// deleted. A missing folder is not an error.
    /// </summary>
    /// <returns>The number of files deleted.</returns>
    public static int DeleteAll(string? folder = null)
    {
        folder ??= Folder;
        return Directory.Exists(folder) ? Directory.EnumerateFiles(folder).Count(TryDelete) : 0;
    }

    /// <summary>Deletes the file; false when it does not exist or could not be deleted (the failure is traced without the file name).</summary>
    private static bool TryDelete(string file)
    {
        try
        {
            if (!File.Exists(file))
                return false;
            File.Delete(file);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"A Whisper cache file could not be deleted: {e.GetType().Name}");
            return false;
        }
    }

    /// <summary>Reads the cache JSON; a truncated or malformed file is an <see cref="InvalidDataException"/>, like any other unusable cache.</summary>
    private static CacheFile Parse(string json)
    {
        try
        {
            var cache = JsonSerializer.Deserialize<CacheFile>(json, JsonOptions);
            return cache is { Source: not null, Microphone: not null, Speakers: not null } ? cache : throw new InvalidDataException("The Whisper cache is empty or incomplete.");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("The Whisper cache is unreadable.", e);
        }
    }

    /// <summary>The cached form of an utterance; its speaker is not stored.</summary>
    private static CachedSegment ToSegment(Utterance utterance) => new(utterance.Start, utterance.End, utterance.Text, utterance.Words);

    /// <summary>The utterance of a cached segment under the given neutral speaker label.</summary>
    private static Utterance ToUtterance(CachedSegment segment, string speaker) => new(segment.Start, segment.End, speaker, segment.Text, segment.Words);

    private const string Extension = ".whisper.json";
    private const int CurrentVersion = 2;
    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true };

    private sealed record CacheFile(int Version, string Source, MeetingMode Mode, List<CachedSegment> Microphone, List<CachedSegment> Speakers);
}

/// <summary>
/// One Whisper segment as cached: track-relative timings and text (uncertain words marked as in the transcript).
/// <paramref name="Words"/> holds the word timings, or is null for a segment without them (a cache written before word timings existed).
/// </summary>
public sealed record CachedSegment(TimeSpan Start, TimeSpan End, string Text, IReadOnlyList<TimedWord>? Words);

/// <summary>The cached segments of both tracks as utterances, and the meeting mode of the run that produced them.</summary>
public sealed record CachedTranscription(MeetingMode Mode, IReadOnlyList<Utterance> Microphone, IReadOnlyList<Utterance> Speakers);
