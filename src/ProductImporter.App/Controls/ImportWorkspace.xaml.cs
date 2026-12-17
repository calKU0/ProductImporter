using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace ProductImporter.App.Controls;

/// <summary>
/// Shared layout of the import pages: toolbar, grid with column mapping, progress and summary.
/// A page adds its own options (<see cref="Options"/>), messages (<see cref="InfoContent"/>)
/// and columns at the end of the grid (<see cref="TrailingColumns"/>).
/// </summary>
public partial class ImportWorkspace : UserControl
{
    public static readonly DependencyProperty OptionsProperty =
        DependencyProperty.Register(nameof(Options), typeof(object), typeof(ImportWorkspace));

    public static readonly DependencyProperty InfoContentProperty =
        DependencyProperty.Register(nameof(InfoContent), typeof(object), typeof(ImportWorkspace));

    private bool _trailingAdded;

    public ImportWorkspace()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// <summary>Extra controls on the toolbar.</summary>
    public object? Options
    {
        get => GetValue(OptionsProperty);
        set => SetValue(OptionsProperty, value);
    }

    /// <summary>Extra messages below the toolbar.</summary>
    public object? InfoContent
    {
        get => GetValue(InfoContentProperty);
        set => SetValue(InfoContentProperty, value);
    }

    /// <summary>Columns displayed after the file columns (e.g. group, eShop).</summary>
    public ObservableCollection<DataGridColumn> TrailingColumns { get; } = [];

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_trailingAdded)
        {
            return;
        }

        _trailingAdded = true;
        foreach (DataGridColumn column in TrailingColumns)
        {
            ItemsGrid.Columns.Add(column);
        }
    }
}
