using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Recording;

/// <summary>
/// Huomautus mykästä raidasta nauhoituksen aikana: mikrofonista, jos puhetasoista signaalia ei ole tullut
/// 30 sekunnin nauhoituksen aikana, ja etäpalaverissa kaiuttimista 60 sekunnin jälkeen. Neuvotteluhuoneessa
/// kaiuttimet voivat olla aiheesta hiljaa, joten niistä ei varoiteta. Aika lasketaan ilman taukoja.
/// </summary>
/// <example>
/// <code>
/// SilenceWarning.For(TimeSpan.FromSeconds(31), microphoneHeard: false, speakersHeard: true, MeetingMode.Remote)
/// // "Mikrofonista ei kuulu ääntä – tarkista laite"
/// </code>
/// </example>
public static class SilenceWarning
{
    /// <summary>Palauttaa huomautuksen tilariville tai null, kun kaikki on kunnossa.</summary>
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
