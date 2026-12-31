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
        SettingsPanel.IsEnabled = false;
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
        SettingsPanel.IsEnabled = true;
        Workspace.IsEnabled = SettingsPanel.Visibility != Visibility.Visible;
        if (Workspace.IsEnabled) FocusAction();
        else GuardButton.Focus();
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
        Details.Children.Add(ActionButton(T("Fájlok védelme", "File protection"), () => OpenProtection(sender, e)));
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
        Details.Children.Add(Label(T("A védett fájlokat a TempCleaner kihagyja, akkor is, ha a teljes kategóriát kijelölöd.",
            "TempCleaner skips protected files even when you select the entire category.")));
        Details.Children.Add(Label(T("Frissen módosított fájlok védelme", "Protect recently modified files"), "Ink", 16));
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
        if (policy.Paths.Length == 0)
            Details.Children.Add(Label(T("Még nincs hozzáadott fájl vagy mappa.", "No files or folders added yet.")));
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
        var metrics = new UniformGrid { Columns = 3, Margin = new Thickness(-4, 0, -4, 12) };
        void Metric(string title, string number, string color)
        {
            var stack = new StackPanel();
            stack.Children.Add(Label(title, "Subtle", 13));
            stack.Children.Add(new Viewbox
            {
                StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left,
                Child = Label(number, color, 23)
            });
            metrics.Children.Add(new Border
            {
                Background = (Brush)FindResource("Soft"), CornerRadius = new(12),
                Margin = new Thickness(4), Padding = new Thickness(12, 6, 12, 6), Child = stack
            });
        }
        Metric(T("Törölt adatok", "Total removed"), FormatBytes(bytes), "Accent");
        Metric(T("Törölt fájlok", "Files removed"), $"{runs.Sum(r => r.Files):N0}", "Ink");
        Metric(T("Sikeres takarítások", "Completed runs"), $"{runs.Count(r => r.Successful):N0} / {runs.Length:N0}", "Good");
        Details.Children.Add(metrics);

        DockPanel Pair(TextBlock left, TextBlock right)
        {
            var panel = new DockPanel();
            DockPanel.SetDock(right, Dock.Right);
            panel.Children.Add(right);
            panel.Children.Add(left);
            return panel;
        }
        var graph = new UniformGrid { Columns = 30, Height = 84 };
        var days = Enumerable.Range(-29, 30).Select(i => DateTime.Today.AddDays(i)).Select(date =>
            (Date: date, Bytes: (long)Math.Min(long.MaxValue, runs.Where(r => r.When.LocalDateTime.Date == date)
                .Sum(r => (decimal)r.Bytes)))).ToArray();
        long month = (long)Math.Min(long.MaxValue, days.Sum(day => (decimal)day.Bytes));
        Details.Children.Add(Pair(Label(T("Törölt adatok · elmúlt 30 nap", "Size removed · last 30 days"), "Ink", 16),
            Label(FormatBytes(month), "Accent", 16)));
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
            var cell = new Grid { Background = Brushes.Transparent, ToolTip = bar.ToolTip };
            cell.Children.Add(bar);
            graph.Children.Add(cell);
            if (MotionEnabled)
                bar.BeginAnimation(HeightProperty, new DoubleAnimation(4, height, TimeSpan.FromMilliseconds(380))
                    { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        Details.Children.Add(graph);
        Details.Children.Add(Pair(Label(days[0].Date.ToString("MMM d"), "Subtle", 12),
            Label(T("Ma", "Today"), "Subtle", 12)));
        Details.Children.Add(Label(T("Legutóbbi takarítások", "Recent cleanups"), "Ink", 16));
        foreach (var run in runs.Take(20))
        {
            string color = run.Successful ? "Good" : run.RoutineOnly && run.ExitCode == 1 ? "Subtle" : "Warning";
            string status = run.ExitCode switch
            {
                3 => T("Megszakítva", "Canceled"),
                2 when run.Successful => T("Sikeres", "Complete"),
                1 when run.RoutineOnly => T("Kihagyva", "Skipped"),
                2 => T("Részleges", "Partial"),
                1 => T("Sikertelen", "Failed"), _ => T("Sikeres", "Complete")
            };
            var row = new DockPanel { Margin = new Thickness(2, 5, 2, 6) };
            var size = Label(FormatBytes(run.Bytes), "Ink", 16);
            size.VerticalAlignment = VerticalAlignment.Center;
            size.Margin = new Thickness(12, 0, 3, 0);
            DockPanel.SetDock(size, Dock.Right);
            row.Children.Add(size);
            var outcome = Label(status, color);
            outcome.Width = 108;
            outcome.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(outcome);
            var info = new StackPanel();
            var stamp = Label(run.When.LocalDateTime.ToString("g"), "Ink");
            stamp.Margin = new Thickness(2, 1, 0, 0);
            var counts = Label(FileCount(run.Files) + IssueSummary(run.Skipped, 0), "Subtle", 13);
            counts.Margin = new Thickness(2, 2, 0, 1);
            info.Children.Add(stamp);
            info.Children.Add(counts);
            row.Children.Add(info);
            Details.Children.Add(new Border { BorderThickness = new Thickness(0, 1, 0, 0),
                BorderBrush = (Brush)FindResource("Line"), Child = row });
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
