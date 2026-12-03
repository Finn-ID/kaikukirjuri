using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Kaikukirjuri.Transcription;

namespace Kaikukirjuri;

/// <summary>
/// Sovelluksen käynnistys; Fluent-teema asetetaan App.xaml:ssa (ThemeMode="System").
/// Käsittelemätön poikkeus käyttöliittymäsäikeellä näytetään käyttäjälle eikä kaada sovellusta,
/// jotta käynnissä oleva nauhoitus tai jonossa oleva litterointi ei katoa.
/// Käynnistyksessä taustalla poistetaan yli 30 päivää vanhat Whisper-välimuistit.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandledException;
        base.OnStartup(e);
        _ = DeleteExpiredCachesAsync();
    }

    /// <summary>
    /// Deletes the expired Whisper caches on a background thread. The cleanup is housekeeping, so an unexpected
    /// failure is only written to the trace log and never reaches the user or ends the app.
    /// </summary>
    private static Task DeleteExpiredCachesAsync() => Task.Run(() =>
    {
        try
        {
            WhisperCache.DeleteExpired(DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"The Whisper cache cleanup failed: {ex.GetType().Name}");
        }
    });

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        MessageBox.Show($"Odottamaton virhe: {e.Exception.Message}", "Kaikukirjuri", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
