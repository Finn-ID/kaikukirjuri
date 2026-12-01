namespace Kaikukirjuri.Transcription;

/// <summary>
/// Yksi litteroitu puheenvuoro: aikaväli, puhujan nimi ("Minä", "Puhuja 1"…) ja teksti.
/// </summary>
public sealed record Utterance(TimeSpan Start, TimeSpan End, string Speaker, string Text);
