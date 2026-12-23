namespace Kaikukirjuri.Transcription;

/// <summary>
/// A result of speaker separation: one continuous speech span and the index of its speaker (0, 1, 2…).
/// <see cref="Confidence"/> is how certain the speaker of the span is (null = not known); a value close to zero
/// means an uncertain speaker. See <see cref="SpeakerClustering.Refine"/>.
/// </summary>
public readonly record struct SpeakerSpan(TimeSpan Start, TimeSpan End, int Speaker, double? Confidence = null);
