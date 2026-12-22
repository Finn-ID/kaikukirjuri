using System.IO;
using System.Text;

namespace Kaikukirjuri;

/// <summary>
/// Writes a text file in one step: the text goes to a temporary file next to it first and is then swapped in, so a
/// failed or interrupted write leaves the earlier file as it was and no temporary file behind.
/// </summary>
/// <example>
/// <code>
/// AtomicFile.Write(settingsPath, json);
/// AtomicFile.Write(transcriptPath, text, AtomicFile.Utf8WithBom, backupPath: @"C:\x\old version.txt");
/// </code>
/// </example>
internal static class AtomicFile
{
    /// <param name="encoding">UTF-8 without a byte order mark when null.</param>
    /// <param name="backupPath">Where the replaced file is kept; null deletes it. Not used when there is no earlier file.</param>
    /// <exception cref="IOException">The folder or file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file is read-only or the folder is protected.</exception>
    public static void Write(string path, string text, Encoding? encoding = null, string? backupPath = null)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $"{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, text, encoding ?? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (File.Exists(path))
                File.Replace(temporary, path, backupPath);
            else
                File.Move(temporary, path);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>The encoding of transcript files, so that Windows programs recognise the umlauts.</summary>
    public static readonly Encoding Utf8WithBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
}
