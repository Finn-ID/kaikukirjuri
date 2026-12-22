using System.IO;
using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Recording;

/// <summary>
/// Turns the temporary tracks that a crash or a power cut left behind into a normal recording, so that the meeting is
/// not lost and its audio does not stay in the temporary folder.
/// </summary>
/// <example>
/// <code>
/// foreach (var track in RecordingRecovery.FindInterrupted(Path.GetTempPath()))
///     Console.WriteLine(RecordingRecovery.Save(track, @"C:\Users\x\Kaikukirjuri"));
/// </code>
/// </example>
public static class RecordingRecovery
{
    /// <summary>
    /// The microphone tracks in the folder whose speaker track is there too. Call this before a new recording can
    /// start, because the tracks of a running recording have the same kind of names.
    /// </summary>
    public static List<string> FindInterrupted(string tempFolder) =>
        [.. Directory.EnumerateFiles(tempFolder, "kaikukirjuri-*" + Recorder.MicrophoneSuffix).Where(path => File.Exists(SpeakerTrackOf(path)))];

    /// <summary>
    /// Merges the tracks into a recording named by the time the recording began, and deletes them. Tracks that cannot
    /// be read or merged are left where they are.
    /// </summary>
    /// <returns>The path of the recording, or null when the tracks could not be saved.</returns>
    public static string? Save(string microphoneTrack, string outputFolder)
    {
        var target = OutputFiles.NextFreePath(outputFolder, OutputFiles.RecordingFileName(File.GetCreationTime(microphoneTrack), "palautettu"));
        try
        {
            Recorder.MergeToStereo(microphoneTrack, SpeakerTrackOf(microphoneTrack), target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
        {
            // File.Delete throws when the folder does not exist, for example on a network drive that is not connected.
            if (File.Exists(target)) File.Delete(target);
            return null;
        }
        File.Delete(microphoneTrack);
        File.Delete(SpeakerTrackOf(microphoneTrack));
        return target;
    }

    /// <summary>The speaker track that belongs to the microphone track.</summary>
    private static string SpeakerTrackOf(string microphoneTrack) =>
        microphoneTrack[..^Recorder.MicrophoneSuffix.Length] + Recorder.SpeakerSuffix;
}
