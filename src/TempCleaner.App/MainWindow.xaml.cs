using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;

namespace TempCleaner;

public partial class MainWindow : Window
{
    private readonly CleanupEngine engine = new();
    private readonly bool hungarian;
    private readonly bool system;
    private readonly TargetRow[] rows;
    private CleanupPlan? plan;
    private CancellationTokenSource? active;
    private string? logPath;

    public MainWindow(bool system, bool hungarian)
    {
        InitializeComponent();
        this.system = system;
        this.hungarian = hungarian;
        Title = system ? T("TempCleaner · Rendszerkarbantartás", "TempCleaner · System cleanup") : "TempCleaner";
        Subtitle.Text = system
            ? T("Rendszerkarbantartás · rendszergazdai hozzáférés", "System cleanup · administrator access")
            : T("Ideiglenes fájlok és gyorsítótárak", "Temporary files and caches");
        SystemButton.Content = T("Rendszercélpontok megnyitása", "Open system targets");
        SystemButton.Visibility = system ? Visibility.Collapsed : Visibility.Visible;
        TargetHeading.Text = T("Takarítási célpontok", "Cleanup targets");
        AnalyzeButton.Content = T("_Elemzés", "_Analyze");
        CleanButton.Content = T("Kijelöltek _törlése", "_Clean selected");
        CancelButton.Content = T("_Megszakítás", "_Cancel");
        LogButton.Content = T("_Napló megnyitása", "Open _log");
        rows = CleanupCatalog.GetTargets(system).Select(target => new TargetRow(target, hungarian, SelectionChanged)).ToArray();
        TargetsView.ItemsSource = rows;
        SelectionChanged();
        ContentRendered += (_, _) =>
        {
            AnalyzeButton.Focus();
            TargetScroll.ScrollToTop();
        };
    }

    private string T(string hu, string en) => hungarian ? hu : en;

    private void SelectionChanged()
    {
        plan = null;
        logPath = null;
        foreach (TargetRow row in rows)
            row.SetOutcome("", "", "");
        SetStatus(T("Válaszd ki, mit szeretnél átnézni", "Choose what to analyze"),
            T("Az elemzés megmutatja a jelölteket és a becsült méretet.", "Analysis shows candidate files and their estimated size."));
        RefreshControls();
    }

