using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace TempCleaner;

public partial class MainWindow
{
    private void Detail(string heading)
    {
        bool open = DetailPanel.IsVisible;
        Workspace.IsEnabled = false;
        DetailPanel.Visibility = Visibility.Visible;
        DetailHeading.Text = heading;
        DetailClose.Content = T("Bezárás", "Close");
        DetailError.Text = "";
        Details.Children.Clear();
        DetailScroll.ScrollToTop();
        DetailClose.Focus();
        if (!open && MotionEnabled)
            DetailPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)));
    }

    private void CloseDetail(object sender, RoutedEventArgs e)
    {
        DetailPanel.Visibility = Visibility.Collapsed;
        Details.Children.Clear();
        Workspace.IsEnabled = true;
        FocusAction();
    }

    private TextBlock Label(string text, string color = "Subtle", int size = 14) => new()
    {
        Text = text, Foreground = (Brush)FindResource(color), TextWrapping = TextWrapping.Wrap, FontSize = size,
        Margin = new Thickness(2, 5, 2, 6), FontWeight = size > 15 ? FontWeights.SemiBold : FontWeights.Normal
    };

    private Button ActionButton(string label, Action click, bool selected = false)
    {
        var button = new Button
        {
            Style = (Style)FindResource("Action"), Content = label, Margin = new Thickness(2, 4, 2, 4),
            Foreground = (Brush)FindResource(selected ? "Ink" : "Accent"),
            Background = (Brush)FindResource(selected ? "Selected" : "Soft")
        };
        button.Click += (_, _) =>
        {
            try { click(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
            {
                DetailError.Text = ex.Message;
            }
        };
        return button;
    }

    private void FileActions(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ReviewCategory.FileChoice file }) return;
        Detail(file.Name);
        Details.Children.Add(Label(file.Info));
        Details.Children.Add(Label(file.Size, "Ink", 19));
        Details.Children.Add(ActionButton(T("Megmutatás az Intézőben", "Show in Explorer"), () =>
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
                { UseShellExecute = false, Arguments = "/select,\"" + file.FullPath + "\"" };
            Process.Start(start)?.Dispose();
        }));
        void Keep(string path)
        {
            var policy = ProtectionPolicy.Load(PolicyPath);
            ChangePolicy(policy, policy with { Paths = [.. policy.Paths.Append(path).Distinct(StringComparer.OrdinalIgnoreCase)] });
            CloseDetail(sender, e);
        }
        Details.Children.Add(ActionButton(T("A fájl mindig maradjon meg", "Always keep this file"), () => Keep(file.FullPath)));
        Details.Children.Add(ActionButton(T("A teljes mappa védelme", "Protect the entire folder"),
            () => Keep(Path.GetDirectoryName(file.FullPath)!)));
        Details.Children.Add(ActionButton(T("Védelem kezelése", "Manage protection"), () => OpenProtection(sender, e)));
    }

    private void ChangePolicy(ProtectionPolicy old, ProtectionPolicy next)
    {
        next.Save(PolicyPath, old);
        if (scanPlan == null) return;
        // Relaxing a rule must never silently select previously protected entries.
        var protectedNow = scanPlan.ProtectedEntries(GentleAge ? next with { Days = 7 } : next, DateTime.UtcNow);
        if (!locked.IsSubsetOf(protectedNow))
        {
            SelectionChanged();
            return;
        }
        locked.UnionWith(protectedNow);
        BindReview();
        UpdateFileSelection();
    }

    private void OpenProtection(object sender, RoutedEventArgs e)
    {
        Detail(T("Fájlok védelme", "File protection"));
        ProtectionPolicy policy;
        try { policy = ProtectionPolicy.Load(PolicyPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DetailError.Text = ex.Message;
            return;
        }
        void Apply(ProtectionPolicy next)
        {
            ChangePolicy(policy, next);
            OpenProtection(sender, e);
        }
        void Add(string path) => Apply(policy with
        {
            Paths = [.. policy.Paths.Append(Path.GetFullPath(path)).Distinct(StringComparer.OrdinalIgnoreCase)]
        });
        Details.Children.Add(Label(T("Módosítás óta eltelt idő", "Protect recently modified files"), "Ink", 16));
        var age = new UniformGrid { Columns = 3 };
        foreach (int days in new[] { 0, 1, 7 })
        {
            string label = days == 0 ? T("Ki", "Off") : days == 1 ? T("24 óra", "24 hours") : T("7 nap", "7 days");
            age.Children.Add(ActionButton(label, () => Apply(policy with { Days = days }), policy.Days == days));
        }
        Details.Children.Add(age);
        if (GentleAge) Details.Children.Add(Label(SmartHint.Text, "Good"));
        Details.Children.Add(Label(T("A módosítás azonnal érvényes az alkalmazásban és a parancssorban. A védelem feloldása új elemzést igényelhet.",
            "Changes apply immediately to the app and CLI. Removing protection may require a new scan.")));
        Details.Children.Add(Label(T("Mindig maradjon meg", "Always keep"), "Ink", 16));
        var add = new UniformGrid { Columns = 2 };
        add.Children.Add(ActionButton(T("+ Fájl", "+ File"), () =>
        {
            var dialog = new OpenFileDialog();
            if (dialog.ShowDialog(this) == true) Add(dialog.FileName);
        }));
        add.Children.Add(ActionButton(T("+ Mappa", "+ Folder"), () =>
        {
            var dialog = new OpenFolderDialog();
            if (dialog.ShowDialog(this) == true) Add(dialog.FolderName);
        }));
        Details.Children.Add(add);
        foreach (string path in policy.Paths)
        {
            var row = new DockPanel();
            var remove = ActionButton(T("Feloldás", "Unprotect"), () =>
                Apply(policy with { Paths = policy.Paths.Where(p => p != path).ToArray() }));
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(Label(path));
            Details.Children.Add(row);
        }
    }

    private void OpenStats(object sender, RoutedEventArgs e)
    {
        Detail(T("Statisztika", "Cleanup history"));
        History[] runs;
        try { runs = History.Load(HistoryPath); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DetailError.Text = error.Message;
            return;
        }
        if (runs.Length == 0)
        {
            Details.Children.Add(Label(T("Itt látod majd az első takarítás eredményét.", "Your first cleanup will appear here.")));
            return;
        }
        long bytes = (long)Math.Min(long.MaxValue, runs.Sum(r => (decimal)r.Bytes));
        Details.Children.Add(Label(FormatBytes(bytes), "Accent", 32));
        Details.Children.Add(Label(F("{0:N0} törölt fájl  ·  {1:N0} sikeres takarítás  ·  {2:N0} futás",
            "Files removed  {0:N0}   ·   Successful  {1:N0}   ·   Runs  {2:N0}",
            runs.Sum(r => r.Files), runs.Count(r => r.Successful), runs.Length), "Ink"));
        Details.Children.Add(Label(T("Törölt fájlok mérete · elmúlt 30 nap", "Size removed · last 30 days")));
        var graph = new UniformGrid { Columns = 30, Height = 84 };
        var days = Enumerable.Range(-29, 30).Select(i => DateTime.Today.AddDays(i)).Select(date =>
            (Date: date, Bytes: (long)Math.Min(long.MaxValue, runs.Where(r => r.When.LocalDateTime.Date == date)
                .Sum(r => (decimal)r.Bytes)))).ToArray();
        long max = days.Max(d => d.Bytes);
        foreach (var day in days)
        {
            double height = 4 + 76d * day.Bytes / Math.Max(1, max);
            var bar = new Border
            {
                Height = height, Margin = new Thickness(2, 0, 2, 0), VerticalAlignment = VerticalAlignment.Bottom,
                Background = (Brush)FindResource(day.Bytes == 0 ? "Line" : "Accent"), CornerRadius = new(4),
                ToolTip = $"{day.Date:d} · {FormatBytes(day.Bytes)}"
            };
            graph.Children.Add(bar);
            if (MotionEnabled)
                bar.BeginAnimation(HeightProperty, new DoubleAnimation(4, height, TimeSpan.FromMilliseconds(380))
                    { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        Details.Children.Add(graph);
        Details.Children.Add(Label(T("Legutóbbi takarítások", "Recent cleanups"), "Ink", 16));
        foreach (var run in runs.Take(20))
        {
            var row = new DockPanel();
            var size = Label(FormatBytes(run.Bytes), run.Successful ? "Good" : run.RoutineOnly && run.ExitCode == 1 ? "Subtle" : "Warning");
            DockPanel.SetDock(size, Dock.Right);
            row.Children.Add(size);
            string status = run.ExitCode switch
            {
                3 => T("Megszakítva", "Canceled"),
                2 when run.Successful => T("Sikeres", "Complete"),
                1 when run.RoutineOnly => T("Kihagyva", "Skipped"),
                2 => T("Részleges", "Partial"),
                1 => T("Sikertelen", "Failed"), _ => T("Sikeres", "Complete")
            };
            row.Children.Add(Label($"{run.When.LocalDateTime:g}   ·   {status}   ·   {FileCount(run.Files)}{IssueSummary(run.Skipped, 0)}"));
            Details.Children.Add(row);
        }
        Details.Children.Add(Label(T("Az utolsó 1000 asztali takarítás helyi összesítése. A naplók külön maradnak.",
            "Totals cover the last 1,000 desktop runs on this PC. Logs are separate.")));
        bool armed = false;
        Button? clear = null;
        clear = ActionButton(T("Előzmények törlése", "Clear history"), () =>
        {
            if (!armed)
            {
                armed = true;
                clear!.Content = T("Törlés megerősítése", "Confirm clear history");
                return;
            }
            if (History.Save(HistoryPath, null)) OpenStats(sender, e);
            else DetailError.Text = T("Nem sikerült", "Could not finish");
        });
        Details.Children.Add(clear);
    }
}
