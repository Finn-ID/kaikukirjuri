using System.IO;
using System.Text.Json;

namespace Kaikukirjuri;

/// <summary>
/// Käyttäjän asetukset: tallennuskansio, viimeksi valitut äänilaitteet, palaveritila ja valinnainen oma Whisper-malli.
/// Tallennetaan JSON-tiedostona; puuttuva, rikkinäinen tai lukittu tiedosto antaa oletukset, jotta sovellus
/// käynnistyy aina.
/// </summary>
public sealed class Settings
{
    public string OutputFolder
    {
        get;
        set => field = string.IsNullOrWhiteSpace(value) ? DefaultOutputFolder : value;
    } = DefaultOutputFolder;

    public string? MicrophoneId { get; set; }
    public string? OutputId { get; set; }
    public string? WhisperModelPath { get; set; }

    /// <summary>Names of unused model files that the user has chosen to keep; the app does not suggest removing them.</summary>
    public List<string> KeptModelFiles { get; set; } = [];

    /// <summary>Nimet ja termit, jotka annetaan Whisperille vihjeeksi (esim. "Finn-ID, Matti Meikäläinen, WAV").</summary>
    public string? Vocabulary { get; set; }

    /// <summary>
    /// Viimeksi annettu puhujamäärä; null = tunnistetaan automaattisesti. Etäpalaverissa kaiuttimista kuuluvat
    /// puhujat ilman käyttäjää, neuvotteluhuoneessa mikrofoniin puhuvat käyttäjä mukaan lukien.
    /// </summary>
    public int? SpeakerCount { get; set; }

    /// <summary>Etäpalaveri (oletus) tai neuvotteluhuone, jossa myös mikrofoniraidan puhujat erotellaan.</summary>
    public Transcription.MeetingMode MeetingMode { get; set; }

    /// <summary>Koko käyttöliittymä näkyvissä; oletuksena sovellus avautuu yksinkertaiseen näkymään.</summary>
    public bool ExpandedView { get; set; }

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kaikukirjuri", "settings.json");

    public static Settings Load(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new() : new();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    /// <summary>Kirjoittaa asetukset; IOException nousee kutsujalle, joka kertoo sen käyttäjälle.</summary>
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFile.Write(path, JsonSerializer.Serialize(this, JsonOptions));
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly string DefaultOutputFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Kaikukirjuri");
}
