namespace Kaikukirjuri.Transcription;

/// <summary>
/// Yksi litteroitu puheenvuoro: aikaväli, puhujan nimi ("Minä", "Puhuja 1"…) ja teksti.
/// <paramref name="Words"/> are the timed words of <paramref name="Text"/> when Whisper gave word timings (null
/// otherwise); speaker assignment uses them to split a segment at speaker changes and then drops them.
/// <paramref name="Confidence"/> is how clearly the diarization put the utterance under its speaker (the speech-weighted
/// mean of the <see cref="SpeakerSpan.Confidence"/> of the turns it falls in), or null when unknown.
/// </summary>
public sealed record Utterance(TimeSpan Start, TimeSpan End, string Speaker, string Text, IReadOnlyList<TimedWord>? Words = null, double? Confidence = null);

/// <summary>
/// One word of an utterance with its own track-relative timing. The text is a whitespace-delimited piece of the
/// utterance text, including any uncertainty marks and attached punctuation.
/// </summary>
public sealed record TimedWord(TimeSpan Start, TimeSpan End, string Text);
