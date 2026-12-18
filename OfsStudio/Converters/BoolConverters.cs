using Microsoft.UI.Xaml.Data;

namespace OfsStudio.Converters;

/// <summary>bool → Visibility for {Binding} (x:Bind converts implicitly).</summary>
public sealed partial class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var b = value switch
        {
            bool v => v,
            null => false,
            string s => s.Length > 0,
            int i => i != 0,
            _ => true,
        };
        return b ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        value is Visibility v && (v == Visibility.Visible) ^ Invert;
}

/// <summary>Picks one of two values from a bool.</summary>
public sealed partial class BoolToObjectConverter : IValueConverter
{
    public object? TrueValue { get; set; }

    public object? FalseValue { get; set; }

    public object? Convert(object value, Type targetType, object parameter, string language) => value is true ? TrueValue : FalseValue;

    public object ConvertBack(object value, Type targetType, object parameter, string language) => Equals(value, TrueValue);
}
