using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Stores the raw Whisper output of a recording as JSON next to the WAV file, so that speaker separation can be
/// rerun (for experiments or a later "re-separate speakers" feature) without transcribing again. The cache holds
/// the segments of both tracks before hallucination removal, speaker assignment and merging.
/// </summary>
/// <example>
/// <code>
/// await WhisperCache.SaveAsync(wavPath, microphone, speakers, ct);
/// var cached = await WhisperCache.LoadAsync(wavPath, ct); // null when the recording has no cache
/// </code>
/// </example>
public static class WhisperCache
{
    /// <summary>"x nauhoitus.wav" → "x nauhoitus.whisper.json".</summary>
    public static string PathFor(string wavPath) => Path.ChangeExtension(wavPath, Extension);

    /// <summary>
    /// Writes the cache file for the recording, replacing an earlier one. The text goes to a temporary file first, so a
    /// failed or cancelled write neither destroys the earlier cache nor leaves a half-written one or a stray temporary
    /// copy of the transcript behind.
    /// </summary>
    public static async Task SaveAsync(string wavPath, IReadOnlyList<Utterance> microphone, IReadOnlyList<Utterance> speakers, CancellationToken ct)
    {
        var cache = new CacheFile(CurrentVersion, [.. microphone.Select(ToSegment)], [.. speakers.Select(ToSegment)]);
        var path = PathFor(wavPath);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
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
    /// Reads the cache of the recording; null when none exists. The utterances carry the neutral speaker label
    /// <paramref name="speaker"/> until the caller assigns speakers.
    /// </summary>
    /// <exception cref="InvalidDataException">The file was written by an incompatible version or is unreadable. The messages
    /// leave out the file path, because recording names can reveal who met about what.</exception>
    public static async Task<CachedTranscription?> LoadAsync(string wavPath, CancellationToken ct, string speaker = TranscriptBuilder.Others)
    {
        var path = PathFor(wavPath);
        if (!File.Exists(path))
            return null;
        var cache = Parse(await File.ReadAllTextAsync(path, ct));
        if (cache.Version != CurrentVersion)
            throw new InvalidDataException($"The Whisper cache has version {cache.Version}, expected {CurrentVersion}.");
        return new CachedTranscription(
            [.. cache.Microphone.Select(s => ToUtterance(s, speaker))],
            [.. cache.Speakers.Select(s => ToUtterance(s, speaker))]);
    }

    /// <summary>Reads the cache JSON; a truncated or malformed file is an <see cref="InvalidDataException"/>, like any other unusable cache.</summary>
    private static CacheFile Parse(string json)
    {
        try
        {
            var cache = JsonSerializer.Deserialize<CacheFile>(json, JsonOptions);
            return cache is { Microphone: not null, Speakers: not null } ? cache : throw new InvalidDataException("The Whisper cache is empty or incomplete.");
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
    private const int CurrentVersion = 1;
    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true };

    private sealed record CacheFile(int Version, List<CachedSegment> Microphone, List<CachedSegment> Speakers);
}

/// <summary>
/// One Whisper segment as cached: track-relative timings and text (uncertain words marked as in the transcript).
/// <paramref name="Words"/> holds the word timings, or is null for a segment without them (a cache written before word timings existed).
/// </summary>
public sealed record CachedSegment(TimeSpan Start, TimeSpan End, string Text, IReadOnlyList<TimedWord>? Words);

/// <summary>The cached segments of both tracks as utterances.</summary>
public sealed record CachedTranscription(IReadOnlyList<Utterance> Microphone, IReadOnlyList<Utterance> Speakers);
