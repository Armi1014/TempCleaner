using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace TempCleaner;

public partial class MainWindow
{
    private long ExcludedCount => scanPlan == null || plan == null ? 0 :
        scanPlan.Preview.Targets.Sum(t => (long)t.Files) - plan.Preview.Targets.Sum(t => (long)t.Files);

    private void BindReview()
    {
        if (scanPlan == null || !Reviewing) return;
        var previous = ReviewView.Items.OfType<ReviewCategory>().FirstOrDefault(group => group.Expanded);
        var groups = scanPlan.Preview.Targets.Select(target => new ReviewCategory(
            rows.Single(row => row.Target.Id == target.Id), scanPlan, target.Files, excluded, hungarian, UpdateFileSelection, locked, prefs.Language))
            .ToArray();
        if (previous != null && groups.FirstOrDefault(g => g.Row.Target.Id == previous.Row.Target.Id) is { } current)
        {
            current.Sort = previous.Sort;
            current.Query = previous.Query;
            current.Expanded = true;
        }
        ReviewView.ItemsSource = groups;
    }

    private void UpdateFileSelection()
    {
        if (scanPlan == null || active != null || Confirming) return;
        plan = SelectedPlan(scanPlan);
        lastResult = plan.Preview;
        ShowResult(lastResult, scan: true, animate: false);
        RefreshControls();
    }

    private void ToggleCategory(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ReviewCategory group } button) return;
        foreach (ReviewCategory other in ReviewView.Items)
            if (other != group) other.Expanded = false;
        group.Expanded = !group.Expanded;
        if (!group.Expanded) return;
        Dispatcher.InvokeAsync(() =>
        {
            if (button.IsVisible && group.Expanded)
                ReviewScroll.ScrollToVerticalOffset(ReviewScroll.VerticalOffset + button.TranslatePoint(default, ReviewScroll).Y);
        }, DispatcherPriority.Loaded);
    }

    private void SortFiles(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ReviewCategory group }) group.NextSort();
    }

    private void ToggleFiles(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ReviewCategory group }) group.ToggleMatches();
    }

    private void RevealFileList(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is FrameworkElement { IsVisible: true } panel && MotionEnabled)
            panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)));
    }

    private void ScrollFiles(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer scroll) return;
        if ((e.Delta > 0 && scroll.VerticalOffset <= 0) || (e.Delta < 0 && scroll.VerticalOffset >= scroll.ScrollableHeight))
        {
            ReviewScroll.ScrollToVerticalOffset(ReviewScroll.VerticalOffset - e.Delta);
            e.Handled = true;
        }
    }
}
