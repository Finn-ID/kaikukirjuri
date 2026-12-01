using Kaikukirjuri.Transcription;

namespace Kaikukirjuri;

/// <summary>
/// Puhujamääräkentän otsikko ja ohje palaveritilan mukaan. Etäpalaverissa luku ohjaa kaiutinraidan
/// puhujantunnistusta eikä käyttäjää lasketa; neuvotteluhuoneessa se ohjaa mikrofoniraitaa, ja käyttäjä
/// lasketaan mukaan.
/// </summary>
/// <example>
/// <code>
/// SpeakerCountLabel.For(MeetingMode.Room).Caption // "Puhujia huoneessa"
/// </code>
/// </example>
public static class SpeakerCountLabel
{
    /// <summary>Palauttaa kentän otsikon ja työkaluvihjeen.</summary>
    public static (string Caption, string Help) For(MeetingMode mode) => mode switch
    {
        MeetingMode.Room => ("Puhujia huoneessa",
            "Kuinka moni puhuu huoneen mikrofoniin, sinä mukaan lukien. Esim. sinä ja kaksi kollegaa = 3. " +
            "Erottelee huoneen puhujat (Huone 1, Huone 2 …); kaiuttimista kuuluvat tunnistetaan automaattisesti. " +
            "Tyhjä = tunnistetaan automaattisesti." + ExternalFileNote),
        _ => ("Muita puhujia",
            "Etäosallistujat, joiden ääni tulee kaiuttimista; sinua ei lasketa. Esim. kolme muuta Teams-osallistujaa = 3. " +
            "Erottelee kaiuttimien puhujat (Puhuja 1, Puhuja 2 …). Tyhjä = tunnistetaan automaattisesti." + ExternalFileNote),
    };

    private const string ExternalFileNote = " Litteroi tiedosto… -toiminnossa luku koskee kaikkia tiedoston puhujia.";
}
