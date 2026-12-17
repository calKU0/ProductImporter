using System.Windows;

namespace ProductImporter.App.Controls;

/// <summary>
/// Allows binding DataGrid column properties (e.g. headers) to the page DataContext -
/// columns are not part of the visual tree, so they do not inherit DataContext.
/// </summary>
public sealed class BindingProxy : Freezable
{
    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(nameof(Data), typeof(object), typeof(BindingProxy));

    public object? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    protected override Freezable CreateInstanceCore() => new BindingProxy();
}
