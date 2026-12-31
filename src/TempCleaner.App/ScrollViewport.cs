using System.Globalization;
using System.Windows.Data;

namespace TempCleaner;

// WPF Track sizes the thumb from the viewport ratio, ignoring Thumb.MinHeight.
// Give only the track a larger ratio, keeping the real scroll range intact.
public sealed class ScrollViewport : IMultiValueConverter
{
    public object Convert(object[] values, Type type, object parameter, CultureInfo culture)
    {
        if (values is not [double height, double range, double viewport] || height <= 0) return 0d;
        double grip = Math.Min(44, height * .5);
        return Math.Max(viewport, grip * range / (height - grip));
    }

    public object[] ConvertBack(object value, Type[] types, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
