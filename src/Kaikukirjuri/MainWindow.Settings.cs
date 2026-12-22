using System.IO;
using System.Windows;
using System.Windows.Controls;
using Kaikukirjuri.Recording;
using Kaikukirjuri.Transcription;
using Microsoft.Win32;

namespace Kaikukirjuri;

/// <summary>The part of the window that shows and saves the settings.</summary>
public partial class MainWindow
{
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

    private readonly Settings settings = Settings.Load(Settings.DefaultPath);
}
