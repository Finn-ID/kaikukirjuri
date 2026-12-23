using System.IO;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Saves a transcript the user has edited in the view (renamed speakers, a line moved to another speaker) over its file.
/// </summary>
/// <example>
/// <code>
/// var backup = TranscriptFile.Write(@"C:\Users\x\Kaikukirjuri\2026-10-20 14-30 litterointi.txt", text, shownBefore);
/// </code>
/// </example>
public static class TranscriptFile
{
    /// <summary>
    /// Writes the text without its view-only marks (see <see cref="UncertainWords.Clean"/>) as UTF-8 with a byte order
    /// mark, replacing the file in one step: the text goes to a temporary file next to it first and is then swapped
    /// in, so a failed write leaves the earlier file untouched and no temporary file behind. A file that has been
    /// deleted is simply written again.
    /// If the file no longer holds what the app last wrote (<paramref name="expected"/>), the user has edited it
    /// elsewhere, for example in Notepad; that version is kept next to the file as a backup, see <see cref="BackupPath"/>,
    /// instead of being lost.
    /// </summary>
    /// <param name="expected">The view text the file was last written from, before the edit that is being saved.</param>
    /// <returns>The path of the backup holding the user's own version of the file, or null when nothing needed saving.</returns>
    /// <exception cref="IOException">The folder or file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file is read-only or the folder is protected.</exception>
    public static string? Write(string path, string text, string expected)
    {
        var backup = File.Exists(path) && File.ReadAllText(path) != UncertainWords.Clean(expected) ? BackupPath(path) : null;
        AtomicFile.Write(path, UncertainWords.Clean(text), AtomicFile.Utf8WithBom, backup);
        return backup;
    }

    /// <summary>
    /// Tries again to save a view text that could not be saved: over its own file if it has one, and otherwise, or if
    /// that fails too, as a new file in the folders of a finished transcription.
    /// </summary>
    /// <param name="path">The file of the text, or null when it has none.</param>
    /// <param name="expected">See <see cref="Write"/>.</param>
    /// <returns>The path of the file that has the text now, or null when it still could not be saved.</returns>
    internal static string? SaveAgain(string? path, string text, string expected, string audioPath, TranscriptionOptions options)
    {
        try
        {
            if (path is not null) Write(path, text, expected);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            path = null;
        }
        return path ?? TranscriptionJob.Write(audioPath, options, text, new Progress<string>(), CancellationToken.None).Path;
    }

    /// <summary>
    /// The path for keeping the file being replaced: "x litterointi.txt" gives "x litterointi (ennen erottelua).txt",
    /// or "(2)" and so on when that exists, so an earlier backup is never overwritten.
    /// </summary>
    internal static string BackupPath(string transcriptPath) =>
        OutputFiles.NextFreePath(Path.GetDirectoryName(transcriptPath)!, $"{Path.GetFileNameWithoutExtension(transcriptPath)} (ennen erottelua){Path.GetExtension(transcriptPath)}");
}