    private void SetStatus(string title, string detail)
    {
        StatusTitle.Text = title;
        StatusDetail.Text = detail;
        if (UIElementAutomationPeer.FromElement(StatusTitle) is { } peer)
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void RefreshControls()
    {
        bool idle = active is null;
        TargetsView.IsEnabled = idle;
        SystemButton.IsEnabled = idle;
        AnalyzeButton.IsEnabled = idle && rows.Any(row => row.Selected);
        CleanButton.IsEnabled = idle && plan?.CanClean == true;
        LogButton.IsEnabled = idle && logPath is not null;
        Progress.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        CancelButton.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        CancelButton.IsEnabled = active?.IsCancellationRequested == false;
    }

    private async void Analyze(object sender, RoutedEventArgs e)
    {
        SelectionChanged();
        CleanupTarget[] targets = rows.Where(row => row.Selected).Select(row => row.Target).ToArray();
        await RunOperation(T("Elemzés folyamatban", "Analyzing"), async (token, progress) =>
        {
            plan = await Task.Run(() => engine.Analyze(targets, token, progress));
            ShowResult(plan.Preview, dryRun: true);
        });
    }

    private async void Clean(object sender, RoutedEventArgs e)
    {
        if (plan is not { CanClean: true } approved)
            return;
        int count = approved.Preview.Targets.Sum(target => target.Files);
        var confirmation = MessageBox.Show(this,
            T($"Véglegesen törlöd az előnézetben szereplő {count:N0} fájlt és az üres almappákat?",
              $"Permanently remove the {count:N0} files and empty folders in the preview?"),
            T("Törlés jóváhagyása", "Confirm cleanup"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (confirmation != MessageBoxResult.Yes)
            return;

        plan = null;
        logPath = null;
        await RunOperation(T("Takarítás folyamatban", "Cleaning"), async (token, progress) =>
        {
            CleanupResult result = await Task.Run(() => engine.Clean(approved, token, progress));
            ShowResult(result, dryRun: false);
        });
    }

    private async Task RunOperation(string title, Func<CancellationToken, IProgress<CleanupProgress>, Task> run)
    {
        if (active is not null)
            return;
        using var cancellation = new CancellationTokenSource();
        active = cancellation;
        SetStatus(title, "");
        RefreshControls();
        var progress = new Progress<CleanupProgress>(value =>
        {
            if (ReferenceEquals(active, cancellation) && !cancellation.IsCancellationRequested)
            {
                string name = rows.First(row => row.Target.Id == value.TargetId).Name;
                StatusDetail.Text = T($"{value.TargetIndex}/{value.TargetCount} · {name} · {value.Entries:N0} bejegyzés",
                    $"{value.TargetIndex}/{value.TargetCount} · {name} · {value.Entries:N0} entries");
            }
        });

        try
        {
            await run(cancellation.Token, progress);
        }
        catch (OperationCanceledException)
        {
            SetStatus(T("Az elemzés megszakadt", "Analysis canceled"), "");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            SetStatus(T("A művelet nem fejeződött be", "Operation could not complete"), error.Message);
        }
        finally
        {
            active = null;
            RefreshControls();
            if (CleanButton.IsEnabled)
                CleanButton.Focus();
            else
                AnalyzeButton.Focus();
        }
    }

    private void ShowResult(CleanupResult result, bool dryRun)
    {
        foreach (TargetRow row in rows)
            row.SetOutcome("", "", "");
        foreach (TargetResult target in result.Targets)
        {
            TargetRow row = rows.First(row => row.Target.Id == target.Id);
            int files = dryRun ? target.Files : target.DeletedFiles;
            long bytes = dryRun ? target.Bytes : target.DeletedBytes;
            string metric = target.Missing ? "" : T($"{files:N0} fájl · {FormatBytes(bytes)}", $"{files:N0} files · {FormatBytes(bytes)}");
            string notice = target.Missing ? T("A mappa hiányzik", "Folder is absent")
                : target.Warnings == 0 ? "" : string.Join(" · ", target.Issues.Select(issue => IssueText(issue.Kind)).Distinct())
                    + T($" ({target.Warnings:N0} kihagyás)", $" ({target.Warnings:N0} skipped)");
            string details = string.Join(Environment.NewLine, target.Issues.Select(issue => $"{IssueText(issue.Kind)} · {issue.Path}"));
            row.SetOutcome(metric, notice, details);
        }

        int warnings = result.Targets.Sum(target => target.Warnings);
        long total = result.Targets.Sum(target => dryRun ? target.Bytes : target.DeletedBytes);
        string title = result.Canceled ? T("A takarítás megszakadt", "Cleanup canceled")
            : dryRun ? T("Az előnézet elkészült", "Preview is ready")
            : T("A takarítás befejeződött", "Cleanup finished");
        string detail = dryRun
            ? T($"Becsült méret: {FormatBytes(total)}", $"Estimated size: {FormatBytes(total)}")
            : T($"Törölt fájlok mérete: {FormatBytes(total)}", $"Size of deleted files: {FormatBytes(total)}");
        if (warnings > 0)
            detail += T($" · {warnings:N0} kihagyás vagy hiba", $" · {warnings:N0} skips or errors");

        try
        {
            logPath = CleanupLog.Save(result, dryRun);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            detail += T(" · A napló mentése sikertelen.", " · Could not save the log.");
        }
        SetStatus(title, detail);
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

    private static string FormatBytes(long bytes)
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
            SetStatus(T("A rendszerablak nem nyílt meg", "System window did not open"),
                error.NativeErrorCode == 1223
                    ? T("A felhasználói célpontok továbbra is elérhetők.", "User targets are still available.")
                    : error.Message);
        }
    }

    private sealed class TargetRow(CleanupTarget target, bool hungarian, Action changed) : INotifyPropertyChanged
    {
        private bool selected = target.SelectedByDefault;
        public CleanupTarget Target { get; } = target;
        public string Name => hungarian ? Target.Hungarian : Target.English;
        public string Metric { get; private set; } = "";
        public string Notice { get; private set; } = "";
        public string IssueDetail { get; private set; } = "";

        public bool Selected
        {
            get => selected;
            set
            {
                if (selected == value)
                    return;
                selected = value;
                PropertyChanged?.Invoke(this, new(nameof(Selected)));
                changed();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public void SetOutcome(string metric, string notice, string issueDetail)
        {
            Metric = metric;
            Notice = notice;
            IssueDetail = issueDetail;
            PropertyChanged?.Invoke(this, new(string.Empty));
        }
    }
}
