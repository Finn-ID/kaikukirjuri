using System.Globalization;
using System.IO;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Tulostiedostojen nimeäminen nauhoituksen alkuajan mukaan ilman olemassa olevien tiedostojen ylikirjoitusta.
/// </summary>
public static class OutputFiles
{
    /// <summary>Esim. "2026-10-20 14-30".</summary>
    public static string BaseName(DateTime startedAt) => startedAt.ToString("yyyy-MM-dd HH-mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// Äänitteen tiedostonimi: alkuaika, valinnainen otsikko ja pääte " nauhoitus.wav".
    /// </summary>
    /// <example>
    /// <code>
    /// RecordingFileName(new DateTime(2026, 10, 30, 10, 0, 0), "Asiakas: Oy A") // "2026-10-30 10-00 Asiakas Oy A nauhoitus.wav"
    /// </code>
    /// </example>
    public static string RecordingFileName(DateTime startedAt, string? title) =>
        SafeTitle(title) is { Length: > 0 } safe ? $"{BaseName(startedAt)} {safe} nauhoitus.wav" : $"{BaseName(startedAt)} nauhoitus.wav";

    /// <summary>
    /// Tekee otsikosta tiedostonimeen kelpaavan: kielletyt merkit korvataan välilyönnillä, peräkkäiset välit
    /// yhdistetään, pituus rajataan ja loppupisteet poistetaan (Windows ei salli pistettä nimen lopussa).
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
    /// Palauttaa polun, jota ei vielä ole: "x.txt", sitten "x (2).txt", "x (3).txt" jne.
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
