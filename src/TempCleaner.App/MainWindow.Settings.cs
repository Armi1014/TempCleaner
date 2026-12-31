using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace TempCleaner;

public partial class MainWindow
{
    private bool animations;
    internal string PreferencesPath { get; init; } = AppPreferences.FilePath;
    internal bool MotionEnabled => animations && SystemParameters.ClientAreaAnimation;

    private void OpenSettings(object sender, RoutedEventArgs e)
    {
        if (active != null || Confirming) return;
        OptionsScroll.ScrollToTop();
        var language = prefs.Language switch { "hu" => HungarianOption, "de" => GermanOption, "es" => SpanishOption, _ => EnglishOption };
        language.IsChecked = true;
        ThemeOption(prefs.Theme).IsChecked = true;
        TrayOption.IsChecked = prefs.Tray;
        UpdatesOption.IsChecked = prefs.Updates;
        UpdateVersionLabel();
        MotionOption.IsChecked = animations;
        UpdateMotionHint();
        PreferencesError.Visibility = Visibility.Collapsed;
        Workspace.IsEnabled = false;
        Orb.LookAt(default);
        SettingsPanel.Visibility = Visibility.Visible;
        if (MotionEnabled)
            SettingsPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        language.Focus();
    }

    private void CloseSettings(object sender, RoutedEventArgs e)
    {
        ApplyTheme(prefs.Theme);
        SettingsPanel.Visibility = Visibility.Collapsed;
        Workspace.IsEnabled = true;
        RefreshApps();
        SettingsButton.Focus();
    }

    private void SaveSettings(object sender, RoutedEventArgs e)
    {
        string language = HungarianOption.IsChecked == true ? "hu" : GermanOption.IsChecked == true ? "de"
            : SpanishOption.IsChecked == true ? "es" : "en";
        string theme = Themes.Single(t => ThemeOption(t).IsChecked == true);
        bool enableMotion = MotionOption.IsChecked == true;
        var changed = SnapshotPreferences() with
        {
            Language = language, Animations = enableMotion, Theme = theme,
            Tray = TrayOption.IsChecked == true, Updates = UpdatesOption.IsChecked == true
        };
        try
        {
            changed.Save(PreferencesPath);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            PreferencesError.Text = T("A mentés sikertelen. Ellenőrizd a mappa írási engedélyeit.",
                "Could not save preferences. Check folder permissions.");
            PreferencesError.Visibility = Visibility.Visible;
            return;
        }

        bool translate = prefs.Language != language;
        bool enableUpdates = !prefs.Updates && changed.Updates;
        prefs = changed;
        animations = enableMotion;
        ApplyTheme(theme);
        Orb.ConfigureMotion(MotionEnabled, WindowState == WindowState.Minimized);
        if (translate)
        {
            hungarian = language == "hu";
            rows = rows.Select(row => new TargetRow(row.Target, hungarian, ManualSelection, row.Selected, language)).ToArray();
            BindTargets();
            Localize();
            // The approved plan belongs to the scan, not its presentation language.
            if (lastResult != null)
            {
                BindReview();
                ShowResult(lastResult, !lastResult.Applied, animate: false);
                RefreshControls();
            }
            else SelectionChanged();
        }
        CloseSettings(sender, e);
        if (desktop && !systemLaunch)
        {
            ConfigureTray();
            if (enableUpdates) _ = CheckVersion();
        }
    }

    private void UpdateMotionHint()
    {
        MotionOption.IsEnabled = SystemParameters.ClientAreaAnimation;
        MotionHint.Text = MotionOption.IsEnabled
            ? T("Lebegés, fényhatások és animált visszajelzések.", "Floating orb, pointer effects and animated results.")
            : T("A Windowsban ki vannak kapcsolva az animációk.", "Animations are disabled in Windows.");
    }

    private void WindowsPreferencesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SystemParameters.ClientAreaAnimation)) return;
        Orb.ConfigureMotion(MotionEnabled, WindowState == WindowState.Minimized);
        UpdateMotionHint();
    }

    private void TrackPointer(object sender, MouseEventArgs e)
    {
        if (!MotionEnabled || !Workspace.IsEnabled) return;
        Point local = e.GetPosition(Orb);
        var direction = local - new Point(Orb.ActualWidth * .5, Orb.ActualHeight * .53);
        Orb.LookAt(direction / Math.Sqrt(145 * 145 + direction.LengthSquared));
    }

    private void ReleasePointer(object? sender, EventArgs e) => Orb.LookAt(default);

    private void AnimateSelection(object sender, RoutedEventArgs e)
    {
        if (!MotionEnabled || sender is not CheckBox { IsLoaded: true } box) return;
        bool selected = box.IsChecked == true;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        if (box.Template.FindName("SelectedGlow", box) is FrameworkElement glow)
            Fade(glow, 245);
        if (box.Template.FindName("Mark", box) is FrameworkElement mark)
        {
            Fade(mark, 165);
            var scale = new ScaleTransform();
            mark.RenderTransform = scale;
            var pop = new DoubleAnimation(selected ? .48 : 1, selected ? 1 : .55, TimeSpan.FromMilliseconds(selected ? 285 : 165))
            {
                EasingFunction = selected ? new BackEase { Amplitude = .6, EasingMode = EasingMode.EaseOut } : ease,
                FillBehavior = FillBehavior.Stop
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        }

        void Fade(UIElement element, int milliseconds)
        {
            double from = element.HasAnimatedProperties ? element.Opacity : selected ? 0 : 1;
            var fade = new DoubleAnimation(from, selected ? 1 : 0, TimeSpan.FromMilliseconds(milliseconds))
            {
                EasingFunction = ease, FillBehavior = FillBehavior.Stop
            };
            element.BeginAnimation(OpacityProperty, fade);
        }
    }
}
