using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace SpokaPrint.App;

/// <summary>true → Collapsed, false → Visible.</summary>
public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is Visibility.Collapsed;
}

/// <summary>Page affichée : visible si l'index sélectionné vaut le paramètre.</summary>
public sealed class IndexToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int index && int.TryParse(parameter?.ToString(), out var page) && index == page ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Texte vide (ou collection vide) → Visible : messages « rien à afficher » et textes d'aide superposés.</summary>
public sealed class EmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var empty = value switch
        {
            null => true,
            string s => s.Length == 0,
            int n => n == 0,
            _ => false,
        };
        var invert = parameter is "invert";
        return empty ^ invert ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>
/// Navigation en plusieurs listes : page sélectionnée ↔ index dans une liste. Paramètre « décalage:nombre »
/// (« 2:2 » : pages 2 et 3) ; -1 quand la page affichée est dans une autre liste.
/// </summary>
public sealed class OffsetIndexConverter : IValueConverter
{
    private static (int Offset, int Count) Parse(object parameter)
    {
        var parts = (parameter?.ToString() ?? "0:1").Split(':');
        return (int.Parse(parts[0], CultureInfo.InvariantCulture), parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 1);
    }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var (offset, count) = Parse(parameter);
        return value is int page && page >= offset && page < offset + count ? page - offset : -1;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int index && index >= 0 ? index + Parse(parameter).Offset : Binding.DoNothing;
}

/// <summary>Couleur « #RRGGBB » → pinceau (pastilles de toner) ; « text » : couleur du texte du thème ; sans couleur : accent.</summary>
public sealed class ColorStringToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is "text") return Application.Current.TryFindResource("TextFillColorPrimaryBrush") as Brush ?? SystemColors.WindowTextBrush;
        if (value is string s && ColorConverter.ConvertFromString(s) is Color c) return new SolidColorBrush(c);
        return Application.Current.TryFindResource("AccentFillColorDefaultBrush") as Brush ?? SystemColors.HighlightBrush;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Niveau de consommable → couleur (critique ≤ 10 %, attention ≤ 25 %, sinon couleur d'accent).</summary>
public sealed class PercentToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value is int p ? p <= 10 ? "SystemFillColorCriticalBrush" : p <= 25 ? "SystemFillColorCautionBrush" : "AccentFillColorDefaultBrush" : "AccentFillColorDefaultBrush";
        return Application.Current.TryFindResource(key) as Brush ?? SystemColors.HighlightBrush;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Texte français venu du moteur (libellé) → langue de l'interface.</summary>
public sealed class TranslateConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string s ? SpokaPrint.App.Localization.Loc.T(s) : value;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}