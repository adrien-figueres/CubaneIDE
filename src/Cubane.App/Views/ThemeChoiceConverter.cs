using System.Globalization;
using Avalonia.Data.Converters;
using Cubane.Core.Appearance;

namespace Cubane.App.Views;

/// <summary>Coche l'entrée de menu du thème choisi : vrai si la préférence (normalisée) vaut le paramètre.</summary>
public sealed class ThemeChoiceConverter : IValueConverter
{
    public static ThemeChoiceConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        ThemeCatalog.Normalize(value as string) == ThemeCatalog.Normalize(parameter as string);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
