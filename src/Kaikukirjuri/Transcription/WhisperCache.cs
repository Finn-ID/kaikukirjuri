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

    /// <summary>Writes the cache file for the recording, replacing an earlier one.</summary>
    public static async Task SaveAsync(string wavPath, IReadOnlyList<Utterance> microphone, IReadOnlyList<Utterance> speakers, CancellationToken ct)
    {
        var cache = new CacheFile(CurrentVersion, [.. microphone.Select(ToSegment)], [.. speakers.Select(ToSegment)]);
        await File.WriteAllTextAsync(PathFor(wavPath), JsonSerializer.Serialize(cache, JsonOptions), ct);
    }

    /// <summary>
    /// Reads the cache of the recording; null when none exists. The utterances carry the neutral speaker label
    /// <paramref name="speaker"/> until the caller assigns speakers.
    /// </summary>
    /// <exception cref="InvalidDataException">The file was written by an incompatible version or is unreadable.</exception>
    public static async Task<CachedTranscription?> LoadAsync(string wavPath, CancellationToken ct, string speaker = TranscriptBuilder.Others)
    {
        var path = PathFor(wavPath);
        if (!File.Exists(path))
            return null;
        var cache = JsonSerializer.Deserialize<CacheFile>(await File.ReadAllTextAsync(path, ct), JsonOptions)
            ?? throw new InvalidDataException($"Whisper cache is empty: {path}");
        if (cache.Version != CurrentVersion)
            throw new InvalidDataException($"Whisper cache {path} has version {cache.Version}, expected {CurrentVersion}.");
        return new CachedTranscription(
            [.. cache.Microphone.Select(s => ToUtterance(s, speaker))],
            [.. cache.Speakers.Select(s => ToUtterance(s, speaker))]);
    }

    private static CachedSegment ToSegment(Utterance utterance) => new(utterance.Start, utterance.End, utterance.Text, null);

    private static Utterance ToUtterance(CachedSegment segment, string speaker) => new(segment.Start, segment.End, speaker, segment.Text);

    private const string Extension = ".whisper.json";
    private const int CurrentVersion = 1;
    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true };

    private sealed record CacheFile(int Version, List<CachedSegment> Microphone, List<CachedSegment> Speakers);
}

/// <summary>
/// One Whisper segment as cached: track-relative timings and text (uncertain words marked as in the transcript).
/// <paramref name="Words"/> is reserved for word or token timings and is null until Whisper is asked for them.
/// </summary>
public sealed record CachedSegment(TimeSpan Start, TimeSpan End, string Text, IReadOnlyList<CachedWord>? Words);

/// <summary>One word with its own timing inside a <see cref="CachedSegment"/>.</summary>
public sealed record CachedWord(TimeSpan Start, TimeSpan End, string Text);

/// <summary>The cached segments of both tracks as utterances.</summary>
public sealed record CachedTranscription(IReadOnlyList<Utterance> Microphone, IReadOnlyList<Utterance> Speakers);
