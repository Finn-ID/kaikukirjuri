using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class SpeakerCountLabelTests
{
    [Fact]
    public void Remote_counts_other_speakers_without_user()
    {
        var (caption, help) = SpeakerCountLabel.For(MeetingMode.Remote);

        Assert.Equal("Muita puhujia enintään", caption);
        Assert.Contains("sinua ei lasketa", help);
    }

    [Fact]
    public void Room_counts_everyone_in_room_including_user()
    {
        var (caption, help) = SpeakerCountLabel.For(MeetingMode.Room);

        Assert.Equal("Puhujia huoneessa enintään", caption);
        Assert.Contains("sinä mukaan lukien", help);
    }

    [Theory]
    [InlineData(MeetingMode.Remote)]
    [InlineData(MeetingMode.Room)]
    public void Help_says_the_number_is_a_maximum_and_what_an_empty_field_does(MeetingMode mode)
    {
        var (_, help) = SpeakerCountLabel.For(mode);

        Assert.Contains("Enintään", help);
        Assert.Contains("Liian pieni luku yhdistää eri puhujia", help);
        Assert.Contains("osallistujaluettelosta", help);
        Assert.Contains("automaattisesti", help);
    }
}
