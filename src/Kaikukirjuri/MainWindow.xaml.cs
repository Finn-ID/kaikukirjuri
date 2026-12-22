using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Kaikukirjuri.Transcription;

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
        Application.Current.SessionEnding += OnSessionEnding;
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
    /// Asks before something is cut short, and saves a running recording. What is running is looked at again after the
    /// answer, because a scheduled recording can start or end while the question is open.
    /// </summary>
    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!saving && !sessionEnding && !MayClose())
        {
            e.Cancel = true;
            return;
        }
        if (saving)
        {
            e.Cancel = true;
            ShowStatus("Äänitettä tallennetaan, sulje ikkuna hetken kuluttua.");
            return;
        }
        SaveRunningRecording();
        activeRuns.CancelAll();
        StopPlayback();
        WhisperCache.Delete(transcriptAudioPath);
        // A transcription that was cut short can have a cache of its own.
        WhisperCache.DeleteLeftovers(App.AnotherInstanceIsRunning);
    }

    /// <summary>
    /// Saves a running recording when Windows shuts down or the user signs out, before Windows gets the permission to go
    /// on. The window then closes without a question, because it closes whatever the answer is, and Windows can end the
    /// app while the question is still open.
    /// </summary>
    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
    {
        sessionEnding = true;
        if (!saving) SaveRunningRecording();
    }

    /// <summary>
    /// Saves the recording if one is running. Blocks the UI thread, because a background task would be cut off when the
    /// app ends.
    /// </summary>
    private void SaveRunningRecording()
    {
        if (recorder is not null) FinishRecording(SaveRecording(recorder, TitleBox.Text));
    }

    /// <summary>Asks about everything that closing would cut short, one question at a time.</summary>
    private bool MayClose() =>
        (recorder is null || Confirm("Nauhoitus on käynnissä. Pysäytetäänkö nauhoitus ja suljetaanko sovellus?\n\nÄänite tallennetaan, mutta se litteroidaan vasta, kun avaat sen myöhemmin napista Litteroi tiedosto…"))
        && (scheduledStart is null || Confirm("Nauhoitus on ajastettu, mutta se ei käynnisty, jos sovellus suljetaan. Suljetaanko silti?"))
        && (!activeRuns.Any || Confirm("Litterointi tai puhujien erottelu on kesken ja keskeytyy, jos sovellus suljetaan. Suljetaanko silti?"));

    /// <summary>Whether the user answers yes to the question.</summary>
    private bool Confirm(string question) =>
        MessageBox.Show(this, question, "Kaikukirjuri", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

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

    private bool sessionEnding;
    private string? transcriptionStatus;
    private string generalStatus = IdleStatus;
    private const string IdleStatus = "Valmis";
    private const int DwmaSystemBackdropType = 38;
    private const int MicaBackdrop = 2;
}
