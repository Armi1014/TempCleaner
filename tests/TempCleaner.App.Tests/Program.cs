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
            Check(saved is { Language: "hu", Animations: false, ShowPaths: true, Mode: "Custom" } && saved.Selected!.Contains("thumbnails") && window.SettingsLabel.Text == "Beállítások"
                && !window.MotionEnabled, "Language and motion apply on save and persist.");
            var localized = window.TargetsView.Items.Cast<TargetRow>().ToArray();
            Check(localized.Select(row => row.Selected).SequenceEqual(rows.Select(row => row.Selected))
                && localized.All(row => row.Subtitle == row.Target.Path), "Selection and path display survive localization.");
            Click(window.SettingsButton);
            window.GermanOption.IsChecked = true;
            window.AuroraOption.IsChecked = true;
            window.TrayOption.IsChecked = true;
            window.UpdatesOption.IsChecked = false;
            Click(window.SaveButton);
            Check(window.SettingsLabel.Text == "Einstellungen" && AppPreferences.Load(path) is
                { Theme: "Aurora", Tray: true, Updates: false, Language: "de" }, "Appearance and update settings persist.");
            Check(MainWindow.NewVersion("v1.0.1") != null && MainWindow.NewVersion("v1.0.0") == null &&
                MainWindow.NewVersion("v0.9.0") == null && MainWindow.NewVersion("v2.0.1-beta") == null &&
                MainWindow.NewVersion("https://example.com") == null, "Update check accepts only newer stable tags.");
            Check(window.ConfirmWarning.Text.Contains("Papierkorb") && window.ConfirmWarning.Text.Contains("nicht rückgängig"),
                "Permanent deletion warning is translated.");
            window.Close();

            var options = new AppPreferences("es", false)
            {
                Width = 874, Height = 584, Mode = "Custom", Selected = ["thumbnails"],
                Updates = false, Theme = "Ocean"
            };
            var restored = new MainWindow(false, false, false, options) { PreferencesPath = path };
            Check(restored.Width == Math.Min(874, SystemParameters.WorkArea.Width)
                && restored.Height == Math.Min(584, SystemParameters.WorkArea.Height)
                && restored.SettingsLabel.Text == "Ajustes", "Saved size and language restore on launch.");
            var categories = restored.TargetsView.Items.Cast<TargetRow>().ToArray();
            void Mode(RadioButton radio) => radio.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Mode(restored.GentleOption);
            Check(categories.Single(r => r.Selected).Target.Id == "user-temp", "Gentle limits selection to temp.");
            Mode(restored.DeepOption);
            Check(categories.Concat(restored.AppsView.Items.Cast<TargetRow>()).All(r => r.Selected), "Deep includes detected apps.");
            Mode(restored.RecommendedOption);
            Check(categories.Count(r => r.Selected) == 2 && !restored.AppsView.Items.Cast<TargetRow>().Any(r => r.Selected),
                "Recommended leaves app caches alone.");
            Mode(restored.CustomOption);
            Check(categories.Single(r => r.Selected).Target.Id == "thumbnails", "Custom choices survive preset switches.");
            restored.Close();

            var system = new MainWindow(true, saved.Language == "hu", saved.Animations) { PreferencesPath = path };
            Check(system.SettingsLabel.Text == "Beállítások" && !system.MotionEnabled,
                "The system view uses the saved preferences.");
            Click(system.SettingsButton);
            system.EnglishOption.IsChecked = true;
            system.MotionOption.IsChecked = true;
            Click(system.SaveButton);
            Check(system.SettingsLabel.Text == "Settings" && AppPreferences.Load(path) is { Language: "en", Animations: true },
                "Saving again replaces the existing preferences.");
            system.Close();

            var target = new CleanupTarget("review", "Review", "Áttekintés", fixture.FullName);
            var row = new TargetRow(target, false, () => { });
            var excluded = new HashSet<string>(StringComparer.Ordinal);
            string second = Path.Combine(fixture.FullName, "other.tmp");
            File.WriteAllText(second, "data");
            try
            {
                var plan = new CleanupEngine().Analyze([target]);
                int updates = 0;
                var group = new ReviewCategory(row, plan, 2, excluded, false, () => updates++) { Expanded = true };
                group.Query = "OTHER.TMP";
                group.ToggleMatches();
                Check(group.Matches.Count == 1 && excluded.SetEquals([second]) && updates == 1,
                    "Filtered bulk changes only affect matching files.");
                group.Expanded = false;
                group.Query = "";
                group.Expanded = true;
                Check(group.Matches.Count == 2 && group.Matches.Single(f => f.Selected).FullPath == path,
                    "Clearing a search and reopening a category keeps exclusions.");
                group.Matches.Single(f => !f.Selected).Selected = true;
                Check(excluded.Count == 0 && updates == 2, "A kept file can be selected again.");
                var locked = new ReviewCategory(row, plan, 2, excluded, false, () => { }, [second]) { Expanded = true };
                locked.ToggleMatches();
                locked.ToggleMatches();
                locked.NextSort();
                locked.Query = ".tmp";
                Check(locked.Matches.Count == 1 && !locked.CanToggle && !locked.Matches.Single().Selected,
                    "Bulk actions and sorting never select a protected file.");
                string history = Path.Combine(fixture.FullName, "history.json");
                try
                {
                    History.Record(history, plan.Preview);
                    Check(!File.Exists(history), "Scans do not contribute to history.");
                    var result = new CleanupResult([new("review", 8, 900, 2, 32, 1, 1, false, [])], Applied: true);
                    Check(History.Record(history, result) && History.Load(history).Single() is { Bytes: 32, Files: 2, ExitCode: 2 },
                        "Partial cleanups count actual deletions only.");
                    Check(History.Save(history, null) && History.Load(history).Length == 0, "History can be cleared.");
                }
                finally { File.Delete(history); File.Delete(history + ".lock"); }
            }
            finally { File.Delete(second); }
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
