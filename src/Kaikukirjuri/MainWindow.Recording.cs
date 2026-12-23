using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Kaikukirjuri.Recording;
using Kaikukirjuri.Transcription;
using NAudio.CoreAudioApi;

namespace Kaikukirjuri;

/// <summary>The part of the window that starts, pauses, stops and saves a recording and shows its levels.</summary>
public partial class MainWindow
{
    private async void OnSimpleStartClick(object sender, RoutedEventArgs e)
    {
        if (recorder is null) await ToggleRecordingAsync();
    }

    private async void OnSimpleStopClick(object sender, RoutedEventArgs e)
    {
        if (recorder is not null) await ToggleRecordingAsync();
    }

    /// <summary>
    /// Saves the recordings that a crash cut short and tells the user where they are. Skipped while another instance of
    /// the app is running, because the tracks may belong to its ongoing recording.
    /// </summary>
    private async Task RecoverInterruptedRecordingsAsync()
    {
        if (App.AnotherInstanceIsRunning()) return;
        var tracks = RecordingRecovery.FindInterrupted(Path.GetTempPath());
        if (tracks.Count == 0) return;
        var folder = settings.OutputFolder;
        var saved = await Task.Run(() => tracks.Select(track => RecordingRecovery.Save(track, folder)).OfType<string>().ToList());
        var messages = new List<string>();
        if (saved.Count > 0)
            messages.Add($"Kesken jäänyt nauhoitus palautettiin: {string.Join(", ", saved.Select(Path.GetFileName))}. Litteroi se napista Litteroi tiedosto….");
        if (saved.Count < tracks.Count)
            messages.Add($"{tracks.Count - saved.Count} kesken jäänyttä nauhoitusta ei voitu palauttaa. Raidat ovat kansiossa {Path.GetTempPath()}");
        ShowTranscriptionStatus(string.Join(" ", messages));
    }

    private async void OnRecordClick(object sender, ExecutedRoutedEventArgs e) => await ToggleRecordingAsync();

    private async Task ToggleRecordingAsync()
    {
        if (!RecordButton.IsEnabled) return;
        if (recorder is null)
            StartRecording();
        else
            await StopAndTranscribeAsync();
    }

    private async Task StopAndTranscribeAsync()
    {
        if (await StopRecordingAsync() is not { } wav) return;
        // A model file can be missing for a moment while an update replaces it, and the transcription waits for the update anyway.
        if (!modelUpdate.IsCompleted || ModelStore.AllPresent())
            await TranscribeAsync(wav, recorderStartedAt);
        else
            ShowTranscriptionStatus($"Äänite tallennettu: {Path.GetFileName(wav)}{FaultNote()}. Litteroi se napista Litteroi tiedosto…, kun mallit on ladattu.");
    }

    /// <summary>Why the recording ended early or was saved to another folder, for example " – nauhoitus keskeytyi: …", or empty.</summary>
    private string FaultNote() => faultReason is null ? "" : $" – {faultReason}";

    /// <summary>Switches between pause and resume; the tracks stop and resume at the same time, and the clock stops for the duration of the pause.</summary>
    private void OnPauseClick(object sender, RoutedEventArgs e)
    {
        if (recorder is null) return;
        if (recorder.IsPaused) recorder.Resume();
        else recorder.Pause();
        ShowPauseState(recorder.IsPaused);
    }

    private void ShowPauseState(bool paused)
    {
        PauseIcon.Text = paused ? "" : "";
        PauseText.Text = paused ? "Jatka" : "Tauko";
        if (paused) RecordingDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TextFillColorTertiaryBrush");
        else RecordingDot.Fill = RecordingRed;
        RenderStatus();
    }

    private void StartRecording()
    {
        recordingProblem = null;
        if (MicrophoneBox.SelectedItem is not MMDevice microphone || OutputBox.SelectedItem is not MMDevice output)
        {
            ShowRecordingProblem("Valitse mikrofoni ja äänilähtö.");
            return;
        }
        StopPlayback();
        try
        {
            recorder = new Recorder(microphone, output, Path.GetTempPath());
            recorder.Faulted += reason => Dispatcher.BeginInvoke(() => OnRecorderFaulted(reason));
            recorder.Start();
        }
        catch (Exception ex)
        {
            recorder?.Dispose();
            recorder = null;
            ShowRecordingProblem($"Nauhoitusta ei voitu aloittaa: {ex.Message}");
            ShowMicrophoneHelp(true);
            return;
        }
        ShowMicrophoneHelp(false);
        recorderStartedAt = recorder.StartedAt;
        faultReason = null;
        silenceWarning = null;
        PreventSleep(true);
        SetRecordingUi(true);
        levelTimer.Start();
    }

