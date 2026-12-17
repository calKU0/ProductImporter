using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ProductImporter.Core.Import;
using ProductImporter.Core.Spreadsheet;

namespace ProductImporter.App.ViewModels.Import;

/// <summary>Cell states of a row - indexed by column number, bound in XAML as CellStates[i].</summary>
public sealed class CellStateMap : INotifyPropertyChanged
{
    private Dictionary<int, CellStatus> _states = [];

    public event PropertyChangedEventHandler? PropertyChanged;

    public CellStatus this[int column] => _states.TryGetValue(column, out CellStatus status) ? status : CellStatus.None;

    public void Set(IReadOnlyDictionary<int, CellStatus> states)
    {
        if (states.Count == 0 && _states.Count == 0)
        {
            return;
        }

        _states = new Dictionary<int, CellStatus>(states);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
    }
}

/// <summary>Row flags (checkboxes next to columns) - bound in XAML as Flags[key].</summary>
public sealed class RowFlags : INotifyPropertyChanged
{
    private readonly Dictionary<string, bool> _values = new(StringComparer.Ordinal);

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool this[string key]
    {
        get => _values.TryGetValue(key, out bool value) && value;
        set
        {
            if (_values.TryGetValue(key, out bool current) && current == value)
            {
                return;
            }

            _values[key] = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        }
    }

    /// <summary>Sets the initial value if the flag does not exist yet.</summary>
    public void EnsureDefault(string key, bool value)
    {
        if (_values.TryAdd(key, value))
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        }
    }

    public IReadOnlyDictionary<string, bool> Snapshot() => new Dictionary<string, bool>(_values, StringComparer.Ordinal);
}

/// <summary>Row in the import grid.</summary>
public partial class ImportRowViewModel : ObservableObject
{
    public ImportRowViewModel(int index, SheetRow source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Index = index;
        RowNumber = source.SourceRowNumber;
        Cells = source.Cells;
    }

    /// <summary>Position in the row list.</summary>
    public int Index { get; }

    /// <summary>Row number in the Excel file.</summary>
    public int RowNumber { get; }

    /// <summary>Cell values (editable in the grid).</summary>
    public string[] Cells { get; }

    public CellStateMap CellStates { get; } = new();

    public RowFlags Flags { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusLabel), nameof(MessageText))]
    public partial RowStatus Status { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MessageText))]
    public partial string Message { get; set; } = string.Empty;

    /// <summary>Result at the start of the message (e.g. "OK", "Error").</summary>
    public string StatusLabel => ImportViewModelBase.StatusName(Status);

    /// <summary>Message text following the result.</summary>
    public string MessageText => Message.Length == 0 ? string.Empty : (StatusLabel.Length == 0 ? Message : " – " + Message);

    public bool HasProblem => Status is RowStatus.Error or RowStatus.Warning;

    public void Apply(RowOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        Status = outcome.Status;
        Message = outcome.Message;
        CellStates.Set(outcome.Cells);
        OnPropertyChanged(nameof(HasProblem));
    }

    public void Reset()
    {
        Status = RowStatus.None;
        Message = string.Empty;
        CellStates.Set(new Dictionary<int, CellStatus>());
        OnPropertyChanged(nameof(HasProblem));
    }

    /// <summary>Copy of the data for the import service (the service does not operate on UI objects).</summary>
    public virtual ImportRow ToImportRow() => new(Index, RowNumber, (string[])Cells.Clone()) { Flags = Flags.Snapshot() };
}
