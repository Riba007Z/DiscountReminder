using System.Globalization;
using System.Windows.Data;
using DiscountReminder.App.ViewModels;

namespace DiscountReminder.App.Converters;

public sealed class MultiSelectCheckConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length >= 2 && values[0] is long itemId && values[1] is MainFlyoutViewModel vm)
        {
            return vm.IsItemMultiSelected(itemId);
        }

        return false;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
