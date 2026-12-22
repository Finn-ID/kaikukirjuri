using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Kaikukirjuri.Recording;
using Kaikukirjuri.Transcription;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Kaikukirjuri;

/// <summary>
/// Sovelluksen ainoa ikkuna: laitevalinnat, nauhoitus, litteroinnin eteneminen, valmis teksti ja asetukset.
/// Tilarivi näyttää samanaikaisesti nauhoituksen tilan ja taustalla etenevän litteroinnin tilan.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>Nauhoituksen aloitus ja pysäytys: nappi ja Ctrl+R.</summary>
    public static readonly RoutedCommand ToggleRecording = new(nameof(ToggleRecording), typeof(MainWindow));

    public MainWindow()
    {
        InitializeComponent();
        levelTimer.Tick += (_, _) => UpdateLevels();
        scheduleTimer.Tick += OnScheduleTick;
        ShowViewMode();
        UpdateReseparateButton();
    }

    private void OnViewModeClick(object sender, RoutedEventArgs e)
    {
        settings.ExpandedView = !settings.ExpandedView;
        SaveSettings();
        ShowViewMode();
    }

    /// <summary>
    /// Näyttää joko yksinkertaisen näkymän (aloitus, lopetus, ajastus ja valmis teksti kopioitavaksi) tai koko
    /// käyttöliittymän. Kaikki ohjaimet ovat olemassa molemmissa, joten laitteet ja asetukset ovat käytössä myös
    /// yksinkertaisessa näkymässä.
    /// </summary>
    private void ShowViewMode()
    {
        var expanded = settings.ExpandedView;
        var full = expanded ? Visibility.Visible : Visibility.Collapsed;
        FullCard.Visibility = SettingsExpander.Visibility = TranscribeFileButton.Visibility = ReseparateButton.Visibility = TranscriptHelp.Visibility = full;
        SimpleCard.Visibility = expanded ? Visibility.Collapsed : Visibility.Visible;
        SpeakerPanel.Visibility = expanded && SpeakerList.HasItems ? Visibility.Visible : Visibility.Collapsed;
        var showTranscript = expanded || transcriptRevealed;
        TranscriptCard.Visibility = showTranscript ? Visibility.Visible : Visibility.Collapsed;
        SimpleInfoPanel.Visibility = showTranscript ? Visibility.Collapsed : Visibility.Visible;
        SimpleResultCard.Visibility = transcript.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ViewModeIcon.Text = expanded ? "" : "";
        ViewModeText.Text = expanded ? "Yksinkertainen näkymä" : "Laajenna";
        ViewModeButton.ToolTip = expanded
            ? "Piilottaa lisäasetukset; jäljelle jäävät laitteet, nauhoitus, ajastus ja valmis teksti."
            : "Näyttää kaikki ominaisuudet: otsikko ja osallistujat, puhujien enimmäismäärä, tauko, puhujien nimeäminen, kuuntelu, valmiin äänitiedoston litterointi ja asetukset.";
        System.Windows.Automation.AutomationProperties.SetName(ViewModeButton, ViewModeText.Text);
    }

    private void OnShowTranscriptClick(object sender, RoutedEventArgs e)
    {
        transcriptRevealed = true;
        ShowViewMode();
    }

    private async void OnSimpleStartClick(object sender, RoutedEventArgs e)
    {
        if (recorder is null) await ToggleRecordingAsync();
    }

    private async void OnSimpleStopClick(object sender, RoutedEventArgs e)
    {
        if (recorder is not null) await ToggleRecordingAsync();
    }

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

    /// <summary>
    /// Pyytää DWM:ltä Mica-taustan koko ikkunaan. Ikkunan tausta on läpinäkyvä ja kehys ulotettu sisältöön
    /// (WindowChrome), joten materiaali näkyy sekä otsikkopalkissa että korttien välissä. Vanhemmalla
    /// Windowsilla kutsu epäonnistuu vaarattomasti ja tausta jää teeman yksiväriseksi.
    /// </summary>
    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        var backdrop = MicaBackdrop;
        _ = DwmSetWindowAttribute(hwnd, DwmaSystemBackdropType, ref backdrop, sizeof(int));
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        OutputFolderBox.Text = settings.OutputFolder;
        VocabularyBox.Text = settings.Vocabulary ?? "";
        SpeakerCountBox.Text = settings.SpeakerCount?.ToString(CultureInfo.InvariantCulture) ?? "";
        MeetingModeBox.SelectedIndex = (int)settings.MeetingMode;
        ModelFolderBox.Text = ModelStore.Folder;
        ShowCurrentModel();
        FillDevices();
        CheckModelUpdatesAfterStartup();
        await RecoverInterruptedRecordingsAsync();
        await EnsureModelsAsync();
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

    /// <summary>
    /// Tarkistaa minuutin kuluttua käynnistyksestä taustalla, onko ladattujen mallien lähteessä uudempi
    /// tiedosto, ja näyttää ilmoituksen. Verkkovirhe tai offline-tila ei näy käyttäjälle, ja odottamaton
    /// virhe kirjataan Trace-lokiin, koska vapaaehtoinen tarkistus ei saa kaataa sovellusta kesken nauhoituksen.
    /// </summary>
    private async void CheckModelUpdatesAfterStartup()
    {
        try
        {
            await Task.Delay(UpdateCheckDelay);
            outdatedModels = await Task.Run(() =>
                ModelUpdates.FindOutdatedAsync(ModelStore.UpdatableModels(), ModelUpdates.FetchSha256Async, CancellationToken.None));
            ShowModelUpdateNotice();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Mallipäivitysten tarkistus epäonnistui: {ex}");
        }
    }

    private void ShowModelUpdateNotice()
    {
        ModelUpdateText.Text = $"Uudempi malli saatavilla: {string.Join(", ", outdatedModels.Select(m => Path.GetFileName(m.Path)))}";
        ModelUpdatePanel.Visibility = outdatedModels.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Lataa päivitetyt mallit yksi kerrallaan. Ei ala kesken nauhoituksen tai litteroinnin, ja nauhoitus
    /// ja litterointi on estetty päivityksen ajan, jotta käytössä olevaa tiedostoa ei vaihdeta.
    /// </summary>
    private async void OnUpdateModelsClick(object sender, RoutedEventArgs e)
    {
        if (!ModelFilesAreFree()) return;
        RecordButton.IsEnabled = TranscribeFileButton.IsEnabled = ModelBox.IsEnabled = ModelUpdateButton.IsEnabled = false;
        try
        {
            foreach (var model in outdatedModels.ToList())
            {
                await ModelStore.UpdateAsync(model, DownloadProgress(), CancellationToken.None);
                ForgetKeptVersion(model.Path);
                outdatedModels = outdatedModels.Where(m => m != model).ToList();
            }
            ShowStatus("Mallit päivitetty. Jos teksti huononee, voit palata edelliseen asetuksista.");
        }
        catch (Exception ex)
        {
            ShowStatus($"Mallin päivitys epäonnistui, vanha malli on yhä käytössä: {ex.Message}");
        }
        finally
        {
            RecordButton.IsEnabled = TranscribeFileButton.IsEnabled = ModelBox.IsEnabled = ModelUpdateButton.IsEnabled = true;
            ShowModelUpdateNotice();
            ShowUnusedModels();
        }
    }

    /// <summary>
    /// Whether model files can be changed now: nothing is being recorded, saved, transcribed or downloaded. Tells the
    /// user when they cannot.
    /// </summary>
    private bool ModelFilesAreFree()
    {
        var free = recorder is null && !saving && !activeRuns.Any && RecordButton.IsEnabled && TranscribeFileButton.IsEnabled && ModelBox.IsEnabled;
        if (!free) ShowStatus("Malleja voi muuttaa, kun nauhoitus, litterointi ja mallin lataus ovat päättyneet.");
        return free;
    }

    /// <summary>
    /// Lists the unused model files in the settings, and suggests under the status row removing one that a newer model has
    /// replaced. Both are hidden when there is nothing to show.
    /// </summary>
    private void ShowUnusedModels()
    {
        var unused = ModelStore.UnusedModels(settings.WhisperModelPath);
        UnusedModelsList.ItemsSource = unused;
        UnusedModelsLabel.Visibility = UnusedModelsList.Visibility = unused.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var suggested = ModelStore.SuggestedForRemoval(unused, settings.KeptModelFiles, DateTime.UtcNow);
        ModelRemovalPanel.DataContext = suggested;
        ModelRemovalPanel.Visibility = suggested is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Lets the app suggest removing the replaced version of the model again, because it is now another version.</summary>
    private void ForgetKeptVersion(string modelPath)
    {
        if (settings.KeptModelFiles.Remove(Path.GetFileName(ModelStore.PreviousPathOf(modelPath)))) SaveSettings();
    }

    /// <summary>Hides the suggestion to remove the file for good; the file can still be removed in the settings.</summary>
    private void OnKeepModelClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not UnusedModel model) return;
        settings.KeptModelFiles.Add(model.FileName);
        SaveSettings();
        ShowUnusedModels();
    }

    /// <summary>
    /// Moves the model of the clicked row or suggestion to the Recycle Bin. The rows are off meanwhile, because calculating
    /// the checksum of a large file takes seconds and a second click would find the file in use or gone.
    /// </summary>
    private async void OnRemoveModelClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not UnusedModel model || !ModelFilesAreFree()) return;
        UnusedModelsList.IsEnabled = ModelRemovalPanel.IsEnabled = false;
        try
        {
            if (!await ModelStore.MoveToRecycleBinAsync(model, CancellationToken.None)) return;
            ShowStatus($"Siirretty roskakoriin: {model.FileName}. Levytila vapautuu, kun tyhjennät roskakorin.");
            outdatedModels = outdatedModels.Where(m => m.Path != model.Path).ToList();
            ShowModelUpdateNotice();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowStatus($"Mallia ei voitu poistaa: {ex.Message}");
        }
        finally
        {
            UnusedModelsList.IsEnabled = ModelRemovalPanel.IsEnabled = true;
            ShowUnusedModels();
        }
    }

    /// <summary>Takes the previous version of the model on the clicked row into use.</summary>
    private void OnRestoreModelClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not UnusedModel { CanRestore: true, ReplacedBy: { } path } || !ModelFilesAreFree()) return;
        try
        {
            ModelStore.RestorePrevious(path);
            ForgetKeptVersion(path);
            ShowStatus($"Palattu edelliseen versioon: {Path.GetFileName(path)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowStatus($"Edelliseen versioon ei voitu palata: {ex.Message}");
        }
        ShowUnusedModels();
    }

    /// <summary>Näyttää mallin latauksen edistymisen tilarivillä.</summary>
    private Progress<(string File, double Fraction)> DownloadProgress() => new(p =>
        ShowStatus(p.Fraction < 0 ? $"Ladataan {p.File}…" : $"Ladataan {p.File} {p.Fraction * 100:0} %"));

    /// <summary>Täyttää mallivalikon katalogilla ja valitsee asetuksia vastaavan; oma tiedosto näkyy valintana "Oma tiedosto: nimi.bin".</summary>
    private void ShowCurrentModel()
    {
        var current = ModelStore.FindWhisperModel(settings.WhisperModelPath);
        var customLabel = current is null ? $"Oma tiedosto: {Path.GetFileName(settings.WhisperModelPath)}" : CustomModelItem;
        ModelBox.ItemsSource = ModelStore.WhisperModels.Cast<object>().Append(customLabel).ToList();
        ModelBox.SelectedItem = (object?)current ?? customLabel;
        ShowUnusedModels();
    }

    /// <summary>Katalogimallin valinta: ladataan, jos puuttuu, ja otetaan käyttöön vasta onnistuneen latauksen jälkeen.</summary>
    private async void OnModelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ModelBox.SelectedItem is not WhisperModel model || ModelStore.FindWhisperModel(settings.WhisperModelPath) == model)
            return;
        ModelBox.IsEnabled = false;
        try
        {
            var path = await ModelStore.EnsureWhisperModelAsync(model, DownloadProgress(), CancellationToken.None);
            settings.WhisperModelPath = path == ModelStore.WhisperPath ? null : path;
            SaveSettings();
            ShowStatus($"Malli käytössä: {model.Name}");
        }
        catch (Exception ex)
        {
            ShowStatus($"Mallin lataus epäonnistui: {ex.Message}");
        }
        finally
        {
            ModelBox.IsEnabled = true;
            ShowCurrentModel();
        }
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (saving)
        {
            e.Cancel = true;
            ShowStatus("Äänitettä tallennetaan, sulje ikkuna hetken kuluttua.");
            return;
        }
        if (recorder is not null)
        {
            var answer = MessageBox.Show(this,
                "Nauhoitus on käynnissä. Pysäytetäänkö nauhoitus ja suljetaanko sovellus?\n\nÄänite tallennetaan, mutta se litteroidaan vasta, kun avaat sen myöhemmin napista Litteroi tiedosto…",
                "Kaikukirjuri", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            // Ikkuna on sulkeutumassa, joten tallennus saa estää UI-säikeen: taustatehtävä katkeaisi sovelluksen sulkeutuessa.
            FinishRecording(SaveRecording(recorder, TitleBox.Text));
        }
        else if (scheduledStart is not null && MessageBox.Show(this,
                     "Nauhoitus on ajastettu, mutta se ei käynnisty, jos sovellus suljetaan. Suljetaanko silti?",
                     "Kaikukirjuri", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }
        else if (activeRuns.Any && MessageBox.Show(this,
                     "Litterointi on kesken ja keskeytyy, jos sovellus suljetaan. Suljetaanko silti?",
                     "Kaikukirjuri", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }
        activeRuns.CancelAll();
        StopPlayback();
        WhisperCache.Delete(transcriptAudioPath);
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

    /// <summary>
    /// Litteroi äänitteen taustalla. Edistyminen näkyy tilarivillä ja tehtäväpalkin kuvakkeessa; valmistuminen
    /// ja virhe vilkuttavat tehtäväpalkin painiketta, jos ikkuna ei ole aktiivinen.
    /// </summary>
    private async Task TranscribeAsync(string wavPath, DateTime startedAt)
    {
        var warnings = new List<string>();
        string Note() => FaultNote() + string.Concat(warnings.Select(w => $" – {w}"));
        var progress = new Progress<string>(message => ShowTranscriptionStatus(message + Note()));
        var warning = new Progress<string>(message =>
        {
            if (!warnings.Contains(message)) warnings.Add(message);
            ShowTranscriptionStatus($"{transcriptionStatus} – {message}");
        });
        var fraction = new Progress<double>(ShowTaskbarProgress);
        await RunCancellableAsync(CancelTranscriptionText, async ct =>
        {
            var options = CurrentOptions();
            var (text, path) = await Task.Run(() => TranscriptionJob.RunAsync(wavPath, startedAt, options, progress, ct, fraction, warning));
            StopPlayback();
            WhisperCache.Delete(transcriptAudioPath, keptAudioPath: wavPath);
            transcriptAudioPath = wavPath;
            microphoneName = null;
            transcriptRevealed = false;
            SimpleResultText.Text = $"Litterointi valmis: {Path.GetFileName(path)}";
            ShowTranscript(text, path);
            ShowTranscriptionStatus((Transcriber.LoadedRuntime == "Vulkan"
                ? "Litterointi valmis"
                : "Litterointi valmis (näytönohjainta ei käytössä, litterointi on hitaampaa)") + Note());
            FlashIfInactive();
        },
        failure =>
        {
            WhisperCache.Delete(wavPath, keptAudioPath: transcriptAudioPath);
            var kept = $"Äänite on tallessa: {Path.GetFileName(wavPath)}";
            return failure is null ? $"Litterointi peruutettu. {kept}" : $"Litterointi epäonnistui: {failure.Message}. {kept}";
        });
    }

    /// <summary>
    /// Runs one transcription or speaker separation with the shared cancel button, taskbar icon and error reporting.
    /// A run that fails turns the taskbar icon red and flashes it if the window is not active.
    /// </summary>
    /// <param name="stoppedMessage">Cleans up after a run that did not finish and returns the status text; gets null when the user cancelled the run.</param>
    private async Task RunCancellableAsync(string cancelText, Func<CancellationToken, Task> work, Func<Exception?, string> stoppedMessage)
    {
        var token = activeRuns.Start(cancelText);
        ShowActiveRuns();
        try
        {
            await work(token);
            TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.None;
        }
        catch (OperationCanceledException)
        {
            ShowTranscriptionStatus(stoppedMessage(null));
            TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.None;
        }
        catch (Exception ex)
        {
            ShowTranscriptionStatus(stoppedMessage(ex));
            TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.Error;
            TaskbarItemInfo.ProgressValue = 1;
            FlashIfInactive();
        }
        finally
        {
            activeRuns.Finish(token);
            ShowActiveRuns();
        }
    }

    /// <summary>Shows the cancel button while something runs, and enables the buttons that must wait for it.</summary>
    private void ShowActiveRuns()
    {
        CancelButton.Visibility = activeRuns.Any ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Content = activeRuns.CancelText;
        UpdateReseparateButton();
    }

    /// <summary>The transcription settings as they are on screen now.</summary>
    private TranscriptionOptions CurrentOptions() =>
        new(settings.WhisperModelPath, settings.OutputFolder, settings.Vocabulary, settings.SpeakerCount, settings.MeetingMode, TitleBox.Text, ParticipantsBox.Text);

    /// <summary>
    /// Erottelee näkyvän litteroinnin puhujat uudelleen välimuistissa olevasta Whisper-tuloksesta ilman uutta
    /// puheentunnistusta ja kirjoittaa tuloksen litterointitiedoston päälle. Puhujien enimmäismäärä luetaan
    /// puhujamääräkentästä. Peruutus ja virhe jättävät aiemman litteroinnin ennalleen. Käyttää samaa tilariviä,
    /// tehtäväpalkin edistymispalkkia ja peruutusnappia kuin litterointi.
    /// </summary>
    private async void OnReseparateClick(object sender, RoutedEventArgs e)
    {
        if (transcriptPath is not { } path || transcriptAudioPath is not { } audio || activeRuns.Any) return;
        var progress = new Progress<string>(ShowTranscriptionStatus);
        TranscribeFileButton.IsEnabled = false;
        TaskbarItemInfo.ProgressState = System.Windows.Shell.TaskbarItemProgressState.Indeterminate;
        await RunCancellableAsync(CancelReseparationText, async ct =>
        {
            var options = CurrentOptions();
            var previous = transcript;
            var name = microphoneName;
            var text = await Task.Run(() => TranscriptionJob.ReseparateAsync(audio, path, previous, options, name, progress, ct));
            if (transcriptPath == path)
                ShowTranscript(text, path);
            ShowTranscriptionStatus($"Puhujat erotettu uudelleen ja tallennettu: {Path.GetFileName(path)}");
        },
        failure => failure is null
            ? "Puhujien erottelu peruutettu. Aiempi litterointi on ennallaan."
            : $"Puhujien erottelu epäonnistui: {failure.Message}. Aiempi litterointi on ennallaan.");
        TranscribeFileButton.IsEnabled = ModelStore.AllPresent();
    }

    /// <summary>Ottaa uudelleenerottelun napin käyttöön vain, kun se voi toimia, ja kertoo muuten työkaluvihjeessä, mikä puuttuu.</summary>
    private void UpdateReseparateButton()
    {
        var blocker = ReseparateBlocker();
        ReseparateButton.IsEnabled = blocker is null;
        ReseparateButton.ToolTip = blocker ?? ReseparateHelp;
    }

    /// <summary>Syy, miksi puhujia ei voi nyt erotella uudelleen, tai null, kun se onnistuu.</summary>
    private string? ReseparateBlocker() =>
        activeRuns.Any ? "Odota, että käynnissä oleva litterointi tai erottelu päättyy."
        : transcriptAudioPath is null ? "Käytettävissä, kun litterointi on valmis."
        : !File.Exists(transcriptAudioPath) ? "Äänitettä ei löydy, joten puhujia ei voi erotella uudelleen."
        : !WhisperCache.Exists(transcriptAudioPath) ? "Whisper-välimuistia ei löydy, joten puhujia ei voi erotella uudelleen."
        : null;

    private void OnCancelClick(object sender, RoutedEventArgs e) => activeRuns.CancelOldest();

    private void ShowTranscript(string text, string path)
    {
        ShowTranscriptText(text);
        transcriptPath = path;
        SpeakerList.ItemsSource = TranscriptBuilder.Speakers(text).Select(s => new SpeakerName(s)).ToList();
        ShowViewMode();
    }

    /// <summary>
    /// Näyttää merkityn tekstin kappale riviä kohden. Puheenvuororivin kappaleeseen talletetaan rivin alkuaika
    /// toistoa varten, ja epävarmat sanat alleviivataan ja korostetaan taustavärillä, jotta ne erottuvat myös ilman värejä.
    /// Rivin, jonka puhujasta puhujantunnistus ei ollut varma, puhujan nimi merkitään samoin.
    /// </summary>
    private void ShowTranscriptText(string text)
    {
        transcript = text;
        var document = new FlowDocument { PagePadding = new Thickness(0) };
        foreach (var line in text.TrimEnd('\r', '\n').Split("\r\n"))
        {
            var start = TranscriptBuilder.LineStart(line);
            var paragraph = new Paragraph { Margin = new Thickness(0), Tag = start };
            if (start is TimeSpan at)
            {
                paragraph.Style = PlayableLineStyle;
                paragraph.ToolTip = $"Kaksoisnapsauta, niin äänite soi tästä kohdasta ({at:hh\\:mm\\:ss}). Esc pysäyttää.";
            }
            var body = line.Replace(UncertainSpeakers.Mark.ToString(), "");
            var labelLength = UncertainSpeakers.IsMarked(line) ? TranscriptBuilder.LabelLength(body) : 0;
            if (labelLength > 0)
                paragraph.Inlines.Add(new Run(body[..labelLength]) { TextDecorations = TextDecorations.Underline, Background = UncertainBackground, ToolTip = UncertainSpeakerHelp });
            foreach (var (part, uncertain) in UncertainWords.Parts(body[labelLength..]))
                paragraph.Inlines.Add(uncertain
                    ? new Run(part) { TextDecorations = TextDecorations.Underline, Background = UncertainBackground, ToolTip = UncertainHelp }
                    : new Run(part));
            document.Blocks.Add(paragraph);
        }
        TranscriptBox.Document = document;
    }

    /// <summary>
    /// Korvaa puhujanimet näkyvässä tekstissä ja kirjoittaa saman tekstin ilman epävarmuusmerkintöjä litterointitiedostoon.
    /// Kahden puhujan nimeäminen samaksi yhdistää heidät yhdeksi puhujaksi.
    /// </summary>
    private void OnRenameSpeakersClick(object sender, RoutedEventArgs e)
    {
        if (SpeakerList.ItemsSource is not IEnumerable<SpeakerName> speakers || transcriptPath is null) return;
        var names = speakers.Where(s => !string.IsNullOrWhiteSpace(s.Name)).ToDictionary(s => s.Label, s => s.Name!);
        if (names.Count == 0) return;
        if (names.Values.FirstOrDefault(name => !TranscriptBuilder.IsSpeakerName(name)) is { } unusable)
        {
            ShowStatus($"Nimessä ei voi olla kaksoispistettä: {unusable}");
            return;
        }
        if (names.TryGetValue(microphoneName ?? TranscriptBuilder.Me, out var renamedMicrophone))
            microphoneName = renamedMicrophone.Trim();
        var text = TranscriptBuilder.RenameSpeakers(transcript, names);
        SaveEditedTranscript(text, transcriptPath, $"Puhujat nimetty ja tallennettu: {Path.GetFileName(transcriptPath)}", "Nimet vaihdettu näytöllä, mutta tiedostoa ei voitu kirjoittaa");
    }

    /// <summary>
    /// Writes the text the user edited over the transcript file and shows it, keeping the scroll position. If the file
    /// cannot be written, the change stays on screen and the reason is reported. If the user had edited the file
    /// elsewhere meanwhile, that version is kept as a backup and its name is reported.
    /// </summary>
    private void SaveEditedTranscript(string text, string path, string savedMessage, string failedMessage)
    {
        var offset = TranscriptBox.VerticalOffset;
        try
        {
            var backup = TranscriptFile.Write(path, text, transcript);
            ShowTranscript(text, path);
            ShowStatus(backup is null ? savedMessage : $"{savedMessage}. Tiedostoa oli muokattu sovelluksen ulkopuolella, ja muokkaamasi versio on tallessa: {Path.GetFileName(backup)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowTranscript(text, path);
            ShowStatus($"{failedMessage}: {ex.Message}");
        }
        TranscriptBox.UpdateLayout();
        TranscriptBox.ScrollToVerticalOffset(offset);
    }

    /// <summary>
    /// Fills the "Siirrä puhujalle…" item of the context menu for the line that was right-clicked (with the keyboard, the line
    /// of the selection, or of the caret when nothing is selected): the other speakers and a new speaker. When part of the line's
    /// text is selected the item moves only that part. The item is disabled when the spot is not a speaker line, a
    /// transcription or re-separation is running, or the selection spans several lines.
    /// </summary>
    private void OnTranscriptContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var paragraph = e.CursorLeft >= 0
            ? TranscriptBox.GetPositionFromPoint(Mouse.GetPosition(TranscriptBox), snapToText: true)?.Paragraph
            : (TranscriptBox.Selection.IsEmpty ? TranscriptBox.CaretPosition : TranscriptBox.Selection.Start).Paragraph;
        var lineIndex = paragraph is null ? -1 : TranscriptBox.Document.Blocks.ToList().IndexOf(paragraph);
        var lines = transcript.Split("\r\n");
        var current = lineIndex >= 0 && lineIndex < lines.Length ? TranscriptBuilder.SpeakerOf(lines[lineIndex]) : null;
        var (selectionStart, selectionLength, spansLines) = paragraph is null ? (0, 0, false) : SelectionInLine(paragraph);

        MoveLineMenu.Items.Clear();
        MoveLineMenu.Header = selectionLength > 0 ? "Siirrä valittu teksti puhujalle…" : "Siirrä puhujalle…";
        MoveLineMenu.ToolTip = spansLines ? SelectionSpansLinesHelp : null;
        System.Windows.Automation.AutomationProperties.SetHelpText(MoveLineMenu, spansLines ? SelectionSpansLinesHelp : string.Empty);
        MoveLineMenu.IsEnabled = current is not null && transcriptPath is not null && !activeRuns.Any && !spansLines;
        if (!MoveLineMenu.IsEnabled) return;
        var speakers = TranscriptBuilder.Speakers(transcript);
        foreach (var speaker in speakers.Where(s => s != current))
            MoveLineMenu.Items.Add(MoveLineItem(speaker, speaker, lineIndex, selectionStart, selectionLength));
        var newSpeaker = TranscriptBuilder.NextSpeaker(speakers);
        MoveLineMenu.Items.Add(new Separator());
        MoveLineMenu.Items.Add(MoveLineItem($"Uusi puhuja ({newSpeaker})", newSpeaker, lineIndex, selectionStart, selectionLength));
    }

    /// <summary>
    /// The part of the line's text that is selected: its offset in the line's displayed text and its length (0 when
    /// nothing in this line is selected), and whether the selection also reaches into another line.
    /// </summary>
    private (int Start, int Length, bool SpansLines) SelectionInLine(Paragraph paragraph)
    {
        var selection = TranscriptBox.Selection;
        if (selection.IsEmpty || selection.Start.CompareTo(paragraph.ContentEnd) >= 0 || selection.End.CompareTo(paragraph.ContentStart) <= 0)
            return (0, 0, false);
        var text = selection.Text.Trim('\r', '\n');
        if (text.Contains('\n'))
            return (0, 0, true);
        var from = selection.Start.CompareTo(paragraph.ContentStart) < 0 ? paragraph.ContentStart : selection.Start;
        return (new TextRange(paragraph.ContentStart, from).Text.Length, text.Length, false);
    }

    /// <summary>A menu item that moves the line at <paramref name="lineIndex"/>, or only the selected part of it when <paramref name="selectionLength"/> is above 0, to <paramref name="speaker"/>; underscores in the header are doubled so that they are not taken for access keys.</summary>
    private MenuItem MoveLineItem(string header, string speaker, int lineIndex, int selectionStart, int selectionLength)
    {
        var shown = transcript;
        var item = new MenuItem { Header = header.Replace("_", "__") };
        item.Click += async (_, _) => await MoveLineTo(shown, lineIndex, selectionStart, selectionLength, speaker);
        return item;
    }

    /// <summary>
    /// Moves the line, or only the selected part of it, to another speaker and saves the text. The move is skipped if
    /// the text has changed since the menu was opened, because the line number then no longer points at the same line.
    /// </summary>
    private async Task MoveLineTo(string shownTranscript, int lineIndex, int selectionStart, int selectionLength, string speaker)
    {
        var moveSelection = selectionLength > 0;
        var wordTracks = moveSelection ? await LoadWordTracksAsync() : null;
        if (transcriptPath is not { } path || transcript != shownTranscript || activeRuns.Any) return;
        var text = moveSelection
            ? TranscriptBuilder.MoveSelection(transcript, lineIndex, selectionStart, selectionLength, speaker, wordTracks)
            : TranscriptBuilder.MoveLine(transcript, lineIndex, speaker);
        var moved = moveSelection ? "Valittu teksti siirretty" : "Rivi siirretty";
        SaveEditedTranscript(text, path, $"{moved} puhujalle {speaker} ja tallennettu: {Path.GetFileName(path)}", $"{moved} puhujalle {speaker} näytöllä, mutta tiedostoa ei voitu kirjoittaa");
    }

    /// <summary>
    /// The timed words of the Whisper cache of the shown transcript's recording, or null when there is no cache or it
    /// cannot be read; the moved text then gets the time of its original line.
    /// </summary>
    private async Task<List<IReadOnlyList<TimedWord>>?> LoadWordTracksAsync()
    {
        if (transcriptAudioPath is not { } audio) return null;
        try
        {
            return await Task.Run(async () => await WhisperCache.LoadAsync(audio, CancellationToken.None) is { } cached ? TranscriptBuilder.WordTracks(cached) : null);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"The Whisper cache could not be read for word timings: {ex.GetType().Name}");
            return null;
        }
    }

    private void OnTranscriptDoubleClick(object sender, MouseButtonEventArgs e) =>
        PlayLine(TranscriptBox.GetPositionFromPoint(e.GetPosition(TranscriptBox), snapToText: true)?.Paragraph);

    private void OnTranscriptKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        PlayLine(TranscriptBox.CaretPosition.Paragraph);
        e.Handled = true;
    }

    /// <summary>
    /// Korvaa tekstikentän oman kopioinnin (Ctrl+C, pikavalikko) pelkällä tekstillä, jotta korostuksen alleviivaus
    /// ja taustaväri eivät siirry RTF-muotoiluna esimerkiksi Wordiin tai sähköpostiin. Tekstin vetäminen kentästä
    /// estetään samasta syystä.
    /// </summary>
    private void OnTranscriptCopying(object sender, DataObjectCopyingEventArgs e)
    {
        e.CancelCommand();
        if (!e.IsDragDrop && !TranscriptBox.Selection.IsEmpty)
            CopyToClipboard(UncertainWords.Clean(TranscriptBox.Selection.Text));
    }

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || player is null) return;
        StopPlayback();
        e.Handled = true;
    }

    private void OnStopPlaybackClick(object sender, RoutedEventArgs e) => StopPlayback();

    /// <summary>
    /// Soittaa litteroinnin äänitettä puheenvuororivin alusta valitulla äänilähdöllä; edellinen toisto loppuu.
    /// Nauhoituksen aikana toisto estetään, koska kaiuttimien ääni tallentuisi äänitteeseen. Stereoäänite
    /// miksataan monoksi, jotta oma ja muiden puhe kuuluvat molemmista korvista.
    /// </summary>
    private void PlayLine(Paragraph? line)
    {
        if (line?.Tag is not TimeSpan start) return;
        if (recorder is not null || saving)
        {
            ShowStatus("Toisto ei ole käytettävissä nauhoituksen aikana, koska se tallentuisi äänitteeseen.");
            return;
        }
        if (transcriptAudioPath is not { } audio || !File.Exists(audio))
        {
            ShowStatus($"Äänitettä ei löydy, joten riviä ei voi kuunnella: {transcriptAudioPath}");
            return;
        }
        StopPlayback();
        try
        {
            playbackReader = new AudioFileReader(audio) { CurrentTime = start };
            playbackDevice = (settings.OutputId is { } id ? AudioDevices.ById(id) : null) ?? AudioDevices.DefaultOutput()
                ?? throw new InvalidOperationException("äänilähtöä ei löytynyt");
            player = new WasapiPlayerBuilder().WithDevice(playbackDevice).Build();
            player.PlaybackStopped += OnPlaybackStopped;
            player.Init(TranscriptionJob.MixToMono(playbackReader).ToWaveProvider16());
            player.Play();
        }
        catch (Exception ex)
        {
            StopPlayback();
            ShowStatus($"Äänitettä ei voitu toistaa: {ex.Message}");
            return;
        }
        StopPlaybackButton.Visibility = Visibility.Visible;
        ShowStatus($"Toistetaan kohdasta {start:hh\\:mm\\:ss} · Esc pysäyttää");
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (sender != player) return;
        StopPlayback();
        if (e.Exception is not null)
            ShowStatus($"Toisto keskeytyi: {e.Exception.Message}");
    }

    /// <summary>
    /// Lopettaa toiston ja vapauttaa soittimen, äänitteen ja laitteen. Jos toisto oli käynnissä, tilarivin
    /// "Toistetaan kohdasta…" palautuu valmiiksi. Soittimen Dispose odottaa toistosäikeen pysähtymistä, mikä
    /// kestää vain puskurin verran, joten se tehdään UI-säikeessä.
    /// </summary>
    private void StopPlayback()
    {
        var wasPlaying = player is not null;
        if (player is not null)
        {
            player.PlaybackStopped -= OnPlaybackStopped;
            player.Dispose();
            player = null;
        }
        playbackReader?.Dispose();
        playbackReader = null;
        playbackDevice?.Dispose();
        playbackDevice = null;
        StopPlaybackButton.Visibility = Visibility.Collapsed;
        if (wasPlaying)
            ShowStatus(IdleStatus);
    }

    /// <summary>Puhujamäärä 1–50 tai tyhjä; muu syöte tyhjennetään ja kerrotaan.</summary>
    private void OnSpeakerCountChanged(object sender, RoutedEventArgs e)
    {
        var text = SpeakerCountBox.Text.Trim();
        int? count = text.Length == 0 ? null : int.TryParse(text, out var n) && n is >= 1 and <= 50 ? n : null;
        if (text.Length > 0 && count is null)
        {
            SpeakerCountBox.Text = "";
            ShowStatus("Puhujien enimmäismäärä: anna luku 1–50 tai jätä tyhjäksi.");
        }
        if (count == settings.SpeakerCount) return;
        settings.SpeakerCount = count;
        SaveSettings();
    }

    private void OnMeetingModeChanged(object sender, SelectionChangedEventArgs e)
    {
        var mode = (MeetingMode)Math.Max(0, MeetingModeBox.SelectedIndex);
        ShowSpeakerCountLabel(mode);
        if (mode == settings.MeetingMode) return;
        settings.MeetingMode = mode;
        SaveSettings();
    }

    /// <summary>Vaihtaa puhujamääräkentän otsikon, ohjeen ja saavutettavuusnimen palaveritilan mukaiseksi.</summary>
    private void ShowSpeakerCountLabel(MeetingMode mode)
    {
        var (caption, help) = SpeakerCountLabel.For(mode);
        SpeakerCountCaption.Text = caption;
        SpeakerCountInfo.ToolTip = help;
        System.Windows.Automation.AutomationProperties.SetName(SpeakerCountBox, caption);
    }

    private void OnVocabularyChanged(object sender, RoutedEventArgs e)
    {
        var vocabulary = string.IsNullOrWhiteSpace(VocabularyBox.Text) ? null : VocabularyBox.Text.Trim();
        if (vocabulary == settings.Vocabulary) return;
        settings.Vocabulary = vocabulary;
        SaveSettings();
    }

    private async void OnTranscribeFileClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Äänitiedostot (*.wav;*.mp3;*.m4a;*.wma)|*.wav;*.mp3;*.m4a;*.wma|Kaikki tiedostot (*.*)|*.*", InitialDirectory = settings.OutputFolder };
        if (dialog.ShowDialog(this) == true)
        {
            faultReason = null;
            await TranscribeAsync(dialog.FileName, StartTimeFromFileName(dialog.FileName));
        }
    }

    private static DateTime StartTimeFromFileName(string path)
    {
        var name = Path.GetFileName(path);
        return name.Length >= 16 && DateTime.TryParseExact(name[..16], "yyyy-MM-dd HH-mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : File.GetCreationTime(path);
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        if (transcript.Length > 0)
            CopyToClipboard(UncertainWords.Clean(transcript));
    }

    /// <summary>Kopioi pelkän tekstin leikepöydälle ja kertoo tuloksen tilarivillä.</summary>
    private void CopyToClipboard(string text)
    {
        try
        {
            Clipboard.SetText(text);
            ShowStatus("Kopioitu leikepöydälle");
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            ShowStatus("Leikepöytä on toisen sovelluksen käytössä, yritä uudelleen.");
        }
    }

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(settings.OutputFolder);
            Process.Start(new ProcessStartInfo(settings.OutputFolder) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            ShowStatus($"Kansiota ei voitu avata: {ex.Message}");
        }
    }

    private void OnDeviceChanged(object sender, SelectionChangedEventArgs e)
    {
        settings.MicrophoneId = MicrophoneBox.SelectedValue as string;
        settings.OutputId = OutputBox.SelectedValue as string;
        SaveSettings();
    }

    /// <summary>
    /// Päivittää laitelistan avattaessa, jotta käynnistyksen jälkeen kytketyt laitteet näkyvät. Yksinkertaisen
    /// näkymän valikko päivittää koko näkymän valikon, jonka listaan ja valintaan se on sidottu.
    /// </summary>
    private void OnDeviceDropDownOpened(object? sender, EventArgs e)
    {
        var isMicrophone = sender == MicrophoneBox || sender == SimpleMicrophoneBox;
        var box = isMicrophone ? MicrophoneBox : OutputBox;
        var selected = box.SelectedValue;
        box.ItemsSource = isMicrophone ? AudioDevices.Microphones() : AudioDevices.Outputs();
        box.SelectedValue = selected;
    }

    private void OnBrowseFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { InitialDirectory = settings.OutputFolder };
        if (dialog.ShowDialog(this) != true) return;
        settings.OutputFolder = dialog.FolderName;
        OutputFolderBox.Text = dialog.FolderName;
        SaveSettings();
    }

    private void OnBrowseModelClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Whisper GGML -mallit (*.bin)|*.bin", InitialDirectory = ModelStore.Folder };
        if (dialog.ShowDialog(this) != true) return;
        settings.WhisperModelPath = dialog.FileName;
        SaveSettings();
        ShowCurrentModel();
    }

    private void SaveSettings()
    {
        try
        {
            settings.Save(Settings.DefaultPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowStatus($"Asetuksia ei voitu tallentaa: {ex.Message}");
        }
    }

    private async void OnRetryDownloadClick(object sender, RoutedEventArgs e) => await EnsureModelsAsync();

    private async Task EnsureModelsAsync()
    {
        if (ModelStore.AllPresent()) return;
        TranscribeFileButton.IsEnabled = false;
        RetryDownloadButton.Visibility = Visibility.Collapsed;
        try
        {
            await ModelStore.EnsureDownloadedAsync(DownloadProgress(), CancellationToken.None);
            ShowStatus("Valmis");
            TranscribeFileButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            ShowStatus($"Mallien lataus epäonnistui: {ex.Message}");
            RetryDownloadButton.Visibility = Visibility.Visible;
        }
    }

    /// <summary>
    /// Täyttää laitelistat. Tallennetut tunnisteet luetaan talteen ennen valintoja, koska ensimmäinen
    /// valinta laukaisee OnDeviceChanged-tallennuksen, joka muuten nollaisi vielä valitsemattoman laitteen.
    /// Jos tallennettua laitetta ei enää ole, valitaan viestintäroolin oletuslaite.
    /// </summary>
    private void FillDevices()
    {
        var microphoneId = settings.MicrophoneId;
        var outputId = settings.OutputId;
        MicrophoneBox.ItemsSource = AudioDevices.Microphones();
        OutputBox.ItemsSource = AudioDevices.Outputs();
        MicrophoneBox.SelectedValue = microphoneId;
        if (MicrophoneBox.SelectedItem is null) MicrophoneBox.SelectedValue = AudioDevices.DefaultMicrophone()?.ID;
        OutputBox.SelectedValue = outputId;
        if (OutputBox.SelectedItem is null) OutputBox.SelectedValue = AudioDevices.DefaultOutput()?.ID;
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

    /// <summary>
    /// Näyttää puhe tekstiksi -vaiheen edistymisen tehtäväpalkissa. Vaiheen valmistuttua palkki muuttuu
    /// määrittelemättömäksi, koska puhujantunnistuksen jäljellä olevaa kestoa ei tiedetä.
    /// </summary>
    private void ShowTaskbarProgress(double value)
    {
        TaskbarItemInfo.ProgressState = value >= 1
            ? System.Windows.Shell.TaskbarItemProgressState.Indeterminate
            : System.Windows.Shell.TaskbarItemProgressState.Normal;
        TaskbarItemInfo.ProgressValue = value;
    }

    /// <summary>Vilkuttaa tehtäväpalkin painiketta, kunnes käyttäjä tuo ikkunan esiin; aktiivisessa ikkunassa ei tehdä mitään.</summary>
    private void FlashIfInactive()
    {
        if (IsActive) return;
        var info = new FlashInfo
        {
            Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<FlashInfo>(),
            Window = new System.Windows.Interop.WindowInteropHelper(this).Handle,
            Flags = FlashTray | FlashUntilForeground,
        };
        _ = FlashWindowEx(ref info);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool FlashWindowEx(ref FlashInfo info);

    /// <summary>Win32:n FLASHWINFO-rakenne.</summary>
    private struct FlashInfo
    {
        public uint Size;
        public IntPtr Window;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    /// <summary>Puoliläpinäkyvä keltainen, jonka päällä teksti erottuu sekä vaaleassa että tummassa teemassa.</summary>
    private static System.Windows.Media.Brush CreateUncertainBackground()
    {
        var brush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x59, 0xFF, 0xB9, 0x00));
        brush.Freeze();
        return brush;
    }

    /// <summary>Kuunneltavan rivin tyyli: hiiren alla rivi korostuu ja osoitin muuttuu kädeksi, jotta rivin voi tunnistaa napsautettavaksi.</summary>
    private static Style CreatePlayableLineStyle()
    {
        var hover = new Trigger { Property = ContentElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(TextElement.BackgroundProperty, new DynamicResourceExtension("SubtleFillColorSecondaryBrush")));
        var style = new Style(typeof(Paragraph));
        style.Setters.Add(new Setter(FrameworkContentElement.CursorProperty, Cursors.Hand));
        style.Triggers.Add(hover);
        style.Seal();
        return style;
    }

    private void ShowTranscriptionStatus(string message)
    {
        transcriptionStatus = message;
        RenderStatus();
    }

    private void ShowStatus(string message)
    {
        generalStatus = message;
        RenderStatus();
    }

    /// <summary>
    /// Tilarivi: "Nauhoittaa", litteroinnin tila ja yleisviesti (esim. mallin latauksen edistyminen) näkyvät
    /// yhtä aikaa; pelkkä "Valmis" näytetään vain, kun mitään muuta ei ole käynnissä.
    /// </summary>
    private void RenderStatus()
    {
        var parts = new List<string>();
        if (recorder is not null && !saving) parts.Add(recorder.IsPaused ? "Tauolla" : "Nauhoittaa");
        if (recorder is not null && !saving && silenceWarning is not null) parts.Add(silenceWarning);
        if (ScheduleStatus() is { } schedule) parts.Add(schedule);
        if (transcriptionStatus is not null) parts.Add(transcriptionStatus);
        if (generalStatus != IdleStatus || parts.Count == 0) parts.Add(generalStatus);
        StatusText.Text = string.Join(" · ", parts);
    }

    private Recorder? recorder;
    private DateTime recorderStartedAt;
    private bool saving;
    private const string SavingStatus = "Tallennetaan äänitettä…";
    private static readonly System.Windows.Media.Brush RecordingRed = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE8, 0x11, 0x23));
    private string? transcriptPath;
    private string transcript = "";
    private string? transcriptAudioPath;
    private string? microphoneName;
    private const string CancelTranscriptionText = "Peruuta litterointi";
    private const string CancelReseparationText = "Peruuta erottelu";
    private const string ReseparateHelp =
        "Erottelee puhujat äänitteestä uudelleen ilman uutta puheentunnistusta. Puhujien enimmäismääräksi tulee puhujamääräkentän luku. " +
        "Puhujille antamasi nimet ja siirtämäsi rivit nollautuvat, koska uusi jako voi tarkoittaa muita henkilöitä; oma nimesi etäpalaverissa säilyy.";
    private WasapiPlayer? player;
    private AudioFileReader? playbackReader;
    private MMDevice? playbackDevice;
    private static readonly System.Windows.Media.Brush UncertainBackground = CreateUncertainBackground();
    private static readonly Style PlayableLineStyle = CreatePlayableLineStyle();
    private const string UncertainHelp =
        "Epävarma sana: puheentunnistus ei ollut varma, mitä tässä sanottiin, joten sana voi olla väärin. " +
        "Tarkista kuuntelemalla: kaksoisnapsauta riviä. Korostus näkyy vain tässä, ei tallennetussa tekstissä eikä kopioidessa.";
    private const string UncertainSpeakerHelp =
        "Epävarma puhuja: puhujantunnistus ei ollut varma, kuka tämän rivin sanoi, joten puhuja voi olla väärä. " +
        "Tarkista kuuntelemalla: kaksoisnapsauta riviä. Jos puhuja on väärä, napsauta riviä hiiren oikealla painikkeella ja valitse Siirrä puhujalle…. " +
        "Korostus näkyy vain tässä, ei tallennetussa tekstissä eikä kopioidessa.";
    private const string SelectionSpansLinesHelp =
        "Valinta ulottuu usealle riville. Valitse teksti yhdeltä riviltä, tai poista valinta, jolloin koko rivi siirtyy.";
    private string? faultReason;
    private string? transcriptionStatus;
    private string generalStatus = IdleStatus;
    private const string IdleStatus = "Valmis";
    private readonly ActiveRuns activeRuns = new();
    private readonly Settings settings = Settings.Load(Settings.DefaultPath);
    private readonly DispatcherTimer levelTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private const string CustomModelItem = "Oma tiedosto";
    private IReadOnlyList<ModelFile> outdatedModels = [];
    private static readonly TimeSpan UpdateCheckDelay = TimeSpan.FromMinutes(1);

    /// <summary>Puhujan nimeämisrivi: alkuperäinen tunniste ("Puhuja 1") ja käyttäjän antama nimi.</summary>
    private sealed class SpeakerName(string label)
    {
        public string Label { get; } = label;
        public string? Name { get; set; }
    }
    private const int DwmaSystemBackdropType = 38;
    private const int MicaBackdrop = 2;
    private string? silenceWarning;
    private bool transcriptRevealed;
    private DateTime? scheduledStart;
    private DateTime? scheduledEnd;
    private readonly DispatcherTimer scheduleTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;
    private const uint FlashTray = 0x00000002;
    private const uint FlashUntilForeground = 0x0000000C;
}
