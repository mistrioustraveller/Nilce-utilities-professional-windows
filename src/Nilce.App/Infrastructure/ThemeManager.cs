using System.Windows;
using System.Windows.Media;
using Nilce.App.Controls;

namespace Nilce.App.Infrastructure;

/// <summary>Switches between the dark and light palettes at run time (all brushes are DynamicResource).</summary>
public static class ThemeManager
{
    public static bool IsLight { get; private set; }

    public static void Apply(bool light)
    {
        var merged = Application.Current.Resources.MergedDictionaries;
        merged[0] = new ResourceDictionary { Source = new Uri(light ? "/Themes/Light.xaml" : "/Themes/Dark.xaml", UriKind.Relative) };
        IsLight = light;
        foreach (Window w in Application.Current.Windows) RefreshGauges(w);
    }

    private static void RefreshGauges(DependencyObject o)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if (c is CircularGauge g) g.Refresh();
            RefreshGauges(c);
        }
    }
}
