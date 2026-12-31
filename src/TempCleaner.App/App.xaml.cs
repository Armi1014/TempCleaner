using System.Windows;

namespace TempCleaner;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool system = e.Args.SequenceEqual(["--system"]);
        var preferences = AppPreferences.Load(AppPreferences.FilePath);
        bool hungarian = preferences.Language == "hu";
        try
        {
            if (e.Args.Length > 0 && !system)
                throw new ArgumentException(hungarian ? "Ismeretlen indítási argumentum." : "Unknown startup argument.");
            if (system && !CleanupCatalog.IsAdministrator())
                throw new UnauthorizedAccessException(hungarian
                    ? "A rendszerkarbantartáshoz rendszergazdai jóváhagyás szükséges."
                    : "System cleanup requires administrator approval.");

            MainWindow = new MainWindow(system, hungarian, preferences.Animations);
            MainWindow.Show();
        }
        catch (Exception error) when (error is ArgumentException or System.IO.IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(error.Message, "TempCleaner", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }
}
