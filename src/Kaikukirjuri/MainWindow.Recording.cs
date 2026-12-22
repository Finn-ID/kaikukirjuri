using System.IO;
using System.Windows;
using System.Windows.Documents;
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
        if (ModelStore.AllPresent())
            await TranscribeAsync(wav, recorderStartedAt);
        else
            ShowTranscriptionStatus($"Äänite tallennettu: {Path.GetFileName(wav)}{FaultNote()}. Litteroi se napista Litteroi tiedosto…, kun mallit on ladattu.");
    }

    /// <summary>Why the recording ended early or was saved to another folder, for example " – nauhoitus keskeytyi: …", or empty.</summary>
    private string FaultNote() => faultReason is null ? "" : $" – {faultReason}";

    /// <summary>Vaihtaa tauon ja jatkamisen; raidat pysähtyvät ja jatkuvat yhtä aikaa, ja kello pysähtyy tauon ajaksi.</summary>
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
        if (MicrophoneBox.SelectedItem is not MMDevice microphone || OutputBox.SelectedItem is not MMDevice output)
        {
            ShowStatus("Valitse mikrofoni ja äänilähtö.");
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
            ShowStatus($"Nauhoitusta ei voitu aloittaa: {ex.Message}");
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
    /// Pysäyttää nauhoituksen ja yhdistää raidat taustasäikeessä, jotta tilarivi kertoo tallennuksesta heti
    /// eikä ikkuna jähmety. Nauhoita-nappi on poissa käytöstä yhdistämisen ajan. Palauttaa WAV:n polun tai null.
    /// </summary>
    private async Task<string?> StopRecordingAsync()
    {
        levelTimer.Stop();
        scheduledEnd = null;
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
    /// Kirjoittaa WAV:n tallennuskansioon. Jos kansio ei ole käytettävissä (esim. verkkolevy ilman yhteyttä),
    /// yritetään oletuskansiota; jos sekin epäonnistuu, raidat jäävät väliaikaiskansioon ja syy jää faultReasoniin.
    /// Ei koske käyttöliittymään, joten sitä voi kutsua taustasäikeestä.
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
    /// Vapauttaa laitteet, sallii taas lepotilan ja palauttaa käyttöliittymän; tallennusviesti jää näkyviin,
    /// kunnes litterointi korvaa sen. Kutsutaan aina UI-säikeestä, jolla lepotilan esto myös asetettiin.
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
            ShowStatus($"Nauhoitus pysäytetty, mutta {faultReason}");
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
    /// Estää koneen siirtymisen lepotilaan nauhoituksen ajaksi tai palauttaa normaalin tilan. Tila on
    /// säiekohtainen, joten esto ja palautus tehdään aina UI-säikeessä.
    /// </summary>
    private static void PreventSleep(bool prevent) =>
        _ = SetThreadExecutionState(prevent ? EsContinuous | EsSystemRequired : EsContinuous);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    private Recorder? recorder;
    private DateTime recorderStartedAt;
    private bool saving;
    private const string SavingStatus = "Tallennetaan äänitettä…";
    private static readonly System.Windows.Media.Brush RecordingRed = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE8, 0x11, 0x23));
    private string? microphoneName;
    private string? faultReason;
    private readonly DispatcherTimer levelTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private string? silenceWarning;
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;
}
