using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using Kaikukirjuri.Recording;
using Kaikukirjuri.Transcription;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Kaikukirjuri;

/// <summary>The part of the window that shows a finished transcript, lets the user correct its speakers and plays its lines.</summary>
public partial class MainWindow
{
    private void OnShowTranscriptClick(object sender, RoutedEventArgs e)
    {
        transcriptRevealed = true;
        ShowViewMode();
    }

    /// <summary>
    /// Shows a finished or edited transcript, and in the simple view its file name, or that it is not saved when the path
    /// is null. When a transcript that was not saved gets its file, the status line stops saying that it is not.
    /// </summary>
    /// <param name="saved">False when the file does not have the latest changes, because it could not be written.</param>
    private void ShowTranscript(string text, string? path, bool saved = true)
    {
        ShowTranscriptText(text);
        if (transcriptPath is null && path is not null && !activeRuns.Any) transcriptionStatus = null;
        if (saved) savedTranscript = path is null ? "" : text;
        transcriptPath = path;
        SimpleResultText.Text = path is null ? "Litterointi valmis, mutta tekstiä ei ole tallennettu" : $"Litterointi valmis: {Path.GetFileName(path)}";
        UpdateReseparateButton();
        SpeakerList.ItemsSource = TranscriptBuilder.Speakers(text).Select(s => new SpeakerName(s)).ToList();
        ShowViewMode();
    }

    /// <summary>
    /// Shows the marked text one paragraph per line. The paragraph of an utterance line stores the start time of the line
    /// for playback, and uncertain words are underlined and highlighted with a background colour, so that they stand out without colours too.
    /// When the speaker separation was not sure who spoke a line, the speaker name of the line is marked the same way.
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
    /// Replaces the speaker names in the visible text and writes the same text without the uncertainty marks to the transcript file.
    /// Naming two speakers the same merges them into one speaker.
    /// </summary>
    private void OnRenameSpeakersClick(object sender, RoutedEventArgs e)
    {
        if (SpeakerList.ItemsSource is not IEnumerable<SpeakerName> speakers) return;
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
        var path = TranscriptFilePath();
        SaveEditedTranscript(text, path, $"Puhujat nimetty ja tallennettu: {Path.GetFileName(path)}", "Nimet vaihdettu näytöllä, mutta tiedostoa ei voitu kirjoittaa");
    }

