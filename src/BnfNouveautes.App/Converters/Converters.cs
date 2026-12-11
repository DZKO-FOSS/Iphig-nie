// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BnfNouveautes.App.Converters;

/// <summary>Chaîne URL → image téléchargée en arrière-plan (null si vide ou invalide).</summary>
public sealed class UrlVersImageConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string url || string.IsNullOrWhiteSpace(url)) return null;
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.UriSource = new Uri(url);
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.DecodePixelWidth = 220;
            img.EndInit();
            return img;
        }
        catch
        {
            return null;
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Masque l'élément si la valeur est nulle, vide ou une liste vide.</summary>
public sealed class VideVersCacheConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool vide = value switch
        {
            null => true,
            string s => string.IsNullOrWhiteSpace(s),
            ICollection c => c.Count == 0,
            bool b => !b,
            _ => false,
        };
        return vide ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Nombre strictement positif → visible, sinon masqué.</summary>
public sealed class PositifVersVisibleConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int n && n > 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Couleur "#RRGGBB" → pinceau (gris si illisible).</summary>
public sealed class CouleurVersPinceauConverter : IValueConverter
{
    private static readonly Dictionary<string, SolidColorBrush> Cache = new();

    public static Color Couleur(string? hex)
    {
        try { return hex is { Length: > 0 } ? (Color)ColorConverter.ConvertFromString(hex) : Colors.Gray; }
        catch (FormatException) { return Colors.Gray; }
    }

    /// <summary>Paramètre "texte" : teinte assombrie (luminosité ≤ 35 % environ) pour rester lisible en texte sur fond clair.</summary>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var hex = value as string ?? "";
        bool texte = parameter as string == "texte";
        var cle = texte ? hex + "|texte" : hex;
        if (!Cache.TryGetValue(cle, out var pinceau))
        {
            var c = Couleur(hex);
            if (texte) c = Color.FromRgb((byte)(c.R * 0.78), (byte)(c.G * 0.78), (byte)(c.B * 0.78));
            pinceau = new SolidColorBrush(c);
            pinceau.Freeze();
            Cache[cle] = pinceau;
        }
        return pinceau;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Liste de chaînes → une ligne par élément.</summary>
public sealed class ListeVersTexteConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is IEnumerable<string> l ? string.Join(parameter as string ?? "\n", l) : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
