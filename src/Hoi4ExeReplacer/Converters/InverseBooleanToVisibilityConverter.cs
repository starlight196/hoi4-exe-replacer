using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Hoi4ExeReplacer.Converters;

/// <summary>
/// true → Collapsed，false → Visible。
/// </summary>
public sealed class InverseBooleanToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is Visibility.Collapsed;
}
