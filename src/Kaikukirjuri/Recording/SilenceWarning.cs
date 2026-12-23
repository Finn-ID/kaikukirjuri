using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Recording;

/// <summary>
/// A warning about a silent track during a recording: about the microphone if no signal at speech level has arrived
/// within 30 seconds of recording, and in a remote meeting about the speakers after 60 seconds. In a room meeting
/// the speakers may be silent for good reason, so no warning is given about them. The time is counted without pauses.
/// </summary>
/// <example>
/// <code>
/// SilenceWarning.For(TimeSpan.FromSeconds(31), microphoneHeard: false, speakersHeard: true, MeetingMode.Remote)
/// // "Mikrofonista ei kuulu ääntä – tarkista laite"
/// </code>
/// </example>
public static class SilenceWarning
{
    /// <summary>Returns the warning for the status line, or null when everything is fine.</summary>
    public static string? For(TimeSpan recorded, bool microphoneHeard, bool speakersHeard, MeetingMode mode)
    {
        var warnings = new List<string>();
        if (!microphoneHeard && recorded >= MicrophoneLimit) warnings.Add(MicrophoneSilent);
        if (mode == MeetingMode.Remote && !speakersHeard && recorded >= SpeakerLimit) warnings.Add(SpeakersSilent);
        return warnings.Count == 0 ? null : string.Join(" · ", warnings);
    }

    /// <summary>Whether a warning returned by <see cref="For"/> says that the microphone is silent.</summary>
    public static bool MentionsMicrophone(string? warning) =>
        warning?.Contains(MicrophoneSilent, StringComparison.Ordinal) == true;

    private static readonly TimeSpan MicrophoneLimit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SpeakerLimit = TimeSpan.FromSeconds(60);
    private const string MicrophoneSilent = "Mikrofonista ei kuulu ääntä – tarkista laite";
    private const string SpeakersSilent = "Kaiuttimista ei kuulu ääntä – tarkista äänilähtö";
}
