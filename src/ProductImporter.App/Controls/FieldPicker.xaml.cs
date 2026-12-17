using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using ProductImporter.Core.Import;

namespace ProductImporter.App.Controls;

/// <summary>
/// Field picker with search (filters while typing, ignoring diacritics and letter case).
/// Replaces ComboBox: long lists (e.g. hundreds of attributes) can be narrowed quickly, and the list has a visible scrollbar.
/// </summary>
public partial class FieldPicker : UserControl
{
    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(IEnumerable), typeof(FieldPicker));

    public static readonly DependencyProperty SelectedItemProperty = DependencyProperty.Register(
        nameof(SelectedItem),
        typeof(ImportField),
        typeof(FieldPicker),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedItemChanged));

    private ListCollectionView? _view;
    private long _closedAt;

    public FieldPicker()
    {
        InitializeComponent();
    }

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public ImportField? SelectedItem
    {
        get => (ImportField?)GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    private static void OnSelectedItemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var picker = (FieldPicker)d;
        var field = e.NewValue as ImportField;
        picker.SelectedText.Text = field?.DisplayName ?? string.Empty;
        picker.SelectedText.Opacity = field is null || field.IsNone ? 0.6 : 1.0;
        picker.Toggle.ToolTip = field?.DisplayName;
    }

    private void OnToggleClick(object sender, RoutedEventArgs e)
    {
        // clicking the button while the list is open closes it first (StaysOpen=False) - don't reopen it
        if (Environment.TickCount64 - _closedAt < 300)
        {
            Toggle.IsChecked = false;
            return;
        }

        Open(string.Empty);
    }

    private void OnTogglePreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        // typing while the list is closed opens it and filters right away
        e.Handled = true;
        Open(e.Text);
    }

    private void Open(string initialFilter)
    {
        if (ItemsSource is not IList list)
        {
            return;
        }

        _view = new ListCollectionView(list) { Filter = Matches };
        List.ItemsSource = _view;
        SearchBox.Text = initialFilter;
        SearchBox.CaretIndex = initialFilter.Length;
        DropDown.IsOpen = true;
        Toggle.IsChecked = true;
    }

    private void OnDropDownOpened(object? sender, EventArgs e)
    {
        Refilter();
        if (string.IsNullOrEmpty(SearchBox.Text) && SelectedItem is not null)
        {
            List.SelectedItem = SelectedItem;
            List.ScrollIntoView(SelectedItem);
        }

        // focus after the popup is rendered
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => SearchBox.Focus());
    }

    private void OnDropDownClosed(object? sender, EventArgs e)
    {
        _closedAt = Environment.TickCount64;
        Toggle.IsChecked = false;
        List.ItemsSource = null;
        _view?.DetachFromSourceCollection();
        _view = null;
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e) => Refilter();

    private void Refilter()
    {
        if (_view is null)
        {
            return;
        }

        _view.Refresh();
        NoResults.Visibility = _view.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        if (!_view.IsEmpty && !string.IsNullOrEmpty(SearchBox.Text))
        {
            List.SelectedIndex = 0;
            List.ScrollIntoView(List.SelectedItem);
        }
    }

    private bool Matches(object item)
    {
        string filter = SearchBox.Text.Trim();
        if (filter.Length == 0 || item is not ImportField field)
        {
            return true;
        }

        // every filter word must occur in the name (case and diacritics are ignored: "objetosc" = "Objętość")
        string name = Fold(field.DisplayName);
        return Fold(filter).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => name.Contains(word, StringComparison.Ordinal));
    }

    /// <summary>Lowercase without diacritics (ł -> l is not decomposable, so it is handled separately).</summary>
    internal static string Fold(string text)
    {
        string decomposed = text.ToLowerInvariant().Replace('ł', 'l').Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    private void OnSearchPreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                Move(1);
                e.Handled = true;
                break;
            case Key.Up:
                Move(-1);
                e.Handled = true;
                break;
            case Key.PageDown:
                Move(10);
                e.Handled = true;
                break;
            case Key.PageUp:
                Move(-10);
                e.Handled = true;
                break;
            case Key.Enter:
                Commit(List.SelectedItem as ImportField);
                e.Handled = true;
                break;
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
        }
    }

    private void Move(int delta)
    {
        if (List.Items.Count == 0)
        {
            return;
        }

        List.SelectedIndex = Math.Clamp(List.SelectedIndex + delta, 0, List.Items.Count - 1);
        List.ScrollIntoView(List.SelectedItem);
    }

    private void OnListMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is ListBoxItem item)
        {
            Commit(item.Content as ImportField);
        }
    }

    private void Commit(ImportField? field)
    {
        if (field is not null)
        {
            SelectedItem = field;
        }

        Close();
    }

    private void Close()
    {
        DropDown.IsOpen = false;
        Toggle.Focus();
    }
}
