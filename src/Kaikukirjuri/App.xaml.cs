using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Kaikukirjuri.Transcription;

namespace Kaikukirjuri;

/// <summary>
/// Sovelluksen käynnistys; Fluent-teema asetetaan App.xaml:ssa (ThemeMode="System").
/// Käsittelemätön poikkeus käyttöliittymäsäikeellä näytetään käyttäjälle eikä kaada sovellusta,
/// jotta käynnissä oleva nauhoitus tai jonossa oleva litterointi ei katoa.
/// Käynnistyksessä taustalla poistetaan kaatumisen jälkeen jääneet Whisper-välimuistit, ellei toinen Kaikukirjuri-instanssi ole käynnissä.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandledException;
        base.OnStartup(e);
        _ = DeleteLeftoverCachesAsync();
    }

    /// <summary>
    /// Deletes the Whisper caches left behind by an earlier run on a background thread, unless another instance of the
    /// app is running and may still use them. The cleanup is housekeeping, so an unexpected
    /// failure is only written to the trace log and never reaches the user or ends the app.
    /// </summary>
    private static Task DeleteLeftoverCachesAsync() => Task.Run(() =>
    {
        try
        {
            WhisperCache.DeleteLeftovers(AnotherInstanceIsRunning);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"The Whisper cache cleanup failed: {ex.GetType().Name}");
        }
    });

    /// <summary>Whether another Kaikukirjuri process (not this one) is running.</summary>
    internal static bool AnotherInstanceIsRunning()
    {
        var others = Process.GetProcessesByName("Kaikukirjuri").Where(process => process.Id != Environment.ProcessId).ToList();
        others.ForEach(process => process.Dispose());
        return others.Count > 0;
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        MessageBox.Show($"Odottamaton virhe: {e.Exception.Message}", "Kaikukirjuri", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
