using System.Globalization;
using System.IO;
using System.Diagnostics;
using System.IO.Pipes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using TempCleaner;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--pipe-test", var guid, var pid])
        {
            Environment.ExitCode = SystemSession.RunConnected(Guid.Parse(guid), int.Parse(pid),
                stream => SystemSession.ServeAsync(stream, [ProbeTarget()], ""));
            return;
        }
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
            var viewport = new ScrollViewer
            {
                Width = 480, Height = 270, Style = (Style)window.FindResource("ScrollArea"),
                Content = new Border { Height = 75000 }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            viewport.Measure(new Size(480, 270));
            viewport.Arrange(new Rect(0, 0, 480, 270));
            viewport.UpdateLayout();
            var scrollbar = (ScrollBar)viewport.Template.FindName("PART_VerticalScrollBar", viewport);
            var track = (Track)scrollbar.Template.FindName("PART_Track", scrollbar);
            var presenter = (ScrollContentPresenter)viewport.Template.FindName("PART_ScrollContentPresenter", viewport);
            Check(track.Thumb.ActualWidth >= 19 && track.Thumb.ActualHeight >= 43,
                "Very long lists retain a large scrollbar grip.");
            Check(presenter.ActualWidth > 0 && presenter.ActualWidth + scrollbar.ActualWidth <= viewport.ActualWidth,
                "The scrollbar has its own column outside content.");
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
            var current = typeof(MainWindow).Assembly.GetName().Version!;
            Check(MainWindow.NewVersion($"v{current.Major}.{current.Minor}.{current.Build + 1}") != null &&
                MainWindow.NewVersion("v" + current.ToString(3)) == null &&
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
            Check(restored.SmartPanel.Visibility == Visibility.Collapsed, "Presets start collapsed.");
            Click(restored.ModeButton);
            Check(restored.SmartPanel.Visibility == Visibility.Visible, "Current mode reveals presets.");
            Click(restored.SystemButton);
            Check(restored.TargetsView.Items.Cast<TargetRow>().Any(r => r.Target.Id == "system-temp") &&
                !restored.TargetsView.Items.Cast<TargetRow>().Any(r => r.Selected) && !restored.AnalyzeButton.IsEnabled,
                "Same window enters system view with no preselection or scan.");
            Click(restored.SystemButton);
            Check(restored.TargetsView.Items.Cast<TargetRow>().Single(r => r.Selected).Target.Id == "thumbnails",
                "Switching back restores custom selections.");
            Click(restored.SettingsButton);
            Click(restored.GuardButton);
            Click(restored.DetailClose);
            Check(restored.SettingsPanel.IsEnabled && !restored.Workspace.IsEnabled,
                "Closing protection returns to the current settings.");
            Click(restored.DiscardButton);
            restored.Close();
            var appRow = new TargetRow(new CleanupTarget("app-edge", "Edge", "Edge", path), false, () => { });
            appRow.SetRunning(true);
            Check(appRow.Subtitle.Contains("Close the app"), "Open app shows a warning.");
            appRow.SetRunning(false);
            Check(appRow.Subtitle == "Web cache", "Closed app shows only the cache type.");
            Task.Run(() => CheckSession(fixture.FullName)).GetAwaiter().GetResult();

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
                    var routine = new CleanupResult([new TargetResult("review", 28, 99999, 3, 86978, 2, 39,
                        false, []) { Skipped = 39 }], Applied: true);
                    Check(CleanupFeedback.State(routine) == OrbState.Complete &&
                        History.Record(history, routine) && History.Load(history).First() is { Successful: true, Skipped: 39 },
                        "Three removals and 39 routine skips celebrate actual progress in both UI and history.");
                    Check(CleanupFeedback.State(routine with { Canceled = true }) == OrbState.Canceled &&
                        CleanupFeedback.State(result) == OrbState.Partial, "Cancellation and real errors remain distinct.");
                    var nothing = routine.Targets[0] with { DeletedFiles = 0, DeletedBytes = 0, DeletedDirectories = 0 };
                    Check(CleanupFeedback.State(new([nothing], Applied: true)) == OrbState.Preview &&
                        CleanupFeedback.State(new([nothing with { Skipped = 38 }], Applied: true)) == OrbState.Attention,
                        "Skipped-only runs do not celebrate and failed runs still show a warning.");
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

    private static CleanupTarget ProbeTarget() =>
        new("probe", "Probe", "Probe", Path.Combine(AppContext.BaseDirectory, "missing-pipe-probe"));

    private static async Task CheckSession(string fixture)
    {
        // Exercise the real PID, executable and pipe ACL checks without requesting elevation.
        var id = Guid.NewGuid();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using (var probe = await SystemSession.ConnectAsync(id, new ProcessStartInfo(Environment.ProcessPath!,
            $"--pipe-test {id:N} {Environment.ProcessId}") { CreateNoWindow = true }, timeout.Token))
        {
            var response = await probe.AnalyzeAsync([ProbeTarget()], new Progress<CleanupProgress>(), timeout.Token);
            Check(response.Preview.Targets.Single().Missing, "Verified child process returned a read-only preview.");
        }
        var root = Directory.CreateDirectory(Path.Combine(fixture, "worker")).FullName;
        var target = new CleanupTarget("test", "Test", "Test", root);
        string kept = Path.Combine(root, "keep"), removed = Path.Combine(root, "remove"), late = Path.Combine(root, "late");
        string policy = Path.Combine(fixture, "protection.json");
        try
        {
            foreach (bool protect in new[] { true, false })
            {
                File.WriteAllText(kept, "a");
                File.WriteAllText(removed, "test");
                string pipeId = Guid.NewGuid().ToString("N");
                using var server = new NamedPipeServerStream(pipeId, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                using var client = new NamedPipeClientStream(".", pipeId, PipeDirection.InOut, PipeOptions.Asynchronous);
                using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await Task.WhenAll(server.WaitForConnectionAsync(stop.Token), client.ConnectAsync(stop.Token));
                using var session = new SystemSession(server);
                var worker = SystemSession.ServeAsync(client, [target], policy);
                var progress = new Progress<CleanupProgress>();
                var view = await session.AnalyzeAsync([target], progress, stop.Token);
                var approved = view.ExcludingFiles(new HashSet<string> { kept });
                Check(approved.Preview.Targets.Single().Bytes == 4, "Worker preview respects exclusions.");
                bool rejected = false;
                try { new CleanupEngine().Clean(approved); }
                catch (InvalidOperationException) { rejected = true; }
                Check(rejected, "Worker preview cannot authorize local deletion.");
                foreach (int[] invalid in new int[][] { [], [-1], [0, 0], [10] })
                {
                    bool blocked = false;
                    try { SystemSession.SelectEntries(view, invalid); }
                    catch (IOException) { blocked = true; }
                    Check(blocked, "Invalid worker index selection rejected.");
                }
                File.WriteAllText(late, "late");
                if (protect) new ProtectionPolicy(0, [removed]).Save(policy, ProtectionPolicy.Load(policy));
                try
                {
                    var result = await session.CleanAsync(approved, progress, stop.Token).WaitAsync(stop.Token);
                    Check(!protect && result.Targets.Single().DeletedBytes == 4 && !File.Exists(removed),
                        "Worker deletes only the selected snapshot.");
                }
                catch (IOException) when (protect)
                {
                    Check(File.Exists(removed), "Worker rechecks new protection rules.");
                }
                await worker.WaitAsync(stop.Token);
                Check(File.Exists(kept) && File.Exists(late), "Unchecked and newly created files survive.");
                File.Delete(policy);
                File.Delete(late);
            }
        }
        finally
        {
            foreach (string file in new[] { kept, removed, late, policy, policy + ".lock" }) File.Delete(file);
            Directory.Delete(root);
        }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Check(bool success, string scenario)
    {
        if (!success) throw new InvalidOperationException(scenario);
        Console.WriteLine($"PASS  {scenario}");
    }
}
