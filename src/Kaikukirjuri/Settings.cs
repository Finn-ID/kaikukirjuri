using System.IO;
using System.Text.Json;

namespace Kaikukirjuri;

/// <summary>
/// The user's settings: output folder, last chosen audio devices, meeting mode and optionally the user's own Whisper model.
/// Saved as a JSON file; a missing, broken or locked file gives the defaults, so that the application
/// always starts.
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

    /// <summary>Names and terms given to Whisper as a prompt (e.g. "Finn-ID, Matti Meikäläinen, WAV").</summary>
    public string? Vocabulary { get; set; }

    /// <summary>
    /// The last given speaker count; null = detected automatically. In a remote meeting the people heard from the speakers
    /// without the user, in a room meeting those speaking into the microphone including the user.
    /// </summary>
    public int? SpeakerCount { get; set; }

    /// <summary>Remote meeting (default) or room meeting, in which the speakers of the microphone track are separated too.</summary>
    public Transcription.MeetingMode MeetingMode { get; set; }

    /// <summary>The whole user interface visible; by default the application opens in the simple view.</summary>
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

    /// <summary>Writes the settings; an IOException goes up to the caller, which reports it to the user.</summary>
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFile.Write(path, JsonSerializer.Serialize(this, JsonOptions));
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly string DefaultOutputFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Kaikukirjuri");
}
