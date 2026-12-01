namespace Kaikukirjuri.Transcription;

/// <summary>
/// Puhe tekstiksi -vaiheen (Whisper) tilaviesti: käsitellyn puheen osuus kaikkien raitojen puheesta ja arvio
/// vaiheen kestosta. Arvio koskee vain tätä vaihetta, koska sen jälkeen mahdollisesti jatkuvan puhujantunnistuksen
/// kestoa ei voi mitata. Arvio näytetään vasta, kun käsiteltyä on riittävästi, jotta alun mallin lataus ja
/// lämpeneminen eivät vääristä sitä.
/// </summary>
/// <example>
/// <code>
/// TranscriptionProgress.Describe(TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(40), TimeSpan.FromMinutes(2)) // "Litteroi… puhe tekstiksi 25 %, tämä vaihe noin 6 min"
/// </code>
/// </example>
public static class TranscriptionProgress
{
    /// <summary>Käsitelty osuus 0–1; ilman puhetta 1.</summary>
    public static double Fraction(TimeSpan processed, TimeSpan total) =>
        total <= TimeSpan.Zero ? 1 : Math.Clamp(processed / total, 0, 1);

    /// <summary>Jäljellä oleva aika tähänastisen nopeuden mukaan tai null, jos dataa ei vielä ole tarpeeksi.</summary>
    public static TimeSpan? Remaining(TimeSpan processed, TimeSpan total, TimeSpan elapsed) =>
        Fraction(processed, total) < MinFractionForEstimate || elapsed < MinElapsedForEstimate || processed <= TimeSpan.Zero
            ? null
            : elapsed * ((total - processed) / processed);

    /// <summary>Tilariviteksti prosentteineen ja, kun dataa on tarpeeksi, vaiheen jäljellä olevalla kestolla.</summary>
    public static string Describe(TimeSpan processed, TimeSpan total, TimeSpan elapsed)
    {
        var text = $"Litteroi… puhe tekstiksi {Math.Floor(Fraction(processed, total) * 100):0} %";
        return Remaining(processed, total, elapsed) is { } remaining ? $"{text}, tämä vaihe {FormatRemaining(remaining)}" : text;
    }

    /// <summary>"alle minuutin" tai minuutit ylöspäin pyöristettynä, esim. "noin 6 min".</summary>
    private static string FormatRemaining(TimeSpan remaining) =>
        remaining < TimeSpan.FromMinutes(1) ? "alle minuutin" : $"noin {(int)Math.Ceiling(remaining.TotalMinutes)} min";

    private const double MinFractionForEstimate = 0.05;
    private static readonly TimeSpan MinElapsedForEstimate = TimeSpan.FromSeconds(15);
}
