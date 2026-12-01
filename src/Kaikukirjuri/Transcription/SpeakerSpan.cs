namespace Kaikukirjuri.Transcription;

/// <summary>
/// Puhujantunnistuksen tulos: yksi yhtäjaksoinen puhejakso ja sen puhujan indeksi (0, 1, 2…).
/// </summary>
public readonly record struct SpeakerSpan(TimeSpan Start, TimeSpan End, int Speaker);
