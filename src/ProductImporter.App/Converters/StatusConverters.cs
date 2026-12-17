using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using ProductImporter.Core.Import;
using Wpf.Ui.Controls;

namespace ProductImporter.App.Converters;

/// <summary>Status colors - semi-transparent, readable in both light and dark themes.</summary>
internal static class StatusPalette
{
    public static readonly SolidColorBrush Ok = Freeze(Color.FromArgb(0x30, 0x22, 0xC5, 0x5E));
    public static readonly SolidColorBrush Warning = Freeze(Color.FromArgb(0x3A, 0xF5, 0x9E, 0x0B));
    public static readonly SolidColorBrush Error = Freeze(Color.FromArgb(0x3A, 0xEF, 0x44, 0x44));
    public static readonly SolidColorBrush Skipped = Freeze(Color.FromArgb(0x26, 0x80, 0x80, 0x80));

    public static readonly SolidColorBrush OkStrong = Freeze(Color.FromArgb(0x66, 0x22, 0xC5, 0x5E));
    public static readonly SolidColorBrush WarningStrong = Freeze(Color.FromArgb(0x70, 0xF5, 0x9E, 0x0B));
    public static readonly SolidColorBrush ErrorStrong = Freeze(Color.FromArgb(0x70, 0xEF, 0x44, 0x44));
    public static readonly SolidColorBrush SkippedStrong = Freeze(Color.FromArgb(0x40, 0x80, 0x80, 0x80));

    public static readonly SolidColorBrush OkIcon = Freeze(Color.FromRgb(0x16, 0xA3, 0x4A));
    public static readonly SolidColorBrush WarningIcon = Freeze(Color.FromRgb(0xD9, 0x77, 0x06));
    public static readonly SolidColorBrush ErrorIcon = Freeze(Color.FromRgb(0xDC, 0x26, 0x26));
    public static readonly SolidColorBrush SkippedIcon = Freeze(Color.FromRgb(0x8A, 0x8A, 0x8A));

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>Row status -> row background.</summary>
public sealed class RowStatusToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        RowStatus.Ok => StatusPalette.Ok,
        RowStatus.Warning => StatusPalette.Warning,
        RowStatus.Error => StatusPalette.Error,
        RowStatus.Skipped => StatusPalette.Skipped,
        _ => Brushes.Transparent,
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Cell status -> cell background (stronger than the row background).</summary>
public sealed class CellStatusToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        CellStatus.Ok => StatusPalette.OkStrong,
        CellStatus.Warning => StatusPalette.WarningStrong,
        CellStatus.Error => StatusPalette.ErrorStrong,
        CellStatus.Skipped => StatusPalette.SkippedStrong,
        _ => Brushes.Transparent,
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Row status -> icon.</summary>
public sealed class RowStatusToSymbolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        RowStatus.Ok => SymbolRegular.CheckmarkCircle20,
        RowStatus.Warning => SymbolRegular.Warning20,
        RowStatus.Error => SymbolRegular.ErrorCircle20,
        RowStatus.Skipped => SymbolRegular.SubtractCircle20,
        _ => SymbolRegular.Empty,
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Row status -> icon color.</summary>
public sealed class RowStatusToForegroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        RowStatus.Ok => StatusPalette.OkIcon,
        RowStatus.Warning => StatusPalette.WarningIcon,
        RowStatus.Error => StatusPalette.ErrorIcon,
        RowStatus.Skipped => StatusPalette.SkippedIcon,
        _ => Brushes.Transparent,
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Non-empty text -> true.</summary>
public sealed class NonEmptyToBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is string s && s.Length > 0;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Non-empty text -> Visible.</summary>
public sealed class NonEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string s && s.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
