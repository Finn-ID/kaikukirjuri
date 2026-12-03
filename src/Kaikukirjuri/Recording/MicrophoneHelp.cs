using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace Kaikukirjuri.Recording;

/// <summary>
/// Help for a microphone that does not work because Windows has not allowed the app to use it. A Store (packaged)
/// install needs its own consent in Windows Settings, and the app cannot tell that cause from an unplugged or busy
/// device, so the suggestion is phrased as a question and shown next to the original error, never instead of it.
/// </summary>
/// <example>
/// <code>
/// var failure = MicrophoneHelp.TryOpenSettings(); // opens Settings → Privacy &amp; security → Microphone; null when it opened
/// </code>
/// </example>
public static class MicrophoneHelp
{
    /// <summary>The suggestion shown with a recording error or a silent-microphone warning.</summary>
    public const string Suggestion =
        "Onko mikrofonin käyttö sallittu? Tarkista Windowsin asetuksista Tietosuoja ja suojaus → Mikrofoni, että mikrofonin käyttö ja Kaikukirjuri ovat päällä.";

    /// <summary>The text of the button that opens the microphone settings.</summary>
    public const string ButtonText = "Avaa mikrofoniasetukset";

    /// <summary>The Settings page "Privacy &amp; security → Microphone".</summary>
    public const string SettingsUri = "ms-settings:privacy-microphone";

    /// <summary>
    /// Opens the microphone privacy page of Windows Settings.
    /// </summary>
    /// <param name="start">Test seam: starts the process; null uses <see cref="Process.Start(ProcessStartInfo)"/>.</param>
    /// <returns>Null when the page was opened, otherwise a sentence saying why it could not be (Windows has no handler for the settings address).</returns>
    public static string? TryOpenSettings(Func<ProcessStartInfo, Process?>? start = null)
    {
        try
        {
            (start ?? Process.Start)(new ProcessStartInfo(SettingsUri) { UseShellExecute = true })?.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            return $"Asetuksia ei voitu avata: {ex.Message}";
        }
    }
}
