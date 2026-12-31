using System.Windows;

namespace TempCleaner;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--system-scan", ..])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(Task.Run(() => SystemSession.RunWorker(e.Args)).GetAwaiter().GetResult());
            return;
        }
        bool system = e.Args.SequenceEqual(["--system"]);
        string path = AppPreferences.FilePath;
        string systemPath = System.IO.Path.ChangeExtension(path, "system.json");
        var preferences = AppPreferences.Load(system && System.IO.File.Exists(systemPath) ? systemPath : path);
        bool hungarian = preferences.Language == "hu";
        try
        {
            if (e.Args.Length > 0 && !system)
                throw new ArgumentException(hungarian ? "Ismeretlen indítási argumentum." : "Unknown startup argument.");
            if (system && !CleanupCatalog.IsAdministrator())
                throw new UnauthorizedAccessException(hungarian
                    ? "A rendszerkarbantartáshoz rendszergazdai jóváhagyás szükséges."
                    : "System cleanup requires administrator approval.");

            MainWindow = new MainWindow(system, hungarian, preferences.Animations, preferences) { PreferencesPath = system ? systemPath : path };
            MainWindow.Show();
        }
        catch (Exception error) when (error is ArgumentException or System.IO.IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(error.Message, "TempCleaner", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }
}
