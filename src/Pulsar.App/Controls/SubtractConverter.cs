using System.Globalization;
using System.Windows.Data;

namespace Pulsar.App.Controls;

/// <summary>Largeur disponible moins une marge fixe (paramètre), jamais négative : sert à caler les boutons de la barre latérale sur sa largeur réelle.</summary>
public sealed class SubtractConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var width = value is double d && !double.IsNaN(d) ? d : 0;
        var margin = parameter is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var m) ? m : 0;
        return Math.Max(0, width - margin);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
