using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Kaikukirjuri.Transcription;
using Microsoft.Win32;

namespace Kaikukirjuri;

/// <summary>The part of the window that runs transcriptions and speaker separations, shows their progress and cancels them.</summary>
public partial class MainWindow
{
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

    private const string CancelTranscriptionText = "Peruuta litterointi";
    private const string CancelReseparationText = "Peruuta erottelu";
    private const string ReseparateHelp =
        "Erottelee puhujat äänitteestä uudelleen ilman uutta puheentunnistusta. Puhujien enimmäismääräksi tulee puhujamääräkentän luku. " +
        "Puhujille antamasi nimet ja siirtämäsi rivit nollautuvat, koska uusi jako voi tarkoittaa muita henkilöitä; oma nimesi etäpalaverissa säilyy.";
    private readonly ActiveRuns activeRuns = new();
    private const uint FlashTray = 0x00000002;
    private const uint FlashUntilForeground = 0x0000000C;
}
