using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace TempCleaner;

public partial class MainWindow
{
    private static readonly string[] Themes = ["Nebula", "Ocean", "Aurora", "Sunset", "Obsidian"];
    private RadioButton ThemeOption(string name) => (RadioButton)FindName(name + "Option");
    private void PreviewTheme(object sender, RoutedEventArgs e) => ApplyTheme(((RadioButton)sender).Name[..^6]);

    private void ApplyTheme(string name)
    {
        (string accent, string dark, string body, string rim) = name switch
        {
            "Ocean" => ("#8EDCFF", "#102F48", "#145FA1", "#46E2FF"),
            "Aurora" => ("#83F4CF", "#133934", "#14665C", "#56FFAA"),
            "Sunset" => ("#FFBC95", "#472238", "#A43F64", "#FFB352"),
            "Obsidian" => ("#DBE2F8", "#262936", "#373F55", "#CBCFE3"),
            _ => ("#B7AAFF", "#262146", "#5541B2", "#B675FF")
        };
        static Color C(string value) => (Color)ColorConverter.ConvertFromString(value);
        Color tint = C(accent);
        Resources["Accent"] = new SolidColorBrush(tint);
        Resources["Soft"] = new SolidColorBrush(Color.FromArgb(22, tint.R, tint.G, tint.B));
        Resources["Selected"] = new SolidColorBrush(Color.FromRgb((byte)(tint.R * .39), (byte)(tint.G * .39), (byte)(tint.B * .39)));
        Resources["Primary"] = new LinearGradientBrush(tint, C(rim), 25);
        Frame.Background = new RadialGradientBrush(C(dark), C(name == "Obsidian" ? "#07080C" : "#10101C"))
        {
            Center = new(.21, .37), GradientOrigin = new(.21, .37), RadiusX = .54, RadiusY = .8
        };
        Orb.Palette(name == "Nebula", body, rim);
        if (lastResult == null || !lastResult.Applied)
            Kicker.Foreground = (Brush)Resources["Accent"];
    }

    private void StartTrails()
    {
        if (!MotionEnabled || !IsVisible || WindowState == WindowState.Minimized) return;
        var end = Orb.TranslatePoint(new Point(Orb.ActualWidth * .5, Orb.ActualHeight * .53), Trails);
        var start = ReviewScroll.TranslatePoint(new Point(22, 0), Trails);
        Trails.Children.Clear();
        for (int i = 0; i < 21; i++)
        {
            double radius = 3 + i % 5;
            var dot = new Ellipse
            {
                Width = radius, Height = radius, Opacity = 0,
                Fill = (Brush)FindResource(i % 3 == 0 ? "Good" : "Accent")
            };
            Trails.Children.Add(dot);
            double y = start.Y + (.08 + .78 * ((i * 13) % 21) / 21) * ReviewScroll.ActualHeight;
            var delay = TimeSpan.FromMilliseconds(i * 14);
            var duration = TimeSpan.FromMilliseconds(390 + i % 6 * 34);
            var path = new PathGeometry();
            var figure = new PathFigure { StartPoint = new(start.X, y) };
            figure.Segments.Add(new BezierSegment(new(start.X - 65, y - 64),
                new(end.X + 115, end.Y + 85 * Math.Sin(i)), end, true));
            path.Figures.Add(figure);
            path.Freeze();
            var transform = new MatrixTransform();
            dot.RenderTransform = transform;
            var flight = new MatrixAnimationUsingPath { PathGeometry = path, Duration = duration, BeginTime = delay };
            flight.Completed += (_, _) => Trails.Children.Remove(dot);
            transform.BeginAnimation(MatrixTransform.MatrixProperty, flight);
            dot.BeginAnimation(OpacityProperty, new DoubleAnimation(0, .86, duration / 2)
                { BeginTime = delay, AutoReverse = true });
        }
    }
}
