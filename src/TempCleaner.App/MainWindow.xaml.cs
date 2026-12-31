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
    private AppPreferences prefs;
    private readonly bool desktop;
    private string mode;
    private readonly HashSet<string> locked = new(StringComparer.Ordinal);
    private readonly bool systemLaunch;
    private bool system;
    private SystemSession? session;
    private bool showModes;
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

    public MainWindow(bool system, bool hungarian, bool animations = true) : this(system, hungarian, animations, null) { }

    internal MainWindow(bool system, bool hungarian, bool animations, AppPreferences? saved)
    {
        desktop = saved != null;
        prefs = saved ?? new AppPreferences(hungarian ? "hu" : "en", animations);
        mode = system ? "Custom" : prefs.Mode;
        InitializeComponent();
        if (!system && prefs.Width >= MinWidth && prefs.Height >= MinHeight)
        {
            Width = prefs.Width;
            Height = prefs.Height;
        }
        ApplyTheme(prefs.Theme);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        systemLaunch = this.system = system;
        this.hungarian = hungarian;
        this.animations = animations;
        paths = !system && prefs.ShowPaths;
        rows = BuildRows();
        BindTargets();
        Localize();
        SelectionChanged();
        appTimer.Tick += (_, _) => RefreshApps();
        Activated += (_, _) => { appTimer.Start(); RefreshApps(); };
        Deactivated += (_, _) => appTimer.Stop();
        Loaded += (_, _) => SystemParameters.StaticPropertyChanged += WindowsPreferencesChanged;
        ContentRendered += (_, _) =>
        {
            if (desktop && !systemLaunch)
            {
                if (prefs.Maximized) WindowState = WindowState.Maximized;
                ConfigureTray();
                if (prefs.Updates && (prefs.LastCheck > DateTime.UtcNow || DateTime.UtcNow - prefs.LastCheck >= TimeSpan.FromDays(1)))
                    _ = CheckVersion();
            }
            FocusAction();
            TargetScroll.ScrollToTop();
        };
        Closed += (_, _) =>
        {
            SystemParameters.StaticPropertyChanged -= WindowsPreferencesChanged;
            closing = true;
            session?.Dispose();
            appTimer.Stop();
            tray?.Dispose();
            if (desktop && !systemLaunch) SaveWindow();
            counter?.Stop();
            Orb.ConfigureMotion(false, true);
        };
    }

    private void Localize()
    {
        Title = system ? T("TempCleaner · Rendszerkarbantartás", "TempCleaner · System cleanup") : "TempCleaner";
        SystemText.Text = system ? T("Saját fájlok", "User cleanup") : T("Rendszerkarbantartás", "System cleanup");
        SystemButton.Visibility = VisibleIf(!systemLaunch);
        SystemButton.ToolTip = SystemText.Text;
        CleanLabel.Text = T("Takarítás", "Clean selected");
        CancelButton.Content = T("Megszakítás", "Cancel");
        LogLabel.Text = T("Napló", "Open log");
        RefreshLabel.Text = T("Újraelemzés", "Rescan");
        ResetLabel.Text = T("Alaphelyzet", "Reset");
        ConfirmHeading.Text = T("Végleges törlés?", "Delete permanently?");
        ConfirmWarning.Text = T("A fájlok nem kerülnek a Lomtárba. A törlés nem vonható vissza.", "These files bypass the Recycle Bin. This cannot be undone.");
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
        LocalizeOptions();
        UpdateCaption();
        SetPaths(paths);
    }

    private string T(string hu, string en) => Words.Get(prefs.Language, hu, en);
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
        session?.Dispose();
        session = null;
        fresh = true;
        locked.Clear();
        scanPlan = null;
        ReviewView.ItemsSource = null;
        plan = null;
        lastResult = null;
        logPath = null;
        foreach (var row in rows) row.SetOutcome();
        int n = rows.Count(row => row.Selected);
        SetStatus("", n == 0 ? T("Válassz kategóriát", "Select a category") : T("Elemzésre kész", "Ready to scan"),
            F("Kijelölt kategóriák  ·  {0} / {1}", "{0} of {1} categories selected", n, rows.Length));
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
        if (!system) prefs = prefs with { GentleAge = GentleAge };
        mode = "Custom";
        SelectRows(_ => select);
    }

    private void Reset(object sender, RoutedEventArgs e)
    {
        if (!system) prefs = prefs with { Selected = null, GentleAge = false };
        SetPaths(false);
        mode = system ? "Custom" : "Recommended";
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
        TargetHeading.Text = preview ? T("Fájlok áttekintése", "Review files") : system ? T("Rendszerkarbantartás", "System cleanup") : T("Kategóriák", "Categories");
        TargetScroll.Visibility = VisibleIf(!preview);
        ReviewScroll.Visibility = VisibleIf(preview);
        ReviewView.IsEnabled = AppsView.IsEnabled = AppsButton.IsEnabled = GuardButton.IsEnabled = StatsButton.IsEnabled = idle;
        ModeButton.Visibility = VisibleIf(!preview && !system);
        ModeButton.IsEnabled = idle;
        SmartPanel.Visibility = VisibleIf(!preview && !system && showModes);
        SmartPanel.IsEnabled = idle;
        RefreshMode();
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
        Hint.Text = system && !CleanupCatalog.IsAdministrator()
            ? T("Az elemzéshez rendszergazdai jóváhagyás kell.", "Scanning requires administrator approval.")
            : T("Az elemzés nem töröl fájlokat.", "Scanning never deletes files.");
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
        showModes = false;
        SelectionChanged();
        var targets = rows.Where(row => row.Selected).Select(row => row.Target).ToArray();
        await RunOperation(true, async (token, progress) =>
        {
            var (next, protectedEntries) = await Task.Run(async () =>
            {
                var policy = EffectivePolicy();
                if (system && !CleanupCatalog.IsAdministrator())
                    session = await SystemSession.StartAsync(token);
                var analyzed = session == null ? engine.Analyze(targets, token, progress)
                    : await session.AnalyzeAsync(targets, progress, token);
                return (analyzed, analyzed.ProtectedEntries(policy, DateTime.UtcNow));
            });
            token.ThrowIfCancellationRequested();
            scanPlan = next;
            locked.UnionWith(protectedEntries);
            plan = SelectedPlan(next);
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
        ConfirmTotal.Text = size;
        ConfirmTotal.ToolTip = $"{targets.Sum(t => t.Bytes):N0} B";
        ConfirmInfo.Text = F("{0} kijelölve", "{0} selected", FileCount(count));
        long kept = ExcludedCount;
        if (kept > 0) ConfirmInfo.Text += "\n" + F("{0} megmarad.", "{0} will be kept.", FileCount(kept));
        if (plan.DirectoryCount == 1)
            ConfirmInfo.Text += "\n" + T("Az almappát csak üresen töröljük.", "The subfolder will only be removed if empty.");
        else if (plan.DirectoryCount > 1)
            ConfirmInfo.Text += "\n" + F("Csak az üresen maradó almappákat töröljük (legfeljebb {0:N0}).",
                "Only empty subfolders will be removed (up to {0:N0}).", plan.DirectoryCount);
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
        try
        {
            // A second instance may have protected more paths while this review was open.
            var extra = approved.ProtectedEntries(EffectivePolicy(), DateTime.UtcNow);
            if (extra.Count > 0)
            {
                Dismiss(sender, e);
                locked.UnionWith(extra);
                BindReview();
                UpdateFileSelection();
                return;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Dismiss(sender, e);
            SetStatus("", T("Ellenőrizd a védelmet", "Check file protection"), error.Message, OrbState.Attention);
            return;
        }
        Dismiss(sender, e);
        StartTrails();
        scanPlan = null;
        ReviewView.ItemsSource = null;
        plan = null;
        lastResult = null;
        logPath = null;
        await RunOperation(false, (token, progress) => approved.PreviewOnly
            ? Task.Run(() => (session ?? throw new IOException("System scan expired.")).CleanAsync(approved, progress, token))
            : Task.Run(() => engine.Clean(approved, token, progress)));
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
                StatusDetail.Text = F("{0:N0} bejegyzés", "{0:N0} entries", value.Entries);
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
            if (!scan && !History.Record(HistoryPath, result))
                StatusDetail.Text += T(" · A statisztika nem menthető", " · Stats unavailable");
        }
        catch (Exception ex) when (ex is OperationCanceledException or Win32Exception { NativeErrorCode: 1223 })
        {
            SetStatus("", scan ? T("Elemzés megszakítva", "Scan canceled") : T("Takarítás megszakítva", "Cleanup canceled"), T("Nem történt törlés.", "No files were deleted."), OrbState.Canceled);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or Win32Exception or TimeoutException)
        {
            scanPlan = null;
            ReviewView.ItemsSource = null;
            plan = null;
            SetStatus("", T("A művelet sikertelen", "Operation failed"), error.Message, OrbState.Attention);
        }
        finally
        {
            if (!Reviewing)
            {
                session?.Dispose();
                session = null;
            }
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
                : scan ? F("{0} kijelölve", "{0} selected", FileCount(files))
                : F("{0} törölve", "{0} deleted", FileCount(files));
            note += IssueSummary(target.Skipped, target.Errors);
            string details = string.Join(Environment.NewLine,
                target.IssueCounts.Select(pair => $"{IssueText(pair.Key)} · {pair.Value:N0}")
                    .Concat(target.Issues.Select(issue => $"{IssueText(issue.Kind)} · {issue.Path}")));
            row.SetOutcome(target.Missing ? "" : FormatBytes(bytes), note, details, target.Errors > 0);
        }

        long skipped = result.Targets.Sum(t => (long)t.Skipped);
        long errors = result.Targets.Sum(t => (long)t.Errors);
        long total = result.Targets.Sum(t => scan ? t.Bytes : t.DeletedBytes);
        long count = result.Targets.Sum(t => (long)(scan ? t.Files : t.DeletedFiles));
        long folders = scan ? plan!.DirectoryCount : result.Targets.Sum(t => (long)t.DeletedDirectories);
        bool any = scan ? plan?.CanClean == true : count > 0 || folders > 0;
        var state = result.Canceled ? OrbState.Canceled
            : scan ? errors > 0 && !any ? OrbState.Attention : OrbState.Preview
            : CleanupFeedback.State(result);
        bool success = state == OrbState.Complete;
        string caption = result.Canceled ? T("Takarítás megszakítva", "Cleanup canceled")
            : scan && any ? T("Törölhető adatmennyiség", "Estimated cleanup size")
            : success ? T("Sikeres takarítás", "Cleanup complete")
            : !scan && any ? T("Részleges takarítás", "Partial cleanup") : "";
        long kept = scan ? ExcludedCount : 0;
        string title = kept > 0 && !any ? T("Nincs kijelölt fájl", "No files selected")
            : any || result.Canceled ? FormatBytes(total)
            : errors > 0 ? T("Nem sikerült", "Could not finish")
            : skipped > 0 && !scan ? T("Nem történt törlés", "Nothing removed")
            : T("Nincs mit törölni", "Nothing to clean");
        string detail = scan ? F("{0}  ·  {1:N0} almappa", "{0}  ·  {1:N0} subfolders", FileCount(count), folders)
            : F("{0} és {1:N0} mappa törölve", "{0} and {1:N0} folders removed", FileCount(count), folders);
        if (prefs.Language == "en" && folders == 1)
            detail = scan ? $"{FileCount(count)}  ·  1 subfolder" : $"{FileCount(count)} and 1 folder removed";
        if (kept > 0) detail += "  ·  " + F("{0:N0} megtartva", "{0:N0} kept", kept);
        detail += IssueSummary(skipped, errors);

        if (logPath is null)
            detail += T(" · A napló mentése sikertelen.", " · Could not save the log.");
        if (scan && !any && kept == 0 && skipped == 0 && errors == 0 && !Reviewing && logPath != null && !result.Targets.All(t => t.Missing))
        {
            title = T("Minden rendben", "All clear");
            detail = T("Ezekben a kategóriákban most nincs teendőd.", "Nothing to clean in these categories.");
            state = OrbState.Complete;
        }
        Orb.LoadFactor = scan ? Math.Clamp(Math.Log2(1 + total / 1048576d) / 12, 0, 1) : 0;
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
        if (DetailPanel.IsVisible) CloseDetail(sender, e);
        else if (SettingsPanel.IsVisible) CloseSettings(sender, e);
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
        if (tray != null && WindowState == WindowState.Minimized) Hide();
        bool large = WindowState == WindowState.Maximized;
        Orb.ConfigureMotion(MotionEnabled, WindowState == WindowState.Minimized);
        Frame.Margin = new Thickness(large ? SystemParameters.WindowResizeBorderThickness.Left + 4 : 0);
        MaxIcon.Data = Geometry.Parse(large ? "M1,4 H10 V13 H1 Z M4,4 V1 H13 V10 H10" : "M1,1 H12 V12 H1 Z");
        NameControl(MaxButton, large ? T("Visszaállítás", "Restore") : T("Teljes méret", "Maximize"));
    }

    private string IssueSummary(long skipped, long errors)
    {
        string summary = "";
        if (errors > 0) summary += "  ·  " + (errors == 1 ? T("1 hiba", "1 error") : F("{0:N0} hiba", "{0:N0} errors", errors));
        if (skipped > 0) summary += "  ·  " + F("{0:N0} kihagyva", "{0:N0} skipped", skipped);
        return summary;
    }

    private string IssueText(CleanupIssueKind issue) => issue switch
    {
        CleanupIssueKind.Missing => T("Eltűnt", "Missing"),
        CleanupIssueKind.ReparsePoint => T("Átirányítás", "Redirect"),
        CleanupIssueKind.Busy => T("Zárolt", "Locked"),
        CleanupIssueKind.AccessDenied => T("Hozzáférés megtagadva", "Access denied"),
        CleanupIssueKind.NotEmpty => T("Nem üres mappa", "Non-empty folder"),
        CleanupIssueKind.Changed => T("Megváltozott", "Changed"),
        CleanupIssueKind.OverlappingRoot => T("Átfedés egy védett mappával", "Overlaps a reserved folder"),
        _ => T("Hozzáférési vagy fájlhiba", "Access or file error")
    };

    private string FileCount(long count) => count == 1 ? T("1 fájl", "1 file") : F("{0:N0} fájl", "{0:N0} files", count);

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
        {
            if (desktop && !systemLaunch) prefs = SnapshotPreferences();
            return;
        }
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

    private TargetRow[] BuildRows() => CleanupCatalog.GetTargets(system).Select(target =>
        new TargetRow(target, hungarian, ManualSelection,
            !system && (mode == "Custom" && prefs.Selected != null ? prefs.Selected.Contains(target.Id)
                : MatchesMode(mode, target)), prefs.Language)).ToArray();

    private void OpenSystem(object sender, RoutedEventArgs e)
    {
        if (systemLaunch || active != null || !Workspace.IsEnabled) return;
        if (!system) prefs = SnapshotPreferences();
        system = !system;
        showModes = false;
        mode = system ? "Custom" : prefs.Mode;
        paths = !system && prefs.ShowPaths;
        rows = BuildRows();
        BindTargets();
        Localize();
        SelectionChanged();
        TargetScroll.ScrollToTop();
        FocusAction();
        RefreshApps();
        if (!MotionEnabled) return;
        var slide = new TranslateTransform();
        Dashboard.RenderTransform = slide;
        var speed = TimeSpan.FromMilliseconds(240);
        slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(system ? 18 : -18, 0, speed)
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        Dashboard.BeginAnimation(OpacityProperty, new DoubleAnimation(.35, 1, speed));
    }
}
