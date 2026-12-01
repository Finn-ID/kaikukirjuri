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

    [Fact]
    public void Format_shows_date_only_when_not_today()
    {
        Assert.Equal("15.30", RecordingSchedule.Format(new DateTime(2026, 11, 16, 15, 30, 0), Now));
        Assert.Equal("17.11. klo 9.05", RecordingSchedule.Format(new DateTime(2026, 11, 17, 9, 5, 0), Now));
    }
}
