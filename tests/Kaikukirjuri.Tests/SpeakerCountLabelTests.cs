using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class SpeakerCountLabelTests
{
    [Fact]
    public void Remote_counts_other_speakers_without_user()
    {
        var (caption, help) = SpeakerCountLabel.For(MeetingMode.Remote);

        Assert.Equal("Muita puhujia", caption);
        Assert.Contains("sinua ei lasketa", help);
    }

    [Fact]
    public void Room_counts_everyone_in_room_including_user()
    {
        var (caption, help) = SpeakerCountLabel.For(MeetingMode.Room);

        Assert.Equal("Puhujia huoneessa", caption);
        Assert.Contains("sinä mukaan lukien", help);
    }
}
