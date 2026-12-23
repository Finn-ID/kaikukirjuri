namespace Kaikukirjuri.Transcription;

/// <summary>
/// The status message of the speech-to-text stage (Whisper): how large a share of the speech of all tracks has been processed, and an estimate
/// of the time left in the stage. The estimate covers only this stage, because the duration of the speaker separation that may
/// continue after it cannot be measured. The estimate is shown only when enough has been processed, so that loading the model and
/// warming up at the start do not distort it.
/// </summary>
/// <example>
/// <code>
/// TranscriptionProgress.Describe(TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(40), TimeSpan.FromMinutes(2)) // "Litteroi… puhe tekstiksi 25 %, tämä vaihe noin 6 min"
/// </code>
/// </example>
public static class TranscriptionProgress
{
    /// <summary>Processed share 0–1; 1 without speech.</summary>
    public static double Fraction(TimeSpan processed, TimeSpan total) =>
        total <= TimeSpan.Zero ? 1 : Math.Clamp(processed / total, 0, 1);

    /// <summary>The remaining time at the speed so far, or null if there is not enough data yet.</summary>
    public static TimeSpan? Remaining(TimeSpan processed, TimeSpan total, TimeSpan elapsed) =>
        Fraction(processed, total) < MinFractionForEstimate || elapsed < MinElapsedForEstimate || processed <= TimeSpan.Zero
            ? null
            : elapsed * ((total - processed) / processed);

    /// <summary>The status line text with the percentage and, when there is enough data, the remaining duration of the stage.</summary>
    public static string Describe(TimeSpan processed, TimeSpan total, TimeSpan elapsed)
    {
        var text = $"Litteroi… puhe tekstiksi {Math.Floor(Fraction(processed, total) * 100):0} %";
        return Remaining(processed, total, elapsed) is { } remaining ? $"{text}, tämä vaihe {FormatRemaining(remaining)}" : text;
    }

    /// <summary>"alle minuutin" or the minutes rounded up, e.g. "noin 6 min".</summary>
    private static string FormatRemaining(TimeSpan remaining) =>
        remaining < TimeSpan.FromMinutes(1) ? "alle minuutin" : $"noin {(int)Math.Ceiling(remaining.TotalMinutes)} min";

    private const double MinFractionForEstimate = 0.05;
    private static readonly TimeSpan MinElapsedForEstimate = TimeSpan.FromSeconds(15);
}
