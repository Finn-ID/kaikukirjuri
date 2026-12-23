using Kaikukirjuri.Recording;

namespace Kaikukirjuri.Tests;

public class RecordingScheduleTests
{
    private static readonly DateTime Now = new(2026, 11, 16, 14, 0, 0);

    [Theory]
    [InlineData("15.30", 16, 15, 30)]
    [InlineData(" 15:30 ", 16, 15, 30)]
    [InlineData("9.05", 17, 9, 5)]
    [InlineData("14.00", 17, 14, 0)]
    [InlineData("16", 16, 16, 0)]
    public void Next_gives_following_occurrence(string text, int day, int hour, int minute) =>
        Assert.Equal(new DateTime(2026, 11, day, hour, minute, 0), RecordingSchedule.Next(text, Now));

    [Theory]
    [InlineData("")]
    [InlineData("25.00")]
    [InlineData("klo kolme")]
    public void Invalid_time_gives_null(string text) => Assert.Null(RecordingSchedule.Next(text, Now));

    [Fact]
    public void End_before_start_moves_to_next_day()
    {
        var start = RecordingSchedule.Next("23.30", Now)!.Value;

        Assert.Equal(new DateTime(2026, 11, 17, 0, 30, 0), RecordingSchedule.Next("0.30", start));
    }

    [Theory]
    [InlineData(1, 60, false, false, ScheduleStep.Wait)]
    [InlineData(0, 60, false, false, ScheduleStep.Start)]
    [InlineData(0, null, false, false, ScheduleStep.Start)]
    [InlineData(0, 60, true, false, ScheduleStep.Start)]
    [InlineData(null, 60, true, false, ScheduleStep.Wait)]
    [InlineData(null, 0, true, false, ScheduleStep.Stop)]
    public void Due_starts_and_stops_at_the_given_times(int? start, int? end, bool recording, bool saving, ScheduleStep expected) =>
        Assert.Equal(expected, Due(start, end, recording, saving));

    [Fact]
    public void Start_that_comes_while_the_previous_recording_is_saved_is_late_but_not_lost()
    {
        Assert.Equal(ScheduleStep.Wait, Due(start: 0, end: 60, recording: true, saving: true));
        Assert.Equal(ScheduleStep.Start, Due(start: -1, end: 60, recording: false, saving: false));
    }

    [Fact]
    public void Start_is_missed_when_the_end_has_passed_too_unless_a_recording_is_running()
    {
        Assert.Equal(ScheduleStep.Miss, Due(start: -60, end: 0, recording: false, saving: false));
        Assert.Equal(ScheduleStep.Start, Due(start: -60, end: 0, recording: true, saving: false));
    }

    [Fact]
    public void Format_shows_date_only_when_not_today()
    {
        Assert.Equal("15.30", RecordingSchedule.Format(new DateTime(2026, 11, 16, 15, 30, 0), Now));
        Assert.Equal("17.11. klo 9.05", RecordingSchedule.Format(new DateTime(2026, 11, 17, 9, 5, 0), Now));
    }

    /// <summary>The step that is due now, with the start and end given as minutes from now.</summary>
    private static ScheduleStep Due(int? start, int? end, bool recording, bool saving) =>
        RecordingSchedule.Due(start is { } s ? Now.AddMinutes(s) : null, end is { } e ? Now.AddMinutes(e) : null, Now, recording, saving);
}
