using System.Globalization;
using System.Windows.Data;

namespace PageSmith.App.Converters;

public sealed class ScaleFontSizeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not double scale)
        {
            return 14.0;
        }

        var baseSize = parameter is string text &&
                       double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 14.0;
        return baseSize * scale;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
