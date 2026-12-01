using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class TranscriptionProgressTests
{
    [Fact]
    public void Describe_shows_percentage_and_estimate_for_the_speech_to_text_phase()
        => Assert.Equal("Litteroi… puhe tekstiksi 25 %, tämä vaihe noin 6 min",
            TranscriptionProgress.Describe(TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(40), TimeSpan.FromMinutes(2)));

    [Fact]
    public void Describe_omits_estimate_at_the_start()
    {
        Assert.Equal("Litteroi… puhe tekstiksi 2 %", TranscriptionProgress.Describe(TimeSpan.FromSeconds(50), TimeSpan.FromMinutes(40), TimeSpan.FromMinutes(1)));
        Assert.Equal("Litteroi… puhe tekstiksi 50 %", TranscriptionProgress.Describe(TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(40), TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Describe_says_under_a_minute_near_the_end_of_the_phase()
        => Assert.Equal("Litteroi… puhe tekstiksi 95 %, tämä vaihe alle minuutin",
            TranscriptionProgress.Describe(TimeSpan.FromMinutes(38), TimeSpan.FromMinutes(40), TimeSpan.FromMinutes(5)));

    [Fact]
    public void Fraction_without_speech_is_complete()
        => Assert.Equal(1, TranscriptionProgress.Fraction(TimeSpan.Zero, TimeSpan.Zero));
}
