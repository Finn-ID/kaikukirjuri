using Kaikukirjuri.Recording;
using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class SilenceWarningTests
{
    [Fact]
    public void No_warning_before_limits()
        => Assert.Null(SilenceWarning.For(TimeSpan.FromSeconds(29), false, false, MeetingMode.Remote));

    [Fact]
    public void Silent_microphone_is_reported_after_30_seconds()
        => Assert.Equal("Mikrofonista ei kuulu ääntä – tarkista laite", SilenceWarning.For(TimeSpan.FromSeconds(30), false, false, MeetingMode.Remote));

    [Fact]
    public void Silent_speakers_are_reported_after_60_seconds_in_remote_meeting_only()
    {
        Assert.Equal("Kaiuttimista ei kuulu ääntä – tarkista äänilähtö", SilenceWarning.For(TimeSpan.FromSeconds(60), true, false, MeetingMode.Remote));
        Assert.Null(SilenceWarning.For(TimeSpan.FromMinutes(10), true, false, MeetingMode.Room));
    }

    [Fact]
    public void Both_silent_tracks_are_listed()
        => Assert.Contains(" · ", SilenceWarning.For(TimeSpan.FromSeconds(61), false, false, MeetingMode.Remote));

    [Fact]
    public void Warning_disappears_once_signal_was_heard()
        => Assert.Null(SilenceWarning.For(TimeSpan.FromMinutes(5), true, true, MeetingMode.Remote));
}
