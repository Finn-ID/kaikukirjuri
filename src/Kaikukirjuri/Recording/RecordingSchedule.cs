using System.Globalization;

namespace Kaikukirjuri.Recording;

/// <summary>
/// The clock times of a scheduled recording. The user gives just a clock time (e.g. "14.30" or "9:05"), and it
/// is interpreted as the next such moment after the given time: a past clock time moves to tomorrow,
/// and an end time that is before the start moves to the day after the start.
/// </summary>
/// <example>
/// <code>
/// RecordingSchedule.Next("9.00", new DateTime(2026, 11, 16, 14, 0, 0)) // 17.11.2026 at 9.00
/// </code>
/// </example>
public static class RecordingSchedule
{
    /// <summary>
    /// Returns the next occurrence of the clock time after the time <paramref name="after"/>, or null if the text
    /// is empty or not a clock time.
    /// </summary>
    public static DateTime? Next(string text, DateTime after)
    {
        if (!TimeOnly.TryParseExact(text.Trim(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            return null;
        var candidate = after.Date + time.ToTimeSpan();
        return candidate > after ? candidate : candidate.AddDays(1);
    }

    /// <summary>
    /// What the schedule calls for now. While the previous recording is being saved the answer is always to wait, so a
    /// start that comes due meanwhile is late, not lost.
    /// </summary>
    /// <param name="start">The start time that has not been acted on yet, or null.</param>
    /// <param name="end">The end time, or null when the recording is stopped by hand.</param>
    /// <param name="recording">Whether a recording is running; it then counts as the scheduled one.</param>
    /// <param name="saving">Whether a recording that has ended is still being saved.</param>
    public static ScheduleStep Due(DateTime? start, DateTime? end, DateTime now, bool recording, bool saving)
    {
        if (saving || start > now) return ScheduleStep.Wait;
        if (start is null) return end <= now ? ScheduleStep.Stop : ScheduleStep.Wait;
        return end <= now && !recording ? ScheduleStep.Miss : ScheduleStep.Start;
    }

    /// <summary>Formats a time for the status line: just the clock time for today, otherwise the date too.</summary>
    /// <example>
    /// <code>
    /// RecordingSchedule.Format(new DateTime(2026, 11, 17, 9, 0, 0), new DateTime(2026, 11, 16)) // "17.11. klo 9.00"
    /// </code>
    /// </example>
    public static string Format(DateTime time, DateTime today) =>
        time.ToString(time.Date == today.Date ? "H.mm" : "d.M. 'klo' H.mm", CultureInfo.InvariantCulture);

    private static readonly string[] Formats = ["H.mm", "H:mm", "HH.mm", "HH:mm", "%H"];
}

/// <summary>What a schedule calls for at one moment; Miss means that the end time passed before the recording could start.</summary>
public enum ScheduleStep
{
    Wait,
    Start,
    Miss,
    Stop,
}
