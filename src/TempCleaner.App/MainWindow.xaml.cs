using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace TempCleaner;

public partial class MainWindow : Window
{
    private readonly CleanupEngine engine = new();
    private bool hungarian;
    private readonly bool system;
    private TargetRow[] rows;
    private CleanupResult? lastResult;
    private DispatcherTimer? counter;
    private CleanupPlan? plan;
    private CleanupPlan? scanPlan;
    private readonly HashSet<string> excluded = new(StringComparer.Ordinal);
    private bool Reviewing => scanPlan?.CanClean == true;
    private CancellationTokenSource? active;
    private string? logPath;
    private bool batch;
    private bool paths;
    private bool fresh = true;
    private bool Confirming => ConfirmPanel.Visibility == Visibility.Visible;

    public MainWindow(bool system, bool hungarian, bool animations = true)
    {
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        this.system = system;
        this.hungarian = hungarian;
        this.animations = animations;
        rows = CleanupCatalog.GetTargets(system).Select(target => new TargetRow(target, hungarian, SelectionChanged)).ToArray();
        TargetsView.ItemsSource = rows;
        Localize();
        SelectionChanged();
        Loaded += (_, _) => SystemParameters.StaticPropertyChanged += WindowsPreferencesChanged;
        ContentRendered += (_, _) =>
        {
            FocusAction();
            TargetScroll.ScrollToTop();
        };
        Closed += (_, _) =>
        {
            SystemParameters.StaticPropertyChanged -= WindowsPreferencesChanged;
            counter?.Stop();
            Orb.ConfigureMotion(false, true);
        };
    }

    private void Localize()
    {
        Title = system ? T("TempCleaner · Rendszerkarbantartás", "TempCleaner · System cleanup") : "TempCleaner";
        ModeLabel.Text = system ? T("Rendszerkarbantartás", "System cleanup") : "";
        SystemText.Text = T("Rendszerkarbantartás", "System cleanup");
        SystemButton.Visibility = VisibleIf(!system);
        SystemButton.ToolTip = T("Megnyitás rendszergazdaként külön ablakban", "Open a separate administrator window");
        TargetHeading.Text = T("Kategóriák", "Categories");
        CleanLabel.Text = T("Takarítás", "Clean selected");
        CancelButton.Content = T("Megszakítás", "Cancel");
        LogLabel.Text = T("Napló", "Open log");
        RefreshLabel.Text = T("Újraelemzés", "Rescan");
        ResetLabel.Text = T("Alaphelyzet", "Reset");
        ConfirmHeading.Text = T("Végleges törlés?", "Delete permanently?");
        ConfirmWarning.Text = T("A törölt elemek nem kerülnek a Lomtárba.", "Deleted items will bypass the Recycle Bin.");
        BackButton.Content = T("Vissza", "Go back");
        ConfirmButton.Content = T("Végleges törlés", "Delete permanently");
        NameControl(MinButton, T("Kis méret", "Minimize"));
        NameControl(CloseButton, T("Bezárás", "Close"));
        SettingsHeading.Text = SettingsLabel.Text = T("Beállítások", "Settings");
        AutomationProperties.SetName(SettingsButton, SettingsLabel.Text);
        LanguageLabel.Text = T("Nyelv", "Language");
        MotionOption.Content = T("Animációk", "Animations");
        DiscardButton.Content = T("Mégse", "Cancel");
        SaveButton.Content = T("Mentés", "Save");
        UpdateCaption();
        SetPaths(paths);
    }

