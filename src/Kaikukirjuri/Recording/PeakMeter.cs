using System.Runtime.InteropServices;

namespace Kaikukirjuri.Recording;

/// <summary>
/// Keeps track of the highest audio peak since the previous read. Adding comes from the audio thread
/// and reading from the UI thread, so the state is behind a lock.
/// </summary>
/// <example>
/// <code>
/// var meter = new PeakMeter();
/// meter.Add(pcm16);          // audio thread
/// var peak = meter.Take();   // UI thread: highest peak and reset
/// </code>
/// </example>
public sealed class PeakMeter
{
    /// <summary>
    /// Adds the peak (0–1) of a 16-bit PCM buffer and returns it. An empty buffer does not change the state.
    /// </summary>
    public float Add(ReadOnlySpan<byte> pcm16)
    {
        var peak = Peak(pcm16);
        lock (gate) held = Math.Max(held, peak);
        return peak;
    }

    /// <summary>Returns the highest peak since the previous call and resets it.</summary>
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
