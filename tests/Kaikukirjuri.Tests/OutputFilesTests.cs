using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class OutputFilesTests
{
    [Fact]
    public void BaseName_uses_start_time()
        => Assert.Equal("2026-10-20 14-30", OutputFiles.BaseName(new DateTime(2026, 10, 20, 14, 30, 59)));

    [Theory]
    [InlineData(null, "2026-10-30 10-00 nauhoitus.wav")]
    [InlineData("   ", "2026-10-30 10-00 nauhoitus.wav")]
    [InlineData("Asiakas: Oy A / B?", "2026-10-30 10-00 Asiakas Oy A B nauhoitus.wav")]
    [InlineData("Käynnistys...", "2026-10-30 10-00 Käynnistys nauhoitus.wav")]
    public void RecordingFileName_adds_cleaned_title(string? title, string expected)
        => Assert.Equal(expected, OutputFiles.RecordingFileName(new DateTime(2026, 10, 30, 10, 0, 0), title));

    [Fact]
    public void SafeTitle_limits_length_and_removes_control_characters()
    {
        Assert.Equal(60, OutputFiles.SafeTitle(new string('a', 200)).Length);
        Assert.Equal("a b", OutputFiles.SafeTitle("a\tb\r\n"));
    }

    [Fact]
    public void NextFreePath_adds_counter_when_file_exists()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(dir, "x litterointi.txt"), "");

        Assert.EndsWith("x litterointi (2).txt", OutputFiles.NextFreePath(dir, "x litterointi.txt"));
        Assert.EndsWith("y litterointi.txt", OutputFiles.NextFreePath(dir, "y litterointi.txt"));
    }
}
