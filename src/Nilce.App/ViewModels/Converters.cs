using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Nilce.Core.Scanning;

namespace Nilce.App.ViewModels;

public sealed class SeverityBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        Severity.Healthy => Application.Current.Resources["Emerald"],
        Severity.Information => Application.Current.Resources["Lotus"],
        Severity.OptimizationAvailable => Application.Current.Resources["Violet"],
        Severity.AttentionRequired => Application.Current.Resources["Amber"],
        Severity.Critical => Application.Current.Resources["Crimson"],
        _ => Application.Current.Resources["Muted"],
    };
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class SeverityTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        Severity.Healthy => "Healthy",
        Severity.Information => "Information",
        Severity.OptimizationAvailable => "Optimization available",
        Severity.AttentionRequired => "Attention required",
        Severity.Critical => "Critical",
        _ => "Unknown or unavailable",
    };
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class BoolToVisibilityInverse : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