    /// <summary>
    /// Stops the recording and merges the tracks on a background thread, so that the status line reports the saving at once
    /// and the window does not freeze. The record button is disabled while merging. An end time is forgotten, unless it
    /// belongs to a scheduled recording that has not started yet. Returns the path of the WAV or null.
    /// </summary>
    private async Task<string?> StopRecordingAsync()
    {
        levelTimer.Stop();
        if (scheduledStart is null) scheduledEnd = null;
        saving = true;
        RecordButton.IsEnabled = PauseButton.IsEnabled = false;
        ShowTranscriptionStatus(SavingStatus);
        var stopping = recorder!;
        var title = TitleBox.Text;
        string? wav = null;
        try
        {
            wav = await Task.Run(() => SaveRecording(stopping, title));
        }
        catch (Exception ex)
        {
            faultReason = $"äänitettä ei voitu tallentaa ({ex.Message})";
        }
        try
        {
            FinishRecording(wav);
            return wav;
        }
        finally
        {
            saving = false;
            RecordButton.IsEnabled = true;
        }
    }

    /// <summary>
    /// Writes the WAV to the output folder. If the folder is not available (e.g. a network drive without a connection),
    /// the default folder is tried; if that fails too, the tracks stay in the temporary folder and the reason stays in faultReason.
    /// Does not touch the user interface, so it can be called from a background thread.
    /// </summary>
    private string? SaveRecording(Recorder stopping, string? title)
    {
        var fileName = OutputFiles.RecordingFileName(recorderStartedAt, title);
        string? wav = null;
        foreach (var folder in new[] { settings.OutputFolder, new Settings().OutputFolder }.Distinct())
        {
            try
            {
                wav = stopping.Stop(OutputFiles.NextFreePath(folder, fileName));
                if (folder != settings.OutputFolder)
                    faultReason = $"tallennuskansioon ei voitu tallentaa, äänite tallennettiin kansioon {folder}";
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                faultReason = $"äänitettä ei voitu tallentaa ({ex.Message}); raidat ovat kansiossa {Path.GetTempPath()}";
            }
        }
        return wav;
    }

    /// <summary>
    /// Releases the devices, allows sleep again and restores the user interface; the saving message stays visible
    /// until the transcription replaces it. Always called from the UI thread, on which the sleep block was also set.
    /// </summary>
    private void FinishRecording(string? wav)
    {
        PreventSleep(scheduledStart is not null);
        recorder!.Dispose();
        recorder = null;
        silenceWarning = null;
        if (wav is null)
        {
            transcriptionStatus = null;
            ShowRecordingProblem($"Nauhoitus pysäytetty, mutta {faultReason}");
        }
        else
            transcriptionStatus = SavingStatus;
        SetRecordingUi(false);
    }

    private async void OnRecorderFaulted(string reason)
    {
        if (recorder is null || saving) return;
        if (Recorder.IsMicrophoneFault(reason))
            ShowMicrophoneHelp(true);
        faultReason = $"nauhoitus keskeytyi: {reason}";
        await StopAndTranscribeAsync();
    }

    /// <summary>
    /// Shows why a recording did not start or was not saved. The reason stays until the next recording starts or is
    /// scheduled, so that the progress of a model download does not write over it.
    /// </summary>
    private void ShowRecordingProblem(string problem)
    {
        recordingProblem = problem;
        RenderStatus();
    }

    private void SetRecordingUi(bool recording)
    {
        RecordIcon.Text = recording ? "" : "";
        RecordText.Text = recording ? "Pysäytä" : "Nauhoita";
        RecordingDot.Visibility = PauseButton.Visibility = recording ? Visibility.Visible : Visibility.Collapsed;
        PauseButton.IsEnabled = SimpleStopButton.IsEnabled = recording;
        SimpleStartButton.IsEnabled = !recording;
        MicrophoneBox.IsEnabled = OutputBox.IsEnabled = !recording;
        if (!recording)
            MicrophoneLevel.Value = SpeakerLevel.Value = 0;
        ShowPauseState(false);
    }

    private void UpdateLevels()
    {
        if (recorder is null) return;
        MicrophoneLevel.Value = recorder.TakeMicrophoneLevel();
        SpeakerLevel.Value = recorder.TakeSpeakerLevel();
        ElapsedText.Text = SimpleElapsedText.Text = recorder.Recorded.ToString(@"hh\:mm\:ss");
        var warning = SilenceWarning.For(recorder.Recorded, recorder.MicrophoneHeard, recorder.SpeakerHeard, settings.MeetingMode);
        if (warning == silenceWarning) return;
        silenceWarning = warning;
        ShowMicrophoneHelp(SilenceWarning.MentionsMicrophone(warning));
        RenderStatus();
    }

    /// <summary>
    /// Prevents the computer from going to sleep during recording, or restores the normal state. The state is
    /// per thread, so blocking and restoring are always done on the UI thread.
    /// </summary>
    private static void PreventSleep(bool prevent) =>
        _ = SetThreadExecutionState(prevent ? EsContinuous | EsSystemRequired : EsContinuous);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    /// <summary>Whether a recording is running or paused, and not already being saved.</summary>
    private bool IsRecording => recorder is not null && !saving;

    private Recorder? recorder;
    private DateTime recorderStartedAt;
    private bool saving;
    private const string SavingStatus = "Tallennetaan äänitettä…";
    private static readonly System.Windows.Media.Brush RecordingRed = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE8, 0x11, 0x23));
    private string? microphoneName;
    private string? faultReason;
    private string? recordingProblem;
    private readonly DispatcherTimer levelTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private string? silenceWarning;
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;
}