    /// <summary>The file of the shown transcript, or a new file in the current output folder when the transcript is not saved yet.</summary>
    private string TranscriptFilePath() => transcriptPath ?? TranscriptionJob.NewTextPath(settings.OutputFolder, transcriptAudioPath!);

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
            var backup = TranscriptFile.Write(path, text, savedTranscript);
            ShowTranscript(text, path);
            ShowStatus(backup is null ? savedMessage : $"{savedMessage}. Tiedostoa oli muokattu sovelluksen ulkopuolella, ja muokkaamasi versio on tallessa: {Path.GetFileName(backup)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowTranscript(text, transcriptPath, saved: false);
            ShowStatus($"{failedMessage}: {ex.Message}");
        }
        TranscriptBox.UpdateLayout();
        TranscriptBox.ScrollToVerticalOffset(offset);
    }

    /// <summary>
    /// Tries once more to save the shown transcript if it, or its latest changes, could not be saved. Returns false when
    /// they still are only in the app.
    /// </summary>
    private bool SaveUnsavedTranscript()
    {
        if (transcript == savedTranscript) return true;
        if (TranscriptFile.SaveAgain(transcriptPath, transcript, savedTranscript, transcriptAudioPath!, CurrentOptions()) is not { } path) return false;
        ShowTranscript(transcript, path);
        ShowStatus($"Aiemmin tallentamatta jäänyt teksti on nyt tallennettu: {path}");
        return true;
    }

    /// <summary>
    /// Called before a new transcript replaces the shown one. If the shown one still cannot be saved, asks whether to copy
    /// it, so that it does not disappear without a word. Another transcript can replace it while the question is open; the
    /// answer is then not about the shown text, which is checked again.
    /// </summary>
    private void KeepUnsavedTranscript()
    {
        while (!SaveUnsavedTranscript())
        {
            FlashIfInactive();
            var unsaved = transcript;
            var copy = Confirm("Uusi litterointi on valmis, mutta edellisessä on tekstiä, jota ei voitu tallentaa. Kopioidaanko edellinen teksti leikepöydälle, ennen kuin uusi korvaa sen?\n\nJos vastaat Ei, tallentamaton teksti häviää.");
            if (transcript == unsaved && (!copy || CopyToClipboard(UncertainWords.Clean(unsaved), "Edellinen teksti kopioitu leikepöydälle"))) return;
        }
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
        MoveLineMenu.IsEnabled = current is not null && !activeRuns.Any && !spansLines;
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
        if (transcript != shownTranscript || activeRuns.Any) return;
        var text = moveSelection
            ? TranscriptBuilder.MoveSelection(transcript, lineIndex, selectionStart, selectionLength, speaker, wordTracks)
            : TranscriptBuilder.MoveLine(transcript, lineIndex, speaker);
        var moved = moveSelection ? "Valittu teksti siirretty" : "Rivi siirretty";
        var path = TranscriptFilePath();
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
    /// Replaces the text box's own copying (Ctrl+C, context menu) with plain text, so that the underline and background colour of the highlighting
    /// are not carried as RTF formatting into Word or an email, for example. Dragging text out of the box
    /// is prevented for the same reason.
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
    /// Plays the recording of the transcript from the start of the utterance line with the chosen audio output; the previous playback stops.
    /// Playback is prevented during recording, because the sound of the speakers would end up in the recording. A stereo recording
    /// is mixed to mono, so that your own speech and that of others are heard in both ears.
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
    /// Stops playback and releases the player, the recording and the device. If playback was running, the status line
    /// goes from "Toistetaan kohdasta…" back to "Valmis". Disposing the player waits for the playback thread to stop, which
    /// takes only as long as the buffer, so it is done on the UI thread.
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

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        if (transcript.Length > 0)
            CopyToClipboard(UncertainWords.Clean(transcript));
    }

    /// <summary>Copies plain text to the clipboard and reports the result on the status line. Returns false when it failed.</summary>
    private bool CopyToClipboard(string text, string copiedMessage = "Kopioitu leikepöydälle")
    {
        try
        {
            Clipboard.SetText(text);
            ShowStatus(copiedMessage);
            return true;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            ShowStatus("Leikepöytä on toisen sovelluksen käytössä, yritä uudelleen.");
            return false;
        }
    }

    /// <summary>Opens the folder of the shown transcript, which can be the default folder, or the output folder when no transcript has a file.</summary>
    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        var folder = Path.GetDirectoryName(transcriptPath) ?? settings.OutputFolder;
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            ShowStatus($"Kansiota ei voitu avata: {ex.Message}");
        }
    }

    /// <summary>A translucent yellow on which the text stands out in both the light and the dark theme.</summary>
    private static System.Windows.Media.Brush CreateUncertainBackground()
    {
        var brush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x59, 0xFF, 0xB9, 0x00));
        brush.Freeze();
        return brush;
    }

    /// <summary>The style of a line that can be listened to: the line is highlighted under the mouse and the cursor changes to a hand, so that the line can be recognized as clickable.</summary>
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

    /// <summary>The file of the shown transcript; null when there is no transcript or it could not be saved.</summary>
    private string? transcriptPath;
    private string transcript = "";

    /// <summary>The shown transcript as it was last written to its file; empty when it has no file.</summary>
    private string savedTranscript = "";
    private string? transcriptAudioPath;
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

    /// <summary>A speaker naming row: the original label ("Puhuja 1") and the name the user gave.</summary>
    private sealed class SpeakerName(string label)
    {
        public string Label { get; } = label;
        public string? Name { get; set; }
    }

    private bool transcriptRevealed;
}
