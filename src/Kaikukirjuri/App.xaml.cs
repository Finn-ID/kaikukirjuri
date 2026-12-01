using System.Windows;
using System.Windows.Threading;

namespace Kaikukirjuri;

/// <summary>
/// Sovelluksen käynnistys; Fluent-teema asetetaan App.xaml:ssa (ThemeMode="System").
/// Käsittelemätön poikkeus käyttöliittymäsäikeellä näytetään käyttäjälle eikä kaada sovellusta,
/// jotta käynnissä oleva nauhoitus tai jonossa oleva litterointi ei katoa.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandledException;
        base.OnStartup(e);
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        MessageBox.Show($"Odottamaton virhe: {e.Exception.Message}", "Kaikukirjuri", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
