using System.Runtime.InteropServices;

namespace Kaikukirjuri.Recording;

/// <summary>
/// Pitää kirjaa suurimmasta äänihuipusta edellisestä lukukerrasta lähtien. Lisäys tulee äänisäikeeltä
/// ja luku käyttöliittymäsäikeeltä, joten tila on lukon takana.
/// </summary>
/// <example>
/// <code>
/// var meter = new PeakMeter();
/// meter.Add(pcm16);          // äänisäie
/// var peak = meter.Take();   // UI-säie: suurin huippu ja nollaus
/// </code>
/// </example>
public sealed class PeakMeter
{
    /// <summary>
    /// Lisää 16-bittisen PCM-puskurin huipun (0–1) ja palauttaa sen. Tyhjä puskuri ei muuta tilaa.
    /// </summary>
    public float Add(ReadOnlySpan<byte> pcm16)
    {
        var peak = Peak(pcm16);
        lock (gate) held = Math.Max(held, peak);
        return peak;
    }

    /// <summary>Palauttaa suurimman huipun edellisestä kutsusta ja nollaa sen.</summary>
    public float Take()
    {
        lock (gate)
        {
            var peak = held;
            held = 0;
            return peak;
        }
    }

    private static float Peak(ReadOnlySpan<byte> pcm16)
    {
        var peak = 0;
        foreach (var sample in MemoryMarshal.Cast<byte, short>(pcm16))
            peak = Math.Max(peak, Math.Abs((int)sample));
        return peak / 32768f;
    }

    private readonly object gate = new();
    private float held;
}
