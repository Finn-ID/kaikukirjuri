using System.Windows;
using Kaikukirjuri.Recording;

namespace Kaikukirjuri;

/// <summary>
/// The part of the window that helps when the microphone does not work: below the status line it shows
/// <see cref="MicrophoneHelp.Suggestion"/> and a button that opens the microphone settings of Windows. It appears
/// when a recording cannot be started, when the microphone track fails, and while the silent-microphone warning shows.
/// </summary>
public partial class MainWindow
{
    /// <summary>Shows or hides the microphone suggestion and its settings button.</summary>
    private void ShowMicrophoneHelp(bool show)
    {
        if (show)
        {
            MicrophoneHelpText.Text = MicrophoneHelp.Suggestion;
            MicrophoneHelpButton.Content = MicrophoneHelp.ButtonText;
        }
        MicrophoneHelpPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Opens the microphone settings. A failure is added to the suggestion, not to the status line, so that the error
    /// that brought the suggestion up stays visible.
    /// </summary>
    private void OnOpenMicrophoneSettingsClick(object sender, RoutedEventArgs e)
    {
        var failure = MicrophoneHelp.TryOpenSettings();
        MicrophoneHelpText.Text = failure is null ? MicrophoneHelp.Suggestion : $"{MicrophoneHelp.Suggestion} {failure}";
    }
}
