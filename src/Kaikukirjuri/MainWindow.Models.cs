using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Kaikukirjuri.Transcription;
using Microsoft.Win32;

namespace Kaikukirjuri;

/// <summary>The part of the window that downloads, chooses, updates, restores and removes the models.</summary>
public partial class MainWindow
{
    /// <summary>
    /// Checks in the background, a minute after startup, whether the source of the downloaded models has a newer
    /// file, and shows a notice. A network error or offline state is not shown to the user, and an unexpected
    /// error is written to the Trace log, because an optional check must not crash the application during a recording.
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
    /// Updates the models. Does not start during a recording or transcription. A recording can start during the update,
    /// because it does not use the models, and its transcription waits for <see cref="modelUpdate"/>, so that a file in
    /// use is not replaced.
    /// </summary>
    private async void OnUpdateModelsClick(object sender, RoutedEventArgs e)
    {
        if (!ModelFilesAreFree()) return;
        modelUpdate = UpdateModelsAsync();
        UpdateModelControls();
        await modelUpdate;
        UpdateModelControls();
        ShowModelUpdateNotice();
        ShowUnusedModels();
    }

    /// <summary>Turns off the controls that read or change model files while the models are being updated, and back on after it.</summary>
    private void UpdateModelControls()
    {
        TranscribeFileButton.IsEnabled = ModelBox.IsEnabled = ModelUpdateButton.IsEnabled = modelUpdate.IsCompleted;
        UpdateReseparateButton();
    }

    /// <summary>Downloads the updated models one at a time and tells the result on the status line; a failure ends the update but is not thrown.</summary>
    private async Task UpdateModelsAsync()
    {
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
    }

    /// <summary>
    /// Whether model files can be changed now: nothing is being recorded, saved, transcribed or downloaded. Tells the
    /// user when they cannot.
    /// </summary>
    private bool ModelFilesAreFree()
    {
        var free = recorder is null && !saving && !activeRuns.Any && modelUpdate.IsCompleted && TranscribeFileButton.IsEnabled && ModelBox.IsEnabled;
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

    /// <summary>Shows the progress of a model download on the status line.</summary>
    private Progress<(string File, double Fraction)> DownloadProgress() => new(p =>
        ShowStatus(p.Fraction < 0 ? $"Ladataan {p.File}…" : $"Ladataan {p.File} {p.Fraction * 100:0} %"));

    /// <summary>Fills the model menu with the catalogue and selects the one matching the settings; the user's own file appears as the choice "Oma tiedosto: nimi.bin".</summary>
    private void ShowCurrentModel()
    {
        var current = ModelStore.FindWhisperModel(settings.WhisperModelPath);
        var customLabel = current is null ? $"Oma tiedosto: {Path.GetFileName(settings.WhisperModelPath)}" : CustomModelItem;
        ModelBox.ItemsSource = ModelStore.WhisperModels.Cast<object>().Append(customLabel).ToList();
        ModelBox.SelectedItem = (object?)current ?? customLabel;
        ShowUnusedModels();
    }

    /// <summary>Choosing a catalogue model: it is downloaded if missing, and taken into use only after a successful download.</summary>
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

    private void OnBrowseModelClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Whisper GGML -mallit (*.bin)|*.bin", InitialDirectory = ModelStore.Folder };
        if (dialog.ShowDialog(this) != true) return;
        settings.WhisperModelPath = dialog.FileName;
        SaveSettings();
        ShowCurrentModel();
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

    private const string CustomModelItem = "Oma tiedosto";
    private IReadOnlyList<ModelFile> outdatedModels = [];

    /// <summary>The latest update of the models; completed when none is running.</summary>
    private Task modelUpdate = Task.CompletedTask;
    private static readonly TimeSpan UpdateCheckDelay = TimeSpan.FromMinutes(1);
}
