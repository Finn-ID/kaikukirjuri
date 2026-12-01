using Kaikukirjuri.Recording;

namespace Kaikukirjuri.Tests;

public class PeakMeterTests
{
    [Fact]
    public void Take_returns_largest_peak_and_resets()
    {
        var meter = new PeakMeter();
        meter.Add(Pcm16(8192, -16384, 100));
        meter.Add(Pcm16(4096));

        Assert.Equal(0.5f, meter.Take());
        Assert.Equal(0f, meter.Take());
    }

    [Fact]
    public void Empty_buffer_does_not_clear_held_peak()
    {
        var meter = new PeakMeter();
        meter.Add(Pcm16(16384));
        meter.Add([]);

        Assert.Equal(0.5f, meter.Take());
    }

    private static byte[] Pcm16(params short[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
        return bytes;
    }
}
