namespace Kaikukirjuri.Transcription;

/// <summary>
/// Puhujantunnistuksen tulos: yksi yhtäjaksoinen puhejakso ja sen puhujan indeksi (0, 1, 2…).
/// <see cref="Confidence"/> on jakson varmuus omasta puhujastaan (null = ei tiedossa); lähellä nollaa oleva arvo
/// tarkoittaa epävarmaa jaksoa. Katso <see cref="SpeakerClustering.Refine"/>.
/// </summary>
public readonly record struct SpeakerSpan(TimeSpan Start, TimeSpan End, int Speaker, double? Confidence = null);
