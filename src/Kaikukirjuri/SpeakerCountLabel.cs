using Kaikukirjuri.Transcription;

namespace Kaikukirjuri;

/// <summary>
/// Puhujamääräkentän otsikko ja ohje palaveritilan mukaan. Luku on puhujien enimmäismäärä: etäpalaverissa se
/// rajaa kaiutinraidan puhujantunnistusta eikä käyttäjää lasketa; neuvotteluhuoneessa se rajaa mikrofoniraitaa,
/// ja käyttäjä lasketaan mukaan. Tyhjä kenttä johdetaan osallistujaluettelosta.
/// </summary>
/// <example>
/// <code>
/// SpeakerCountLabel.For(MeetingMode.Room).Caption // "Puhujia huoneessa enintään"
/// </code>
/// </example>
public static class SpeakerCountLabel
{
    /// <summary>Palauttaa kentän otsikon ja työkaluvihjeen.</summary>
    public static (string Caption, string Help) For(MeetingMode mode) => mode switch
    {
        MeetingMode.Room => ("Puhujia huoneessa enintään",
            "Enintään kuinka moni puhuu huoneen mikrofoniin, sinä mukaan lukien. Esim. sinä ja kaksi kollegaa = 3. " +
            "Erottelee huoneen puhujat (Huone 1, Huone 2 …) enintään tämän verran, vähemmänkin jos ääniä on vähemmän; " +
            "kaiuttimista kuuluvat tunnistetaan automaattisesti. " + EmptyFieldNote("sinä mukaan lukien") + ExternalFileNote),
        _ => ("Muita puhujia enintään",
            "Enintään kuinka monta etäosallistujaa, joiden ääni tulee kaiuttimista; sinua ei lasketa. Esim. kolme muuta Teams-osallistujaa = 3. " +
            "Erottelee kaiuttimien puhujat (Puhuja 1, Puhuja 2 …) enintään tämän verran, vähemmänkin jos ääniä on vähemmän. " +
            EmptyFieldNote("sinua ei lasketa") + ExternalFileNote),
    };

    private static string EmptyFieldNote(string userRule) =>
        "Liian pieni luku yhdistää eri puhujia yhdeksi. " +
        $"Tyhjä = enimmäismäärä lasketaan osallistujaluettelosta ({userRule}); ilman luetteloakin puhujat tunnistetaan automaattisesti.";

    private const string ExternalFileNote = " Litteroi tiedosto… -toiminnossa luku koskee kaikkia tiedoston puhujia.";
}
