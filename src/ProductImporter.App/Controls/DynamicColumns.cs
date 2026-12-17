using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using ProductImporter.App.Converters;
using ProductImporter.App.ViewModels.Import;

namespace ProductImporter.App.Controls;

/// <summary>
/// Generates DataGrid columns from a collection of <see cref="ColumnMappingViewModel"/> (the column count depends on the file).
/// Each column header holds a field picker ("MappingHeaderTemplate" template), the cell background depends on the cell
/// status (CellStates[i]), and checkbox columns of the selected field follow the column (e.g. B2B / API for a photo).
/// </summary>
public static class DynamicColumns
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.RegisterAttached(
        "Source", typeof(IEnumerable), typeof(DynamicColumns), new PropertyMetadata(null, OnSourceChanged));

    /// <summary>Position at which columns are inserted (after the fixed columns).</summary>
    public static readonly DependencyProperty InsertIndexProperty = DependencyProperty.RegisterAttached(
        "InsertIndex", typeof(int), typeof(DynamicColumns), new PropertyMetadata(0));

    private static readonly DependencyProperty IsGeneratedProperty = DependencyProperty.RegisterAttached(
        "IsGenerated", typeof(bool), typeof(DynamicColumns), new PropertyMetadata(false));

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(GridState), typeof(DynamicColumns));

    private static readonly CellStatusToBrushConverter CellBrushConverter = new();

    public static IEnumerable? GetSource(DependencyObject element) => (IEnumerable?)element.GetValue(SourceProperty);

    public static void SetSource(DependencyObject element, IEnumerable? value) => element.SetValue(SourceProperty, value);

    public static int GetInsertIndex(DependencyObject element) => (int)element.GetValue(InsertIndexProperty);

    public static void SetInsertIndex(DependencyObject element, int value) => element.SetValue(InsertIndexProperty, value);

    private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid)
        {
            return;
        }

        var state = (GridState?)grid.GetValue(StateProperty);
        if (state is null)
        {
            state = new GridState(grid);
            grid.SetValue(StateProperty, state);
        }

        state.Attach(e.NewValue as IEnumerable);
    }

    /// <summary>Change subscriptions for one grid; columns are rebuilt once after a series of changes.</summary>
    private sealed class GridState
    {
        private readonly DataGrid _grid;
        private readonly List<INotifyCollectionChanged> _watched = [];
        private bool _scheduled;

        public GridState(DataGrid grid)
        {
            _grid = grid;
        }

        public void Attach(IEnumerable? source)
        {
            Unwatch();
            if (source is INotifyCollectionChanged collection)
            {
                Watch(collection);
            }

            Schedule();
        }

        private void Watch(INotifyCollectionChanged collection)
        {
            collection.CollectionChanged += OnChanged;
            _watched.Add(collection);
        }

        private void Unwatch()
        {
            foreach (INotifyCollectionChanged collection in _watched)
            {
                collection.CollectionChanged -= OnChanged;
            }

            _watched.Clear();
        }

        private void OnChanged(object? sender, NotifyCollectionChangedEventArgs e) => Schedule();

        private void Schedule()
        {
            if (_scheduled)
            {
                return;
            }

            // loading a file / changing a field is a series of changes - rebuild once, after they finish
            _scheduled = true;
            _grid.Dispatcher.BeginInvoke(() =>
            {
                _scheduled = false;
                Rebuild();
            });
        }

        private void Rebuild()
        {
            foreach (DataGridColumn generated in _grid.Columns.Where(c => (bool)c.GetValue(IsGeneratedProperty)).ToList())
            {
                _grid.Columns.Remove(generated);
            }

            // re-subscribe: column collection + checkbox columns of each column
            IEnumerable? source = GetSource(_grid);
            Unwatch();
            if (source is INotifyCollectionChanged sourceCollection)
            {
                Watch(sourceCollection);
            }

            if (source is null)
            {
                return;
            }

            var headerTemplate = (DataTemplate)_grid.FindResource("MappingHeaderTemplate");
            var elementStyle = _grid.TryFindResource("GridCellTextStyle") as Style;
            var baseCellStyle = _grid.TryFindResource(typeof(DataGridCell)) as Style;

            int position = Math.Min(GetInsertIndex(_grid), _grid.Columns.Count);
            foreach (ColumnMappingViewModel mapping in source.OfType<ColumnMappingViewModel>())
            {
                Watch(mapping.FlagColumns);
                _grid.Columns.Insert(position++, CreateValueColumn(mapping, headerTemplate, elementStyle, baseCellStyle));
                foreach (FlagColumnViewModel flag in mapping.FlagColumns)
                {
                    _grid.Columns.Insert(position++, CreateFlagColumn(flag));
                }
            }
        }

        private static DataGridTextColumn CreateValueColumn(ColumnMappingViewModel mapping, DataTemplate headerTemplate, Style? elementStyle, Style? baseCellStyle)
        {
            var cellStyle = new Style(typeof(DataGridCell), baseCellStyle);
            cellStyle.Setters.Add(new Setter(Control.BackgroundProperty, new Binding($"CellStates[{mapping.Index}]") { Converter = CellBrushConverter }));
            cellStyle.Seal();

            var column = new DataGridTextColumn
            {
                Header = mapping,
                HeaderTemplate = headerTemplate,
                Binding = new Binding($"Cells[{mapping.Index}]") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
                Width = new DataGridLength(220),
                MinWidth = 120,
                CanUserSort = false,
                CanUserReorder = false,
                CellStyle = cellStyle,
            };

            if (elementStyle is not null)
            {
                column.ElementStyle = elementStyle;
            }

            column.SetValue(IsGeneratedProperty, true);
            return column;
        }

        private static DataGridTemplateColumn CreateFlagColumn(FlagColumnViewModel flag)
        {
            var header = new CheckBox
            {
                Content = flag.Label,
                ToolTip = flag.ToolTip,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            };
            header.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(FlagColumnViewModel.IsAllChecked)) { Source = flag, Mode = BindingMode.TwoWay });

            var checkBox = new FrameworkElementFactory(typeof(CheckBox));
            checkBox.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            checkBox.SetValue(FrameworkElement.MinWidthProperty, 0.0);
            checkBox.SetBinding(
                System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
                new Binding($"Flags[{flag.RowKey}]") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });

            var column = new DataGridTemplateColumn
            {
                Header = header,
                CellTemplate = new DataTemplate { VisualTree = checkBox },
                // fixed width - "Auto" columns changed width while scrolling (layout recalculated in a loop)
                Width = new DataGridLength(Math.Max(80, 46 + (flag.Label.Length * 8))),
                MinWidth = 60,
                CanUserSort = false,
                CanUserReorder = false,
            };

            column.SetValue(IsGeneratedProperty, true);
            return column;
        }
    }
}
