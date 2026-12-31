using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace TempCleaner;

public enum OrbState { Ready, Scanning, Preview, Cleaning, Complete, Partial, Attention, Canceled }

/// <summary>Vector glass, moving bands and sparks, all in a 400 by 350 design space.</summary>
public sealed class CleanOrb : FrameworkElement
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch clock = new();
    private readonly TranslateTransform floatOffset = new();
    private readonly TranslateTransform nearStars = new();
    private readonly TranslateTransform farStars = new();
    private readonly TranslateTransform sphereOffset = new();
    private Vector velocity;
    private readonly TranslateTransform gaze = new();
    private readonly TranslateTransform reflectionOffset = new();
    private readonly RotateTransform tilt = new();
    private readonly RotateTransform sway = new();
    private readonly BitmapCache idleCache = new(1.25);
    private readonly Stopwatch followClock = new();
    private Vector destination;
    private bool moving;
    private bool motionEnabled = true;
    private bool suspended;
    private OrbState state;
    private double time;
    private bool Busy => state is OrbState.Scanning or OrbState.Cleaning;
    private bool Done => state is OrbState.Complete or OrbState.Partial;
    private bool Caution => state is OrbState.Attention or OrbState.Canceled;
    private static readonly Geometry Spark = Geometry.Parse("M0,-1 C.14,-.27 .27,-.14 1,0 C.27,.14 .14,.27 0,1 C-.14,.27 -.27,.14 -1,0 C-.27,-.14 -.14,-.27 0,-1 Z");

    internal double LoadFactor { get; set; }
    private Brush glass = Violet, halo = VioletGlow, edge = Rim, accent = PinkLight, wave = Ribbon;

    internal void Palette(bool original, string body, string tint)
    {
        glass = original ? Violet : Linear(1, (0, "#18192F"), (.5, body), (1, "#10182E"));
        halo = original ? VioletGlow : Glow("#82" + body[1..]);
        edge = original ? Rim : Linear(.85, (0, "#FFFFFF"), (.4, tint), (.74, "#FFFFFF"), (1, body));
        accent = original ? PinkLight : Glow(tint, .14, .72, .39);
        wave = original ? Ribbon : Linear(.3, (0, "#95" + body[1..]), (.65, "#66" + tint[1..]), (1, tint));
        InvalidateVisual();
    }

    public CleanOrb()
    {
        timer.Tick += (_, _) => Advance();
        IsVisibleChanged += (_, _) => UpdateTimer();
        Loaded += (_, _) => UpdateTimer();
        Unloaded += (_, _) => StopMotion();
        SnapsToDevicePixels = false;
        RenderTransformOrigin = new Point(.5, .53);
        RenderTransform = new TransformGroup { Children = { sway, floatOffset } };
    }

    public void Show(OrbState value, bool animate = true)
    {
        if (state == value && value == OrbState.Ready && clock.IsRunning) return;
        state = value;
        if (animate) clock.Restart();
        else clock.Reset();
        UpdateTimer();
    }

    internal void ConfigureMotion(bool enabled, bool paused)
    {
        if (motionEnabled == enabled && suspended == paused) return;
        motionEnabled = enabled;
        suspended = paused;
        UpdateTimer();
    }

    // Float the cached artwork as a unit. Only the pointer and state changes move layers independently.
    private static void Float(Animatable transform, DependencyProperty property, double amount, double seconds)
    {
        var animation = new DoubleAnimation(-amount, amount, TimeSpan.FromSeconds(seconds))
        {
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        Timeline.SetDesiredFrameRate(animation, 30);
        transform.BeginAnimation(property, animation);
    }

    private void StopMotion()
    {
        timer.Stop();
        floatOffset.BeginAnimation(TranslateTransform.YProperty, null);
        sway.BeginAnimation(RotateTransform.AngleProperty, null);
        CacheMode = null;
        if (moving) CompositionTarget.Rendering -= Follow;
        moving = false;
        velocity = destination = default;
        nearStars.X = nearStars.Y = farStars.X = farStars.Y = sphereOffset.X = sphereOffset.Y = 0;
        gaze.X = gaze.Y = reflectionOffset.X = reflectionOffset.Y = tilt.Angle = 0;
    }

    internal void LookAt(Vector direction)
    {
        if (!motionEnabled || suspended || !IsVisible || !IsLoaded) return;
        destination = direction * 13;
        if (moving) return;
        if ((destination - new Vector(gaze.X, gaze.Y)).LengthSquared < .0025) return;
        CacheMode = null;
        moving = true;
        followClock.Restart();
        CompositionTarget.Rendering += Follow;
    }

    private void Follow(object? sender, EventArgs e)
    {
        Vector current = new(gaze.X, gaze.Y);
        // Exact critically damped spring, independent of monitor refresh rate.
        const double frequency = 19;
        double dt = Math.Min(.075, followClock.Elapsed.TotalSeconds);
        followClock.Restart();
        var delta = current - destination;
        var kick = velocity + delta * frequency;
        double decay = Math.Exp(-frequency * dt);
        current = destination + (delta + kick * dt) * decay;
        velocity = (velocity - kick * (frequency * dt)) * decay;
        if ((current - destination).LengthSquared < .0004 && velocity.LengthSquared < .04)
        {
            current = destination;
            velocity = default;
            CompositionTarget.Rendering -= Follow;
            moving = false;
            CacheIfIdle();
        }
        nearStars.X = current.X * .82;
        nearStars.Y = current.Y * .82;
        farStars.X = -current.X * .38;
        farStars.Y = -current.Y * .38;
        sphereOffset.X = current.X * .3;
        sphereOffset.Y = current.Y * .3;
        gaze.X = current.X;
        gaze.Y = current.Y;
        reflectionOffset.X = -current.X * .68;
        reflectionOffset.Y = -current.Y * .55;
        tilt.Angle = current.X * .48;
    }

    private void UpdateTimer()
    {
        StopMotion();
        if (!IsLoaded || !IsVisible || suspended) return;
        Advance();
        if (!motionEnabled) return;
        if (state == OrbState.Ready)
        {
            Float(floatOffset, TranslateTransform.YProperty, 5, 2.8);
            Float(sway, RotateTransform.AngleProperty, 2.75, 4.2);
        }
        if (Busy || time < 1.65)
            timer.Start();
    }

    private void Advance()
    {
        time = motionEnabled && clock.IsRunning ? clock.Elapsed.TotalSeconds : 2;
        if (!motionEnabled || (!Busy && time >= 1.65))
        {
            timer.Stop();
            CacheIfIdle();
        }
        InvalidateVisual();
    }

    private void CacheIfIdle()
    {
        if (state == OrbState.Ready && motionEnabled && !moving && !timer.IsEnabled)
            CacheMode = idleCache;
    }

    private static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    private static Brush Linear(double angle, params (double Offset, string Color)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(Math.Cos(angle), Math.Sin(angle)) };
        foreach (var stop in stops)
            brush.GradientStops.Add(new(Hex(stop.Color), stop.Offset));
        brush.Freeze();
        return brush;
    }

    private static Brush Glow(string color, double x = .5, double y = .5, double radius = .5)
    {
        var tint = Hex(color);
        var center = new Point(x, y);
        return new RadialGradientBrush(tint, Color.FromArgb(0, tint.R, tint.G, tint.B))
        {
            Center = center, GradientOrigin = center, RadiusX = radius, RadiusY = radius
        };
    }

    private static readonly Brush Violet = Linear(1, (0,"#28206C"), (.46,"#5541B2"), (1,"#1C226A"));
    private static readonly Brush Sea = Linear(1, (0,"#104C6D"), (.5,"#157F8F"), (1,"#103E67"));
    private static readonly Brush Rim = Linear(.83, (0,"#FBF5FF"), (.25,"#A195FF"), (.46,"#698CFF"),
        (.72,"#99F8FF"), (.86,"#F5F9FF"), (1,"#777BFF"));
    private static readonly Brush Reflection = Linear(1.57, (0,"#BDF7F0FF"), (.25,"#33B0A3FF"), (1,"#00A8BBFF"));
    private static readonly Brush Ribbon = Linear(.27, (0,"#928279FF"), (.42,"#5CE486FF"), (.69,"#B67579FF"), (1,"#FE54DFFF"));
    private static readonly Brush Surf = Linear(.1, (0,"#F779E4FF"), (.28,"#A47575FF"), (.6,"#477478FF"), (1,"#A9BCA2FF"));
    private static readonly Brush Mint = Linear(.4, (0,"#E195FEFA"), (.55,"#4529DBC4"), (1,"#C378FFE6"));
    private static readonly Brush Shine = Linear(1.57, (0,"#FFFFFF"), (1,"#D8E9FF"));
    private static readonly Brush[] Dots = [Brushes.White, Brushes.Aquamarine, Brushes.Plum, Brushes.LightSkyBlue];
    private static readonly Geometry Gloss = Geometry.Parse("M-102,-30 C-77,-153 63,-130 97,-45 C54,-107 -39,-46 -102,-30Z");
    private static readonly Geometry Glint = Geometry.Parse("M-90,-55 Q-65,-106 -5,-102 Q-52,-94 -90,-55 Z");
    private static readonly PathGeometry Check = PathGeometry.CreateFromGeometry(Geometry.Parse("M-40,0 L-12,26 43,-31"));
    private static readonly Geometry Alert = Geometry.Parse("M0,-32 V7 M0,32 V33");
    private static readonly Geometry Pause = Geometry.Parse("M-14,-26 V26 M14,-26 V26");
    private static readonly Geometry Arc = Geometry.Parse("M-118,0 A118,118 0 0 1 77,-89");
    private static readonly Brush Amber = new SolidColorBrush(Hex("#FFCB88"));
    private static readonly Brush VioletGlow = Glow("#915E50FF");
    private static readonly Brush GreenGlow = Glow("#7623ECC9");
    private static readonly Brush BlueLight = Glow("#E626D9FF", .8, .83, .47);
    private static readonly Brush Highlight = Glow("#B7FFFFFF", .81, .83, .18);
    private static readonly Brush Shadow = Glow("#8424217C");
    private static readonly Brush VioletLight = Glow("#D99E78FF", .32, .24, .6);
    private static readonly Brush MintLight = Glow("#AE39FFCF", .32, .24, .6);
    private static readonly Brush PinkLight = Glow("#FEED8EFF", .14, .72, .39);
    private static readonly Brush GreenLight = Glow("#B624CFA7", .14, .72, .39);

    protected override void OnRender(DrawingContext dc)
    {
        double scale = Math.Min(ActualWidth / 400, ActualHeight / 350);
        if (scale <= 0) return;
        dc.PushTransform(new TranslateTransform(ActualWidth / 2, ActualHeight * .53));
        dc.PushTransform(new ScaleTransform(scale, scale));
        double t = Math.Min(time / 1.55, 1);
        double enter = 1 - Math.Pow(1 - t, 5);
        double phase = Busy ? time * 3 : enter * 2;
        double pulse = Busy ? Math.Sin(phase) * .025 : (Done ? .14 : .055) * Math.Exp(-6 * t) * Math.Sin(16 * t);
        dc.DrawEllipse(Done ? GreenGlow : halo, null, default, 202, 180);
        DrawDust(dc, phase);
        if (state == OrbState.Complete && t < 1) Celebrate(dc, t);
        dc.PushTransform(sphereOffset);
        dc.PushTransform(new ScaleTransform(1 + pulse, 1 + pulse));
        var sphere = new EllipseGeometry(default, 108, 108);
        dc.PushClip(sphere);
        dc.DrawGeometry(glass, null, sphere);
        if (state is OrbState.Preview or OrbState.Cleaning)
        {
            double level = LoadFactor * (state == OrbState.Cleaning ? 1 - enter : 1);
            dc.PushOpacity(.48 * level);
            dc.DrawEllipse(Amber, null, new Point(0, 157 - 91 * level), 133, 104);
            dc.Pop();
        }
        if (Done)
        {
            dc.PushOpacity(enter);
            dc.DrawGeometry(Sea, null, sphere);
            dc.Pop();
        }
        dc.DrawEllipse(Done ? MintLight : VioletLight, null, default, 109, 109);
        dc.DrawEllipse(BlueLight, null, default, 109, 109);
        dc.DrawEllipse(Done ? GreenLight : accent, null, default, 109, 109);
        double drift = 18 * Math.Sin(phase);
        dc.PushTransform(tilt);
        Band(dc, Done ? Mint : wave, -35, 75 + drift, -64, 15, 50, drift);
        Band(dc, Done ? Mint : Surf, 22, -40, 100 - drift, -22, 68, -drift);
        Band(dc, Done ? Mint : wave, 37, 132, 30 + drift, -38, 28, drift);
        dc.Pop();
        dc.PushTransform(reflectionOffset);
        dc.DrawGeometry(Reflection, null, Gloss);
        dc.DrawGeometry(Reflection, null, Glint);
        dc.DrawEllipse(Highlight, null, default, 109, 109);
        dc.Pop();
        dc.Pop();
        dc.DrawGeometry(null, new Pen(edge, 2.2), sphere);
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(58,230,220,255)), 5), default, 104, 104);
        if (Busy)
        {
            dc.PushTransform(new RotateTransform(time * 180));
            dc.DrawGeometry(null, new Pen(Shine, 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
                Arc);
            dc.Pop();
        }
        dc.PushTransform(gaze);
        dc.DrawEllipse(Shadow, null, default, 78, 70);
        if (Done || Caution)
        {
            double pop = .55 + .45 * Math.Min(1, enter * 2.4);
            dc.PushTransform(new ScaleTransform(pop, pop));
            var pen = new Pen(Shine, 12) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            if (Done && time < .42)
            {
                double stroke = 1 - Math.Pow(1 - time / .42, 2);
                Check.GetPointAtFractionLength(stroke, out Point end, out _);
                Point start = new(-40, 0), bend = new(-12, 26);
                if (end.X < bend.X)
                    dc.DrawLine(pen, start, end);
                else
                {
                    dc.DrawLine(pen, start, bend);
                    dc.DrawLine(pen, bend, end);
                }
            }
            else dc.DrawGeometry(null, pen, Done ? Check : state == OrbState.Canceled ? Pause : Alert);
            dc.Pop();
            if (state == OrbState.Partial)
            {
                dc.PushTransform(new TranslateTransform(77, 72));
                dc.DrawEllipse(Amber, new Pen(Shadow, 3), default, 23, 23);
                dc.PushTransform(new ScaleTransform(.34, .34));
                dc.DrawGeometry(null, new Pen(Brushes.MidnightBlue, 14) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Alert);
                dc.Pop();
                dc.Pop();
            }
        }
        else
        {
            dc.PushTransform(new RotateTransform(Busy ? time * 45 : 0));
            Star(dc, -9, 6, 50, Shine);
            Star(dc, 32, -32, 18, Brushes.White);
            Star(dc, 35, 31, 10, Shine);
            dc.Pop();
        }
        dc.Pop();
        dc.Pop();
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    private static void Band(DrawingContext dc, Brush brush, double start, double a, double b, double end,
        double width, double drift)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new(-120, start), true, true);
            g.BezierTo(new(-42, a), new(30, b), new(120, end), true, true);
            g.LineTo(new(120, end + width), false, false);
            g.BezierTo(new(32, b + width + drift), new(-70, a + width), new(-120, start + 8), false, false);
        }
        dc.DrawGeometry(brush, new Pen(new SolidColorBrush(Color.FromArgb(84, 226, 238, 255)), 1.25), geometry);
    }

    private static void Star(DrawingContext dc, double x, double y, double radius, Brush fill)
    {
        dc.PushTransform(new TranslateTransform(x, y));
        dc.PushTransform(new ScaleTransform(radius, radius));
        dc.DrawGeometry(fill, null, Spark);
        dc.Pop();
        dc.Pop();
    }

    private void DrawDust(DrawingContext dc, double phase)
    {
        for (int i = 0; i < 36; i++)
        {
            double angle = i * 2.4 + phase * .055;
            double radius = 123 + (i * 43 % 62);
            double x = Math.Cos(angle) * radius, y = Math.Sin(angle) * radius * .9;
            if (Math.Abs(y) > 148 || Math.Abs(x) + Math.Abs(y) < 121) continue;
            dc.PushTransform(i % 7 == 0 ? nearStars : farStars);
            dc.PushOpacity(.53 + .34 * Math.Cos(i + phase));
            if (i % 7 == 0) Star(dc, x, y, 5 + i % 6, Dots[i % 4]);
            else dc.DrawEllipse(Dots[i % 4], null, new(x, y), 1.5, 1.5);
            dc.Pop();
            dc.Pop();
        }
        dc.PushTransform(nearStars);
        Star(dc, -122, -72, 10, Shine);
        Star(dc, 113, 70, 7, Brushes.Aquamarine);
        dc.Pop();
    }

    private static void Celebrate(DrawingContext dc, double t)
    {
        double ease = 1 - Math.Pow(1 - t, 3);
        dc.PushOpacity(1 - t);
        dc.DrawEllipse(null, new Pen(Brushes.Aquamarine, 2 * (1 - t)), default, 104 + ease * 62, 104 + ease * 62);
        for (int i = 0; i < 42; i++)
        {
            double angle = i * 2.4;
            double radius = 93 + ease * (37 + i * 19 % 62);
            double x = Math.Cos(angle) * radius, y = Math.Sin(angle) * radius * .87 + 58 * t * t;
            Star(dc, x, y, (1 - t) * (4 + i % 9), Dots[i % 4]);
        }
        dc.Pop();
    }
}
