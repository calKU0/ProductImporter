using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ProductImporter.Core.Import;

namespace ProductImporter.App.ViewModels.Import;

/// <summary>Checkbox column next to a mapped column (e.g. B2B / API next to a photo).</summary>
public partial class FlagColumnViewModel : ObservableObject
{
    private readonly Action<string, bool> _setAll;

    public FlagColumnViewModel(string rowKey, FieldFlag flag, Action<string, bool> setAll)
    {
        ArgumentNullException.ThrowIfNull(flag);
        RowKey = rowKey;
        Label = flag.Label;
        ToolTip = (flag.ToolTip ?? flag.Label) + " - check / uncheck all rows";
        _setAll = setAll;
        _isAllChecked = flag.DefaultValue;
    }

    /// <summary>Klucz w <see cref="RowFlags"/>.</summary>
    public string RowKey { get; }

    public string Label { get; }

    public string ToolTip { get; }

    private bool _isAllChecked;

    /// <summary>Header checkbox - sets all rows.</summary>
    public bool IsAllChecked
    {
        get => _isAllChecked;
        set
        {
            if (SetProperty(ref _isAllChecked, value))
            {
                _setAll(RowKey, value);
            }
        }
    }
}

/// <summary>Sheet column and the field assigned to it (chosen in the grid header).</summary>
public partial class ColumnMappingViewModel : ObservableObject
{
    private readonly Action<ColumnMappingViewModel> _onSelectionChanged;
    private bool _suppressNotification;

    public ColumnMappingViewModel(int index, string sourceHeader, Action<ColumnMappingViewModel> onSelectionChanged)
    {
        Index = index;
        SourceHeader = string.IsNullOrWhiteSpace(sourceHeader) ? $"Column {index + 1}" : sourceHeader;
        _onSelectionChanged = onSelectionChanged;
        AvailableFields.Add(ImportField.None);
    }

    /// <summary>Column index in the sheet (0-based).</summary>
    public int Index { get; }

    /// <summary>Header from the first row of the file.</summary>
    public string SourceHeader { get; }

    /// <summary>Checkbox columns shown next to this column (depend on the selected field).</summary>
    public ObservableCollection<FlagColumnViewModel> FlagColumns { get; } = [];

    /// <summary>Fields that can be selected in this column (excluding fields used in other columns).</summary>
    public ObservableCollection<ImportField> AvailableFields { get; } = [];

    [ObservableProperty]
    public partial ImportField SelectedField { get; set; } = ImportField.None;

    public bool IsMapped => !SelectedField.IsNone;

    /// <summary>Sets the field without triggering a recalculation (bulk changes: template, cascade).</summary>
    public void SetSilently(ImportField field)
    {
        _suppressNotification = true;
        try
        {
            if (!AvailableFields.Contains(field))
            {
                AvailableFields.Add(field);
            }

            SelectedField = field;
        }
        finally
        {
            _suppressNotification = false;
        }
    }

    /// <summary>
    /// Synchronizes the list of available fields with the target without replacing the collection
    /// (replacing it would reset SelectedItem in the ComboBox).
    /// </summary>
    public void SyncAvailable(IReadOnlyList<ImportField> target)
    {
        ArgumentNullException.ThrowIfNull(target);
        for (int i = 0; i < target.Count; i++)
        {
            ImportField field = target[i];
            if (i < AvailableFields.Count && ReferenceEquals(AvailableFields[i], field))
            {
                continue;
            }

            int existing = IndexOf(field, i + 1);
            if (existing >= 0)
            {
                AvailableFields.Move(existing, i);
            }
            else
            {
                AvailableFields.Insert(i, field);
            }
        }

        for (int i = AvailableFields.Count - 1; i >= target.Count; i--)
        {
            if (!ReferenceEquals(AvailableFields[i], SelectedField))
            {
                AvailableFields.RemoveAt(i);
            }
        }
    }

    partial void OnSelectedFieldChanged(ImportField value)
    {
        OnPropertyChanged(nameof(IsMapped));
        if (!_suppressNotification)
        {
            _onSelectionChanged(this);
        }
    }

    private int IndexOf(ImportField field, int start)
    {
        for (int i = start; i < AvailableFields.Count; i++)
        {
            if (ReferenceEquals(AvailableFields[i], field))
            {
                return i;
            }
        }

        return -1;
    }
}
