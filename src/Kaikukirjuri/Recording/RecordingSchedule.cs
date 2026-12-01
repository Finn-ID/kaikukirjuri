using System.Globalization;

namespace Kaikukirjuri.Recording;

/// <summary>
/// Ajastetun nauhoituksen kellonajat. Käyttäjä antaa pelkän kellonajan (esim. "14.30" tai "9:05"), ja se
/// tulkitaan seuraavaksi kyseiseksi hetkeksi annetun ajan jälkeen: mennyt kellonaika siirtyy huomiselle,
/// ja lopetusaika, joka on ennen alkua, siirtyy alkua seuraavalle päivälle.
/// </summary>
/// <example>
/// <code>
/// RecordingSchedule.Next("9.00", new DateTime(2026, 11, 16, 14, 0, 0)) // 17.11.2026 klo 9.00
/// </code>
/// </example>
public static class RecordingSchedule
{
    /// <summary>
    /// Palauttaa kellonajan seuraavan esiintymän ajan <paramref name="after"/> jälkeen, tai null, jos teksti
    /// on tyhjä tai ei ole kellonaika.
    /// </summary>
    public static DateTime? Next(string text, DateTime after)
    {
        if (!TimeOnly.TryParseExact(text.Trim(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            return null;
        var candidate = after.Date + time.ToTimeSpan();
        return candidate > after ? candidate : candidate.AddDays(1);
    }

    /// <summary>Muotoilee ajan tilariville: tänään pelkkä kellonaika, muuten myös päivä.</summary>
    /// <example>
    /// <code>
    /// RecordingSchedule.Format(new DateTime(2026, 11, 17, 9, 0, 0), new DateTime(2026, 11, 16)) // "17.11. klo 9.00"
    /// </code>
    /// </example>
    public static string Format(DateTime time, DateTime today) =>
        time.ToString(time.Date == today.Date ? "H.mm" : "d.M. 'klo' H.mm", CultureInfo.InvariantCulture);

    private static readonly string[] Formats = ["H.mm", "H:mm", "HH.mm", "HH:mm", "%H"];
}
