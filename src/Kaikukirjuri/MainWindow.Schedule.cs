using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using Kaikukirjuri.Recording;

namespace Kaikukirjuri;

/// <summary>The part of the window that starts and stops a recording at a chosen time.</summary>
public partial class MainWindow
{
    /// <summary>Avaa ajastuksen valitun napin alle nykyisillä ajoilla; käynnissä olevalle nauhoitukselle voi antaa vain lopetusajan.</summary>
    private void OnScheduleClick(object sender, RoutedEventArgs e)
    {
        ScheduleStartBox.Text = scheduledStart?.ToString("H.mm", CultureInfo.InvariantCulture) ?? "";
        ScheduleEndBox.Text = scheduledEnd?.ToString("H.mm", CultureInfo.InvariantCulture) ?? "";
        ScheduleStartBox.IsEnabled = recorder is null;
        SchedulePopup.PlacementTarget = (UIElement)sender;
        SchedulePopup.IsOpen = true;
        (recorder is null ? ScheduleStartBox : ScheduleEndBox).Focus();
    }

    /// <summary>
    /// Tallentaa ajastuksen. Tyhjä alkuaika ilman käynnissä olevaa nauhoitusta aloittaa nauhoituksen heti, jotta
    /// käyttäjä voi aloittaa nauhoituksen ja kertoa samalla, milloin se loppuu.
    /// </summary>
    private void OnScheduleSaveClick(object sender, RoutedEventArgs e)
    {
        var now = DateTime.Now;
        var startText = recorder is null ? ScheduleStartBox.Text.Trim() : "";
        var endText = ScheduleEndBox.Text.Trim();
        var start = startText.Length == 0 ? (DateTime?)null : RecordingSchedule.Next(startText, now);
        var end = endText.Length == 0 ? (DateTime?)null : RecordingSchedule.Next(endText, start ?? now);
        if ((startText.Length > 0 && start is null) || (endText.Length > 0 && end is null) || (startText.Length == 0 && endText.Length == 0))
        {
            ShowStatus("Anna ajastukseen kellonaika, esim. 14.00.");
            return;
        }
        scheduledStart = recorder is null ? start ?? now : null;
        scheduledEnd = end;
        SchedulePopup.IsOpen = false;
        ShowSchedule();
    }

    private void OnScheduleClearClick(object sender, RoutedEventArgs e)
    {
        scheduledStart = scheduledEnd = null;
        SchedulePopup.IsOpen = false;
        ShowSchedule();
    }

    /// <summary>
    /// Aloittaa ja lopettaa ajastetun nauhoituksen. Jos nauhoitusta ei voi aloittaa (mallit latautuvat tai
    /// edellistä äänitettä tallennetaan), syy näytetään tilarivillä eikä lopetusaikaa enää odoteta.
    /// </summary>
    private async void OnScheduleTick(object? sender, EventArgs e)
    {
        var now = DateTime.Now;
        if (scheduledStart <= now)
        {
            scheduledStart = null;
            if (recorder is null && !RecordButton.IsEnabled)
            {
                scheduledEnd = null;
                ShowStatus("Ajastettu nauhoitus ei alkanut, koska mallien lataus tai äänitteen tallennus oli kesken.");
            }
            else if (recorder is null)
                StartRecording();
            ShowSchedule();
        }
        if (scheduledEnd <= now && scheduledStart is null)
        {
            scheduledEnd = null;
            ShowSchedule();
            if (recorder is not null && !saving)
                await StopAndTranscribeAsync();
        }
    }

    /// <summary>Käynnistää ajastimen vain, kun jotain on ajastettu, ja estää lepotilan ennen ajastettua alkua.</summary>
    private void ShowSchedule()
    {
        scheduleTimer.IsEnabled = scheduledStart is not null || scheduledEnd is not null;
        PreventSleep(recorder is not null || scheduledStart is not null);
        RenderStatus();
    }

    /// <summary>Ajastuksen kuvaus tilariville, esim. "Ajastettu: alkaa 14.00, päättyy 15.30", tai null.</summary>
    private string? ScheduleStatus()
    {
        var today = DateTime.Today;
        var parts = new List<string>();
        if (scheduledStart is { } start) parts.Add($"alkaa {RecordingSchedule.Format(start, today)}");
        if (scheduledEnd is { } end) parts.Add($"päättyy {RecordingSchedule.Format(end, today)}");
        return parts.Count == 0 ? null : "Ajastettu: " + string.Join(", ", parts);
    }

    private DateTime? scheduledStart;
    private DateTime? scheduledEnd;
    private readonly DispatcherTimer scheduleTimer = new() { Interval = TimeSpan.FromSeconds(1) };
}
