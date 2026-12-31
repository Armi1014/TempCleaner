using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;

namespace TempCleaner;

public partial class MainWindow
{
    private string PolicyPath => Path.Combine(Path.GetDirectoryName(PreferencesPath)!, "protection.json");
    private string HistoryPath => Path.Combine(Path.GetDirectoryName(PreferencesPath)!, "history.json");
    private bool GentleAge => mode == "Gentle" || (mode == "Custom" && !system && prefs.GentleAge);
    private IEnumerable<TargetRow> Apps => rows.Where(row => row.Target.Id.StartsWith("app-"));

    internal static bool MatchesMode(string mode, CleanupTarget target) => mode switch
    {
        "Gentle" => target.Id == "user-temp",
        "Deep" => true,
        _ => target.SelectedByDefault
    };

    private void BindTargets()
    {
        TargetsView.ItemsSource = rows.Except(Apps).ToArray();
        AppsView.ItemsSource = Apps.ToArray();
        AppsButton.Visibility = VisibleIf(Apps.Any());
    }

    private readonly DispatcherTimer appTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };

    private void RefreshApps()
    {
        if (!IsActive || !AppsView.IsVisible || !Apps.Any() || active != null) return;
        // A browser preloaded in the background does not have a window to close.
        var open = new HashSet<string>();
        foreach (var process in Process.GetProcesses())
        using (process)
        {
            try
            {
                string? id = process.ProcessName.ToLowerInvariant() switch
                {
                    "chrome" => "app-chrome", "msedge" => "app-edge", "brave" => "app-brave",
                    "discord" => "app-discord", "code" => "app-vscode", "slack" => "app-slack",
                    _ => null
                };
                if (id != null && !open.Contains(id) && process.MainWindowHandle != IntPtr.Zero) open.Add(id);
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
        }
        foreach (var row in Apps) row.SetRunning(open.Contains(row.Target.Id));
    }

    private void ToggleModes(object sender, RoutedEventArgs e)
    {
        showModes = !showModes;
        RefreshControls();
    }

    private void ManualSelection()
    {
        if (batch) return;
        if (!system) prefs = prefs with { GentleAge = GentleAge };
        mode = "Custom";
        SelectionChanged();
    }

    private void ChooseMode(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton option || active != null || Reviewing) return;
        string next = option.Name[..^6];
        showModes = false;
        if (mode == next) { RefreshControls(); return; }
        if (mode == "Custom") prefs = SnapshotPreferences();
        if (next == "Custom" && prefs.Selected == null) prefs = prefs with { GentleAge = GentleAge };
        mode = next;
        if (mode == "Custom" && prefs.Selected != null) SelectRows(row => prefs.Selected.Contains(row.Target.Id));
        else if (mode == "Custom") SelectionChanged();
        else SelectRows(row => MatchesMode(mode, row.Target));
        TargetScroll.ScrollToTop();
    }

    private void JumpApps(object sender, RoutedEventArgs e)
    {
        RefreshApps();
        AppsButton.BringIntoView();
        TargetScroll.ScrollToBottom();
        AppsButton.Focus();
    }

    private void ToggleApps(object sender, RoutedEventArgs e)
    {
        bool select = Apps.Any(r => !r.Selected);
        prefs = prefs with { GentleAge = GentleAge };
        mode = "Custom";
        SelectRows(row => Apps.Contains(row) ? select : row.Selected);
    }

    private void RefreshMode()
    {
        var option = (RadioButton)FindName(mode + "Option");
        option.IsChecked = true;
        ModeLabel.Text = (string)option.Content;
        ModeButton.ToolTip = T("Okos takarítás", "Smart Cleanup");
        SmartHint.Text = GentleAge ? T("Az elmúlt 7 napban módosított fájlok védettek.", "Files modified in the last 7 days are protected.")
            : mode == "Deep" ? T("Minden kategória. Ellenőrizd a kijelölést.", "All categories. Review your selection carefully.")
            : mode == "Custom" ? T("A saját kijelölésedet megjegyezzük.", "Your selection is saved for next time.")
            : T("Ideiglenes fájlok és a Windows webes gyorsítótára.", "Temporary files and the Windows web cache.");
        JumpButton.Visibility = VisibleIf(Apps.Any() && !Reviewing);
        JumpButton.Content = F("Appok {0}", "Apps {0}", Apps.Count());
        AppsButton.Content = F("Alkalmazások  ·  {0}/{1}     {2}", "Apps  ·  {0}/{1}     {2}",
            Apps.Count(r => r.Selected), Apps.Count(), Apps.Any(r => !r.Selected)
            ? T("Összes kijelölése", "Select all") : T("Kijelölés törlése", "Deselect all"));
    }

    private ProtectionPolicy EffectivePolicy()
    {
        var policy = ProtectionPolicy.Load(PolicyPath);
        return GentleAge ? policy with { Days = 7 } : policy;
    }

    private CleanupPlan SelectedPlan(CleanupPlan scan) =>
        scan.ExcludingFiles(locked.Count == 0 ? excluded : new HashSet<string>(excluded.Concat(locked), StringComparer.Ordinal));

    private AppPreferences SnapshotPreferences()
    {
        if (systemLaunch) return prefs;
        var bounds = RestoreBounds;
        return prefs with
        {
            ShowPaths = system ? prefs.ShowPaths : paths, Mode = system ? prefs.Mode : mode,
            Selected = !system && mode == "Custom" ? rows.Where(r => r.Selected).Select(r => r.Target.Id).ToArray() : prefs.Selected,
            Width = bounds.IsEmpty ? Width : bounds.Width, Height = bounds.IsEmpty ? Height : bounds.Height,
            Maximized = WindowState == WindowState.Maximized
        };
    }

    private void SaveWindow()
    {
        try { prefs.Save(PreferencesPath); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private string F(string hu, string en, params object[] args) => string.Format(T(hu, en), args);

    private void LocalizeOptions()
    {
        StatsLabel.Text = T("Statisztika", "Stats");
        StatsButton.ToolTip = StatsLabel.Text;
        NameControl(UpdateButton, T("Frissítés érhető el", "Update available"));
        GuardButton.Content = T("Fájlok védelme", "File protection");
        GentleOption.Content = T("Kímélő", "Gentle");
        RecommendedOption.Content = T("Ajánlott", "Recommended");
        DeepOption.Content = T("Alapos", "Deep");
        CustomOption.Content = T("Egyéni", "Custom");
        ThemeLabel.Text = T("Színvilág", "Theme");
        TrayOption.Content = T("Kis méretben a tálca értesítési területére", "Minimize to the system tray");
        UpdatesOption.Content = T("Automatikus frissítéskeresés", "Automatically check for updates");
        UpdatesHint.Text = T("Naponta egyszer ellenőrzi a GitHubot indításkor. Te döntesz a letöltésről.",
            "Checks GitHub on launch, at most once a day. You choose when to download.");
        CheckButton.Content = T("Keresés most", "Check now");
        TrayOption.Visibility = UpdatesOption.Visibility = UpdatesHint.Visibility = CheckButton.Visibility = VisibleIf(!systemLaunch);
        UpdateVersionLabel();
        RefreshMode();
    }
}
