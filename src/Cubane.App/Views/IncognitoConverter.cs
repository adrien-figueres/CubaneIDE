using System.Collections;
using System.Globalization;
using Avalonia.Data.Converters;
using Cubane.App.Services;

namespace Cubane.App.Views;

/// <summary>
/// Masque les noms affichés en mode incognito. Valeurs de la liaison multiple :
/// 0 = texte affiché ; 1 = <see cref="IncognitoMode.IsEnabled"/> ; 2… (facultatives) = noms à masquer dans le texte
/// (chaînes ou listes de chaînes). Sans nom fourni, tout le texte est un nom et il est remplacé en entier.
/// Avec <c>ConverterParameter="path"</c>, le texte est un chemin dont chaque élément est masqué.
/// </summary>
public sealed class IncognitoConverter : IMultiValueConverter
{
    public static readonly IncognitoConverter Instance = new();

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = values.Count > 0 ? values[0] as string : null;
        var enabled = values.Count > 1 && values[1] is true;
        if (!enabled || string.IsNullOrEmpty(text))
            return text ?? string.Empty;
        var masker = IncognitoMode.Current.Masker;
        if (parameter is "path")
            return masker.MaskPath(text);
        if (values.Count <= 2)
            return masker.Mask(text);
        var names = new List<string?>();
        for (var i = 2; i < values.Count; i++)
        {
            switch (values[i])
            {
                case string s: names.Add(s); break;
                case IEnumerable list: names.AddRange(list.OfType<string>()); break;
            }
        }
        return masker.MaskWithin(text, names);
    }
}
