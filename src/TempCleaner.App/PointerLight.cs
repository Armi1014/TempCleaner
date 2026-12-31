using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace TempCleaner;

/// <summary>A soft highlight inside a control template, positioned in local device-independent pixels.</summary>
public sealed class PointerLight : Border
{
    private readonly RadialGradientBrush light = new(Color.FromArgb(43, 210, 204, 255), Color.FromArgb(0, 210, 204, 255))
    {
        MappingMode = BrushMappingMode.Absolute, RadiusX = 134, RadiusY = 76
    };
    private bool lit;

    public PointerLight()
    {
        IsHitTestVisible = false;
        Background = light;
        Opacity = 0;
        Loaded += (_, _) =>
        {
            if (TemplatedParent is not Control control) return;
            control.MouseMove += Follow;
            control.MouseLeave += HideLight;
            control.IsEnabledChanged += EnabledChanged;
        };
        Unloaded += (_, _) =>
        {
            if (TemplatedParent is not Control control) return;
            control.MouseMove -= Follow;
            control.MouseLeave -= HideLight;
            control.IsEnabledChanged -= EnabledChanged;
        };
    }

    private void Follow(object sender, MouseEventArgs e)
    {
        if (Window.GetWindow(this) is not MainWindow { MotionEnabled: true }) return;
        light.Center = light.GradientOrigin = e.GetPosition(this);
        if (lit) return;
        lit = true;
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(115)));
    }

    private void EnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsEnabled) FadeOut();
    }

    private void HideLight(object sender, MouseEventArgs e) => FadeOut();

    private void FadeOut()
    {
        if (!lit) return;
        lit = false;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(185)));
    }
}
