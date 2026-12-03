using System.ComponentModel;
using System.Diagnostics;
using Kaikukirjuri.Recording;
using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class MicrophoneHelpTests
{
    [Fact]
    public void The_suggestion_asks_whether_the_microphone_is_allowed_and_names_the_settings_page_and_the_app()
    {
        Assert.StartsWith("Onko mikrofonin käyttö sallittu?", MicrophoneHelp.Suggestion);
        Assert.Contains("Tietosuoja ja suojaus → Mikrofoni", MicrophoneHelp.Suggestion);
        Assert.Contains("Kaikukirjuri", MicrophoneHelp.Suggestion);
    }

    [Fact]
    public void The_button_opens_the_microphone_privacy_page()
    {
        Assert.Equal("ms-settings:privacy-microphone", MicrophoneHelp.SettingsUri);
        Assert.Equal("Avaa mikrofoniasetukset", MicrophoneHelp.ButtonText);
    }

    [Fact]
    public void A_silent_microphone_warning_is_recognised_alone_and_among_other_warnings()
    {
        var alone = SilenceWarning.For(TimeSpan.FromSeconds(30), false, true, MeetingMode.Remote);
        var both = SilenceWarning.For(TimeSpan.FromSeconds(61), false, false, MeetingMode.Remote);

        Assert.True(SilenceWarning.MentionsMicrophone(alone));
        Assert.True(SilenceWarning.MentionsMicrophone(both));
    }

    [Fact]
    public void Silent_speakers_and_no_warning_do_not_call_for_the_microphone_suggestion()
    {
        var speakersOnly = SilenceWarning.For(TimeSpan.FromSeconds(61), true, false, MeetingMode.Remote);

        Assert.False(SilenceWarning.MentionsMicrophone(speakersOnly));
        Assert.False(SilenceWarning.MentionsMicrophone(null));
    }

    [Fact]
    public void Only_a_microphone_fault_reason_is_recognised_as_one()
    {
        Assert.True(Recorder.IsMicrophoneFault(Recorder.MicrophoneFault("laite poistettu")));
        Assert.False(Recorder.IsMicrophoneFault("Äänilähtö: laite poistettu"));
        Assert.Contains("laite poistettu", Recorder.MicrophoneFault("laite poistettu"));
    }

    [Fact]
    public void Opening_the_settings_asks_the_shell_for_the_settings_address()
    {
        ProcessStartInfo? started = null;

        var failure = MicrophoneHelp.TryOpenSettings(info => { started = info; return null; });

        Assert.Null(failure);
        Assert.Equal(MicrophoneHelp.SettingsUri, started!.FileName);
        Assert.True(started.UseShellExecute);
    }

    [Theory]
    [InlineData(typeof(Win32Exception))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(FileNotFoundException))]
    public void A_settings_page_that_cannot_be_opened_is_reported_instead_of_thrown(Type exception)
    {
        var failure = MicrophoneHelp.TryOpenSettings(_ => throw (Exception)Activator.CreateInstance(exception, "ei käsittelijää")!);

        Assert.StartsWith("Asetuksia ei voitu avata:", failure);
        Assert.Contains("ei käsittelijää", failure);
    }
}
