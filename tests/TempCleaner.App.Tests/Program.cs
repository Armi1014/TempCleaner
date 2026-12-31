using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using TempCleaner;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("hu-HU");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var fixture = Directory.CreateTempSubdirectory("tc_settings_");
        string path = Path.Combine(fixture.FullName, "preferences.json");
        try
        {
            var defaults = AppPreferences.Load(path);
            Check(defaults == new AppPreferences("en", true), "English is the default even on Hungarian Windows.");
            File.WriteAllText(path, "{invalid");
            Check(AppPreferences.Load(path) == defaults, "Invalid preferences fall back to defaults.");
            File.Delete(path);

            var window = new MainWindow(false, false) { PreferencesPath = path };
            var rows = window.TargetsView.Items.Cast<TargetRow>().ToArray();
            rows[2].Selected = true;
            Click(window.PathButton);
            Click(window.SettingsButton);
            window.HungarianOption.IsChecked = true;
            Click(window.DiscardButton);
            Check(!File.Exists(path) && window.SettingsLabel.Text == "Settings", "Cancel discards edits.");

            Click(window.SettingsButton);
            window.HungarianOption.IsChecked = true;
            window.MotionOption.IsChecked = false;
            Click(window.SaveButton);
            var saved = AppPreferences.Load(path);
            Check(saved == new AppPreferences("hu", false) && window.SettingsLabel.Text == "Beállítások"
                && !window.MotionEnabled, "Language and motion apply on save and persist.");
            var localized = window.TargetsView.Items.Cast<TargetRow>().ToArray();
            Check(localized.Select(row => row.Selected).SequenceEqual(rows.Select(row => row.Selected))
                && localized.All(row => row.Subtitle == row.Target.Path), "Selection and path display survive localization.");
            window.Close();

            var system = new MainWindow(true, saved.Language == "hu", saved.Animations) { PreferencesPath = path };
            Check(system.SettingsLabel.Text == "Beállítások" && !system.MotionEnabled,
                "The system view uses the saved preferences.");
            Click(system.SettingsButton);
            system.EnglishOption.IsChecked = true;
            system.MotionOption.IsChecked = true;
            Click(system.SaveButton);
            Check(system.SettingsLabel.Text == "Settings" && AppPreferences.Load(path) == defaults,
                "Saving again replaces the existing preferences.");
            system.Close();
        }
        finally
        {
            File.Delete(path);
            fixture.Delete();
            app.Shutdown();
        }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Check(bool success, string scenario)
    {
        if (!success) throw new InvalidOperationException(scenario);
        Console.WriteLine($"PASS  {scenario}");
    }
}
