using System.Globalization;
using System.IO;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Naming the output files by the start time of the recording without overwriting existing files.
/// </summary>
public static class OutputFiles
{
    /// <summary>E.g. "2026-10-20 14-30".</summary>
    public static string BaseName(DateTime startedAt) => startedAt.ToString("yyyy-MM-dd HH-mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// The file name of a recording: start time, optional title and the ending " nauhoitus.wav".
    /// </summary>
    /// <example>
    /// <code>
    /// RecordingFileName(new DateTime(2026, 10, 30, 10, 0, 0), "Asiakas: Oy A") // "2026-10-30 10-00 Asiakas Oy A nauhoitus.wav"
    /// </code>
    /// </example>
    public static string RecordingFileName(DateTime startedAt, string? title) =>
        SafeTitle(title) is { Length: > 0 } safe ? $"{BaseName(startedAt)} {safe} nauhoitus.wav" : $"{BaseName(startedAt)} nauhoitus.wav";

    /// <summary>
    /// Makes a title valid for a file name: forbidden characters are replaced with a space, consecutive spaces are
    /// joined, the length is limited and trailing dots are removed (Windows does not allow a dot at the end of a name).
    /// </summary>
    /// <example>
    /// <code>
    /// SafeTitle(" Projekti/Kick-off? ") // "Projekti Kick-off"
    /// </code>
    /// </example>
    public static string SafeTitle(string? title)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = string.Join(' ', new string([.. (title ?? "").Select(c => invalid.Contains(c) ? ' ' : c)])
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return (cleaned.Length > MaxTitleLength ? cleaned[..MaxTitleLength] : cleaned).TrimEnd(' ', '.');
    }

    /// <summary>
    /// Returns a path that does not exist yet: "x.txt", then "x (2).txt", "x (3).txt" and so on.
    /// </summary>
    public static string NextFreePath(string folder, string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        var path = Path.Combine(folder, fileName);
        for (var n = 2; File.Exists(path); n++)
            path = Path.Combine(folder, $"{stem} ({n}){extension}");
        return path;
    }

    private const int MaxTitleLength = 60;
}
