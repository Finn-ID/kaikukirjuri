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
    /// <summary>Speaker count 1–50 or empty; other input is cleared and reported.</summary>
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

    /// <summary>Changes the caption, help and accessibility name of the speaker count field to match the meeting mode.</summary>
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
    /// Refreshes the device list when it is opened, so that devices connected after startup are shown. The simple
    /// view's menu refreshes the menu of the full view, to whose list and selection it is bound.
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
    /// Fills the device lists. The saved identifiers are read into variables before the selections, because the first
    /// selection triggers the OnDeviceChanged save, which would otherwise reset the device that is not yet selected.
    /// If the saved device no longer exists, the default device of the communications role is selected.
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
