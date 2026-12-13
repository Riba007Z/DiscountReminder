using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace DiscountReminder.App.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value switch
        {
            bool b => b,
            int n => n > 0,
            string s => !string.IsNullOrWhiteSpace(s),
            not null => true,
            _ => false
        };

        if (parameter is string p && string.Equals(p, "Invert", StringComparison.OrdinalIgnoreCase))
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
