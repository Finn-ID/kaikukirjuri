using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class UncertainSpeakersTests
{
    [Theory]
    [InlineData(-0.3, true)]
    [InlineData(0.0, true)]
    [InlineData(0.0999, true)]
    [InlineData(UncertainSpeakers.Threshold, false)]
    [InlineData(0.4, false)]
    public void A_confidence_below_the_threshold_is_doubtful(double confidence, bool doubtful) =>
        Assert.Equal(doubtful, UncertainSpeakers.IsDoubtful(confidence));

    [Fact]
    public void An_unknown_confidence_is_never_doubtful() =>
        Assert.False(UncertainSpeakers.IsDoubtful(null));

    [Fact]
    public void Only_doubtful_lines_end_in_the_mark()
    {
        var lines = TranscriptBuilder.FormatLines(
        [
            new Utterance(T(5), T(8), "Puhuja 1", "Varma.", Confidence: 0.4),
            new Utterance(T(9), T(12), "Puhuja 2", "Epävarma.", Confidence: 0.02),
            new Utterance(T(13), T(15), "Puhuja 1", "Tuntematon."),
        ]);

        Assert.Equal($"[00:00:05] Puhuja 1: Varma.\r\n[00:00:09] Puhuja 2: Epävarma.{UncertainSpeakers.Mark}\r\n[00:00:13] Puhuja 1: Tuntematon.\r\n", lines);
    }

    [Fact]
    public void Cleaning_removes_the_mark_with_the_uncertain_word_marks()
    {
        var marked = $"[00:00:09] Puhuja 2: Hei {UncertainWords.Start}Matti{UncertainWords.End}.{UncertainSpeakers.Mark}\r\n";

        Assert.Equal("[00:00:09] Puhuja 2: Hei Matti.\r\n", UncertainWords.Clean(marked));
    }

    [Fact]
    public void A_marked_line_is_recognised_and_keeps_its_speaker_and_start()
    {
        var line = $"[00:00:09] Puhuja 2: Epävarma.{UncertainSpeakers.Mark}";

        Assert.True(UncertainSpeakers.IsMarked(line));
        Assert.False(UncertainSpeakers.IsMarked("[00:00:09] Puhuja 2: Varma."));
        Assert.Equal("Puhuja 2", TranscriptBuilder.SpeakerOf(line));
        Assert.Equal(T(9), TranscriptBuilder.LineStart(line));
    }

    [Fact]
    public void Renaming_speakers_keeps_the_mark()
    {
        var marked = $"[00:00:09] Puhuja 2: Epävarma.{UncertainSpeakers.Mark}\r\n";

        var renamed = TranscriptBuilder.RenameSpeakers(marked, new Dictionary<string, string> { ["Puhuja 2"] = "Liisa" });

        Assert.Equal($"[00:00:09] Liisa: Epävarma.{UncertainSpeakers.Mark}\r\n", renamed);
    }

    private static TimeSpan T(double seconds) => TimeSpan.FromSeconds(seconds);
}
