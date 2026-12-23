using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Kaikukirjuri.Transcription;

namespace Kaikukirjuri;

/// <summary>
/// The application's only window: device choices, recording, the progress of the transcription, the finished text and the settings.
/// The status line shows the state of the recording and of the transcription running in the background at the same time.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>Starting and stopping a recording: the button and Ctrl+R.</summary>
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
    /// Shows either the simple view (start, stop, scheduling and the finished text to copy) or the whole
    /// user interface. All controls exist in both, so the devices and settings are in use in the
    /// simple view too.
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
    /// Asks DWM for the Mica backdrop for the whole window. The window background is transparent and the frame is extended into the content
    /// (WindowChrome), so the material shows both in the title bar and between the cards. On an older
    /// Windows the call fails harmlessly and the background stays the solid colour of the theme.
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
    /// Saves a running recording, and a transcript that could not be saved earlier, when Windows shuts down or the user
    /// signs out, before Windows gets the permission to go on. The window then closes without a question, because it closes
    /// whatever the answer is, and Windows can end the app while the question is still open.
    /// </summary>
    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
    {
        sessionEnding = true;
        if (!saving) SaveRunningRecording();
        SaveUnsavedTranscript();
    }

    /// <summary>
    /// Saves the recording if one is running. Blocks the UI thread, because a background task would be cut off when the
    /// app ends.
    /// </summary>
    private void SaveRunningRecording()
    {
        if (recorder is not null) FinishRecording(SaveRecording(recorder, TitleBox.Text));
    }

    /// <summary>
    /// Asks about everything that closing would cut short or lose, one question at a time. The transcript is the last one,
    /// because a new one can become ready while an earlier question is open.
    /// </summary>
    private bool MayClose() =>
        (recorder is null || Confirm("Nauhoitus on käynnissä. Pysäytetäänkö nauhoitus ja suljetaanko sovellus?\n\nÄänite tallennetaan, mutta se litteroidaan vasta, kun avaat sen myöhemmin napista Litteroi tiedosto…"))
        && (scheduledStart is null || Confirm("Nauhoitus on ajastettu, mutta se ei käynnisty, jos sovellus suljetaan. Suljetaanko silti?"))
        && (!activeRuns.Any || Confirm("Litterointi tai puhujien erottelu on kesken ja keskeytyy, jos sovellus suljetaan. Suljetaanko silti?"))
        && (SaveUnsavedTranscript() || Confirm("Litteroinnissa on tekstiä, jota ei voitu tallentaa ja joka häviää, jos sovellus suljetaan. Voit vastata Ei ja kopioida tekstin talteen napista Kopioi leikepöydälle. Suljetaanko silti?"));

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
    /// The status line: "Nauhoittaa", a problem with a recording, the transcription state and the general message (e.g.
    /// model download progress) are shown at the same time; a plain "Valmis" is shown only when nothing else is going on.
    /// </summary>
    private void RenderStatus()
    {
        var parts = new List<string>();
        if (IsRecording) parts.Add(recorder!.IsPaused ? "Tauolla" : "Nauhoittaa");
        if (IsRecording && silenceWarning is not null) parts.Add(silenceWarning);
        if (ScheduleStatus() is { } schedule) parts.Add(schedule);
        if (recordingProblem is not null) parts.Add(recordingProblem);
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
