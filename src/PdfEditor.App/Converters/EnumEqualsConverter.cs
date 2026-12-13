using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace PdfEditor.App.Converters;

/// <summary>Binds a radio button to an enum value: true when the value equals the parameter (the enum member name).</summary>
public sealed class EnumEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not null && parameter is string name && string.Equals(value.ToString(), name, StringComparison.Ordinal);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true && parameter is string name ? Enum.Parse(targetType, name) : DependencyProperty.UnsetValue;
}
