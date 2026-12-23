namespace Kaikukirjuri.Transcription;

/// <summary>
/// A result of speaker separation: one continuous speech span and the index of its speaker (0, 1, 2…).
/// <see cref="Confidence"/> is how sure the span is of its own speaker (null = not known); a value close to zero
/// means an uncertain span. See <see cref="SpeakerClustering.Refine"/>.
/// </summary>
public readonly record struct SpeakerSpan(TimeSpan Start, TimeSpan End, int Speaker, double? Confidence = null);
