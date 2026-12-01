namespace Kaikukirjuri.Tests;

public class SettingsTests
{
    [Fact]
    public void Missing_file_gives_defaults()
    {
        var settings = Settings.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"));

        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Kaikukirjuri"), settings.OutputFolder);
        Assert.Null(settings.MicrophoneId);
        Assert.Null(settings.WhisperModelPath);
        Assert.False(settings.ExpandedView);
    }

    [Fact]
    public void Roundtrip_preserves_values()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        new Settings { OutputFolder = @"D:\Litteroinnit", MicrophoneId = "mic1", Vocabulary = "Finn-ID, Matti Meikäläinen", MeetingMode = Transcription.MeetingMode.Room, ExpandedView = true }.Save(path);

        var settings = Settings.Load(path);

        Assert.True(settings.ExpandedView);
        Assert.Equal(Transcription.MeetingMode.Room, settings.MeetingMode);
        Assert.Contains("\"Room\"", File.ReadAllText(path));
        Assert.Equal(Transcription.MeetingMode.Remote, new Settings().MeetingMode);

        Assert.Equal(@"D:\Litteroinnit", settings.OutputFolder);
        Assert.Equal("mic1", settings.MicrophoneId);
        Assert.Equal("Finn-ID, Matti Meikäläinen", settings.Vocabulary);
    }

    [Fact]
    public void Legacy_teams_meeting_mode_reads_as_remote()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, """{ "MicrophoneId": "mic1", "MeetingMode": "Teams" }""");

        var settings = Settings.Load(path);

        Assert.Equal(Transcription.MeetingMode.Remote, settings.MeetingMode);
        Assert.Equal("mic1", settings.MicrophoneId);
        settings.Save(path);
        Assert.Contains("\"Remote\"", File.ReadAllText(path));
    }

    [Fact]
    public void Unknown_meeting_mode_gives_defaults_instead_of_crashing()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, """{ "MeetingMode": 7 }""");

        Assert.Equal(Transcription.MeetingMode.Remote, Settings.Load(path).MeetingMode);
    }

    [Fact]
    public void Corrupt_file_gives_defaults()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "{ rikki");

        Assert.NotNull(Settings.Load(path).OutputFolder);
    }

    [Fact]
    public void Null_output_folder_in_file_falls_back_to_default()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, """{ "OutputFolder": null }""");

        Assert.Equal(new Settings().OutputFolder, Settings.Load(path).OutputFolder);
    }

    [Fact]
    public void Locked_file_gives_defaults_instead_of_crashing()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, """{ "MicrophoneId": "x" }""");
        using var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.Null(Settings.Load(path).MicrophoneId);
    }
}
