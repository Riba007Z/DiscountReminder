using System.Globalization;
using System.Windows.Data;

namespace DiscountReminder.App.Converters;

public sealed class CentsToEurConverter : IValueConverter
{
    private static readonly CultureInfo GermanCulture = CultureInfo.GetCultureInfo("de-DE");

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is int cents)
        {
            return (cents / 100.0m).ToString("C2", GermanCulture);
        }

        return "—";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