    private string T(string hu, string en) => hungarian ? hu : en;
    private static Visibility VisibleIf(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    private static void NameControl(FrameworkElement element, string label)
    {
        AutomationProperties.SetName(element, label);
        element.ToolTip = label;
    }

    private void FocusAction()
    {
        if (CleanButton.IsEnabled) CleanButton.Focus();
        else if (AnalyzeButton.IsEnabled) AnalyzeButton.Focus();
        else SelectButton.Focus();
    }

    private void SelectionChanged()
    {
        if (batch) return;
        fresh = true;
        scanPlan = null;
        ReviewView.ItemsSource = null;
        plan = null;
        lastResult = null;
        logPath = null;
        foreach (var row in rows) row.SetOutcome();
        int n = rows.Count(row => row.Selected);
        SetStatus("", n == 0 ? T("Válassz kategóriát", "Select a category") : T("Elemzésre kész", "Ready to scan"),
            T($"Kijelölt kategóriák  ·  {n} / {rows.Length}", $"{n} of {rows.Length} categories selected"));
        RefreshControls();
    }

    private void SelectAll(object sender, RoutedEventArgs e)
    {
        if (Reviewing)
        {
            SelectionChanged();
            TargetScroll.ScrollToTop();
            return;
        }
        bool select = rows.Any(row => !row.Selected);
        SelectRows(_ => select);
    }

    private void Reset(object sender, RoutedEventArgs e)
    {
        SetPaths(false);
        SelectRows(row => row.Target.SelectedByDefault);
        TargetScroll.ScrollToTop();
    }

    private void SelectRows(Func<TargetRow, bool> predicate)
    {
        batch = true;
        foreach (var row in rows) row.Selected = predicate(row);
        batch = false;
        SelectionChanged();
    }

    private void TogglePaths(object sender, RoutedEventArgs e) => SetPaths(!paths);

    private void SetPaths(bool value)
    {
        paths = value;
        PathLabel.Text = paths ? T("Útvonalak elrejtése", "Hide paths") : T("Útvonalak", "Show paths");
        foreach (var row in rows) row.ShowPaths(value);
    }

    private void SetStatus(string caption, string title, string detail, OrbState state = OrbState.Ready, bool animate = true)
    {
        counter?.Stop();
        Kicker.Text = caption;
        Kicker.Foreground = (Brush)FindResource(state switch
        {
            OrbState.Complete => "Good",
            OrbState.Attention or OrbState.Partial or OrbState.Canceled => "Warning",
            _ => "Accent"
        });
        bool newTitle = StatusTitle.Text != title;
        StatusTitle.Text = title;
        StatusDetail.Text = detail;
        Orb.Show(state, animate);
        if (newTitle && animate && IsLoaded && MotionEnabled)
            Summary.BeginAnimation(OpacityProperty, new DoubleAnimation(.55, 1, TimeSpan.FromMilliseconds(210)));
        if (UIElementAutomationPeer.FromElement(StatusTitle) is { } peer)
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void RefreshControls()
    {
        bool idle = active is null;
        bool preview = Reviewing;
        TargetHeading.Text = preview ? T("Fájlok áttekintése", "Review files") : T("Kategóriák", "Categories");
        TargetScroll.Visibility = VisibleIf(!preview);
        ReviewScroll.Visibility = VisibleIf(preview);
        ReviewView.IsEnabled = idle;
        bool any = rows.Any(row => row.Selected);
        TargetsView.IsEnabled = SettingsButton.IsEnabled = SystemButton.IsEnabled = SelectButton.IsEnabled = ResetButton.IsEnabled = idle;
        SelectButton.Content = preview ? T("Kategóriák", "Edit categories")
            : rows.All(row => row.Selected) ? T("Kijelölés törlése", "Deselect all") : T("Összes kijelölése", "Select all");
        AnalyzeButton.IsEnabled = idle && !preview && any;
        AnalyzeButton.Visibility = VisibleIf(idle && !preview);
        AnalyzeLabel.Text = fresh ? T("Elemzés indítása", "Start scan") : T("Új elemzés", "Scan again");
        AnalyzeIcon.Data = (Geometry)FindResource(fresh ? "Search" : "Refresh");
        CleanButton.IsEnabled = idle && preview && plan?.CanClean == true;
        CleanButton.Visibility = RefreshButton.Visibility = VisibleIf(idle && preview);
        LogButton.Visibility = VisibleIf(idle && logPath != null);
        CancelButton.Visibility = VisibleIf(!idle);
        CancelButton.IsEnabled = active?.IsCancellationRequested == false;
        Hint.Visibility = VisibleIf(fresh && idle);
        Hint.Text = T("Az elemzés nem töröl fájlokat.", "Scanning never deletes files.");
        AutomationProperties.SetName(AnalyzeButton, AnalyzeLabel.Text);
        AutomationProperties.SetName(CleanButton, CleanLabel.Text);
        AutomationProperties.SetName(RefreshButton, RefreshLabel.Text);
        AutomationProperties.SetName(LogButton, LogLabel.Text);
        AutomationProperties.SetName(SystemButton, SystemText.Text);
        AutomationProperties.SetName(PathButton, PathLabel.Text);
        AutomationProperties.SetName(ResetButton, ResetLabel.Text);
    }

    private async void Analyze(object sender, RoutedEventArgs e)
    {
        if (active != null || Confirming || !rows.Any(row => row.Selected)) return;
        SelectionChanged();
        SetPaths(false);
        var targets = rows.Where(row => row.Selected).Select(row => row.Target).ToArray();
        await RunOperation(true, async (token, progress) =>
        {
            var next = await Task.Run(() => engine.Analyze(targets, token, progress));
            token.ThrowIfCancellationRequested();
            scanPlan = next;
            plan = next.ExcludingFiles(excluded);
            BindReview();
            ReviewScroll.ScrollToTop();
            return next.Preview;
        });
    }

    private void Review(object sender, RoutedEventArgs e)
    {
        if (active != null || plan is not { CanClean: true }) return;
        var targets = plan.Preview.Targets;
        string size = FormatBytes(targets.Sum(t => t.Bytes));
        long count = targets.Sum(t => (long)t.Files);
        ConfirmInfo.Text = T($"{count:N0} fájl  ·  {size}", $"{FileCount(count)}  ·  {size}");
        long kept = ExcludedCount;
        if (kept > 0) ConfirmInfo.Text += T($"\n{kept:N0} fájlt kihagysz.", $"\n{FileCount(kept)} will be kept.");
        if (plan.DirectoryCount > 0)
            ConfirmInfo.Text += T($"\nA kijelölt {plan.DirectoryCount:N0} almappából csak az üresen maradókat töröljük.",
                $"\nOnly empty subfolders will be removed (up to {plan.DirectoryCount:N0}).");
        Workspace.IsEnabled = false;
        ConfirmPanel.Visibility = Visibility.Visible;
        if (MotionEnabled)
            ConfirmPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
        BackButton.Focus();
    }

    private void Dismiss(object sender, RoutedEventArgs e)
    {
        ConfirmPanel.Visibility = Visibility.Collapsed;
        Workspace.IsEnabled = true;
        CleanButton.Focus();
    }

    private async void Clean(object sender, RoutedEventArgs e)
    {
        if (!Confirming || active != null || plan is not { CanClean: true } approved) return;
        Dismiss(sender, e);
        scanPlan = null;
        ReviewView.ItemsSource = null;
        plan = null;
        lastResult = null;
        logPath = null;
        await RunOperation(false, (token, progress) => Task.Run(() => engine.Clean(approved, token, progress)));
    }

    private async Task RunOperation(bool scan, Func<CancellationToken, IProgress<CleanupProgress>, Task<CleanupResult>> run)
    {
        using var cancellation = new CancellationTokenSource();
        active = cancellation;
        fresh = false;
        SetStatus("", scan ? T("Elemzés…", "Scanning…") : T("Takarítás…", "Cleaning…"), "",
            scan ? OrbState.Scanning : OrbState.Cleaning);
        RefreshControls();
        CancelButton.Focus();
        var progress = new Progress<CleanupProgress>(value =>
        {
            if (ReferenceEquals(active, cancellation) && !cancellation.IsCancellationRequested)
            {
                string name = rows.First(row => row.Target.Id == value.TargetId).Name;
                Kicker.Text = $"{value.TargetIndex} / {value.TargetCount}   ·   {name}";
                StatusDetail.Text = T($"{value.Entries:N0} bejegyzés", $"{value.Entries:N0} entries");
            }
        });

        try
        {
            var result = await run(cancellation.Token, progress);
            lastResult = scan ? plan!.Preview : result;
            try
            {
                logPath = CleanupLog.Save(result, scan);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                logPath = null;
            }
            ShowResult(lastResult, scan);
        }
        catch (OperationCanceledException)
        {
            SetStatus("", T("Elemzés megszakítva", "Scan canceled"), T("Nem történt törlés.", "No files were deleted."), OrbState.Canceled);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            scanPlan = null;
            ReviewView.ItemsSource = null;
            plan = null;
            SetStatus("", T("A művelet sikertelen", "Operation failed"), error.Message, OrbState.Attention);
        }
        finally
        {
            active = null;
            RefreshControls();
            FocusAction();
        }
    }

    private void ShowResult(CleanupResult result, bool scan, bool animate = true)
    {
        foreach (var row in rows) row.SetOutcome();
        foreach (var target in result.Targets)
        {
            var row = rows.First(r => r.Target.Id == target.Id);
            int files = scan ? target.Files : target.DeletedFiles;
            long bytes = scan ? target.Bytes : target.DeletedBytes;
            string note = target.Missing ? T("Nincs ilyen mappa", "Folder not found")
                : scan ? T($"{files:N0} kijelölt fájl", $"{FileCount(files)} selected")
                : T($"{files:N0} törölt fájl", $"{FileCount(files)} deleted");
            if (target.Warnings > 0)
            {
                string reason = target.Issues.Count > 0 ? IssueText(target.Issues[0].Kind) : T("Kihagyva", "Skipped");
                note = $"{reason} ({target.Warnings:N0})  ·  {note}";
            }
            string details = string.Join(Environment.NewLine, target.Issues.Select(issue => $"{IssueText(issue.Kind)} · {issue.Path}"));
            row.SetOutcome(target.Missing ? "" : FormatBytes(bytes), note, details, target.Warnings > 0);
        }

        long warnings = result.Targets.Sum(t => (long)t.Warnings);
        long total = result.Targets.Sum(t => scan ? t.Bytes : t.DeletedBytes);
        long count = result.Targets.Sum(t => (long)(scan ? t.Files : t.DeletedFiles));
        long folders = scan ? plan!.DirectoryCount : result.Targets.Sum(t => (long)t.DeletedDirectories);
        bool any = scan ? plan?.CanClean == true : count > 0 || folders > 0;
        bool success = !scan && result.ExitCode == 0 && any;
        var state = result.Canceled ? OrbState.Canceled
            : warnings > 0 && !any ? OrbState.Attention
            : scan || !any ? OrbState.Preview
            : success ? OrbState.Complete : OrbState.Partial;
        string caption = result.Canceled ? T("Takarítás megszakítva", "Cleanup canceled")
            : scan && any ? T("Törölhető adatmennyiség", "Estimated cleanup size")
            : success ? T("Sikeres takarítás", "Cleanup complete")
            : !scan && any ? T("Részleges takarítás", "Partial cleanup") : "";
        long kept = scan ? ExcludedCount : 0;
        string title = kept > 0 && !any ? T("Nincs kijelölt fájl", "No files selected")
            : any || result.Canceled ? FormatBytes(total)
            : warnings > 0 ? T("Nem sikerült", "Could not finish")
            : T("Nincs mit törölni", "Nothing to clean");
        string plural = folders == 1 ? "" : "s";
        string detail = scan ? T($"{count:N0} fájl  ·  {folders:N0} almappa", $"{FileCount(count)}  ·  {folders:N0} subfolder{plural}")
            : T($"{count:N0} törölt fájl  ·  {folders:N0} mappa", $"{FileCount(count)} and {folders:N0} folder{plural} removed");
        if (kept > 0)
            detail += T($"  ·  {kept:N0} megtartva", $"  ·  {kept:N0} kept");
        if (warnings > 0)
            detail += T($"  ·  {warnings:N0} kihagyás vagy hiba", $"  ·  {warnings:N0} skips or errors");

        if (logPath is null)
            detail += T(" · A napló mentése sikertelen.", " · Could not save the log.");
        SetStatus(caption, title, detail, state, animate);
        if (animate && state is (OrbState.Complete or OrbState.Partial) && total > 0 && MotionEnabled)
            CountUp(total);
    }

    private void CountUp(long total)
    {
        var elapsed = Stopwatch.StartNew();
        StatusTitle.Text = FormatBytes(0);
        counter = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        counter.Tick += Tick;
        void Tick(object? sender, EventArgs e)
        {
            double t = Math.Min(1, elapsed.Elapsed.TotalSeconds / .85);
            StatusTitle.Text = FormatBytes(t == 1 ? total : (long)(total * (1 - Math.Pow(1 - t, 3))));
            if (t == 1)
            {
                counter!.Stop();
                counter.Tick -= Tick;
            }
        }
        counter.Start();
    }

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (SettingsPanel.IsVisible) CloseSettings(sender, e);
        else if (Confirming) Dismiss(sender, e);
        else if (active != null) Cancel(sender, e);
        else return;
        e.Handled = true;
    }

    private void Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void ExitWindow(object sender, RoutedEventArgs e) => Close();
    private void WindowStateChanged(object? sender, EventArgs e) => UpdateCaption();

    private void UpdateCaption()
    {
        bool large = WindowState == WindowState.Maximized;
        Orb.ConfigureMotion(MotionEnabled, WindowState == WindowState.Minimized);
        Frame.Margin = new Thickness(large ? SystemParameters.WindowResizeBorderThickness.Left + 4 : 0);
        MaxIcon.Data = Geometry.Parse(large ? "M1,4 H10 V13 H1 Z M4,4 V1 H13 V10 H10" : "M1,1 H12 V12 H1 Z");
        NameControl(MaxButton, large ? T("Visszaállítás", "Restore") : T("Teljes méret", "Maximize"));
    }

    private string IssueText(CleanupIssueKind issue) => issue switch
    {
        CleanupIssueKind.Missing => T("Eltűnt", "Missing"),
        CleanupIssueKind.ReparsePoint => T("Átirányítás", "Redirect"),
        CleanupIssueKind.Busy => T("Zárolt", "Locked"),
        CleanupIssueKind.Changed => T("Megváltozott", "Changed"),
        CleanupIssueKind.OverlappingRoot => T("Átfedés egy védett mappával", "Overlaps a reserved folder"),
        _ => T("Hozzáférési vagy fájlhiba", "Access or file error")
    };

    private static string FileCount(long count) => count == 1 ? "1 file" : $"{count:N0} files";

    internal static string FormatBytes(long bytes)
    {
        double size = bytes;
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        int index = 0;
        while (size >= 1024 && index < units.Length - 1)
        {
            size /= 1024;
            index++;
        }
        return $"{size:0.##} {units[index]}";
    }

    private void Cancel(object sender, RoutedEventArgs e)
    {
        active?.Cancel();
        StatusDetail.Text = T("Megszakítás folyamatban…", "Canceling…");
        RefreshControls();
    }

    private void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (active is null)
            return;
        e.Cancel = true;
        active.Cancel();
        RefreshControls();
    }

    private void OpenLog(object sender, RoutedEventArgs e)
    {
        if (logPath is null)
            return;
        try
        {
            Process.Start(new ProcessStartInfo(logPath) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception error)
        {
            MessageBox.Show(this, error.Message, Title, MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OpenSystem(object sender, RoutedEventArgs e)
    {
        if (system || Environment.ProcessPath is not { } executable)
            return;
        try
        {
            Process.Start(new ProcessStartInfo(executable, "--system") { UseShellExecute = true, Verb = "runas" })?.Dispose();
        }
        catch (Win32Exception error)
        {
            SetStatus("", T("A rendszerablak nem nyílt meg", "System window did not open"),
                error.NativeErrorCode == 1223
                    ? T("A felhasználói célpontok továbbra is elérhetők.", "User targets are still available.")
                    : error.Message, OrbState.Attention);
        }
    }
}
