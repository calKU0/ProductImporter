namespace ProductImporter.Core.Import;

public enum RowStatus
{
    /// <summary>Not checked yet.</summary>
    None = 0,

    /// <summary>Valid / imported.</summary>
    Ok = 1,

    /// <summary>Skipped (e.g. no changes, empty value, record already exists).</summary>
    Skipped = 2,

    /// <summary>Partially imported / needs attention.</summary>
    Warning = 3,

    /// <summary>Error - the row will not be (was not) imported.</summary>
    Error = 4,
}

/// <summary>State of a single cell (e.g. an attribute) - used for coloring in the grid.</summary>
public enum CellStatus
{
    None = 0,
    Ok = 1,
    Skipped = 2,
    Warning = 3,
    Error = 4,
}

/// <summary>Result of checking or importing a row.</summary>
public sealed class RowOutcome
{
    private readonly List<string> _messages = [];
    private readonly Dictionary<int, CellStatus> _cells = [];

    public RowOutcome(int rowIndex)
    {
        RowIndex = rowIndex;
    }

    /// <summary>Row index in the supplied row list.</summary>
    public int RowIndex { get; }

    public RowStatus Status { get; private set; } = RowStatus.Ok;

    public IReadOnlyList<string> Messages => _messages;

    /// <summary>Status of individual cells (sheet column index).</summary>
    public IReadOnlyDictionary<int, CellStatus> Cells => _cells;

    public string Message => string.Join("; ", _messages);

    public bool HasErrors => Status == RowStatus.Error;

    public RowOutcome Error(string message) => Add(RowStatus.Error, message);

    public RowOutcome Warning(string message) => Add(RowStatus.Warning, message);

    /// <summary>Marks the row as skipped (unless it already has a worse status).</summary>
    public RowOutcome Skip(string message) => Add(RowStatus.Skipped, message);

    public RowOutcome Info(string message)
    {
        _messages.Add(message);
        return this;
    }

    public void SetCell(int column, CellStatus status)
    {
        if (!_cells.TryGetValue(column, out CellStatus current) || status > current)
        {
            _cells[column] = status;
        }
    }

    /// <summary>Copies messages and statuses from another outcome (e.g. validation warnings into the import result).</summary>
    public void Merge(RowOutcome other)
    {
        ArgumentNullException.ThrowIfNull(other);
        foreach (string message in other._messages)
        {
            if (!_messages.Contains(message))
            {
                _messages.Add(message);
            }
        }

        Raise(other.Status);
        foreach (KeyValuePair<int, CellStatus> cell in other._cells)
        {
            SetCell(cell.Key, cell.Value);
        }
    }

    private RowOutcome Add(RowStatus status, string message)
    {
        _messages.Add(message);
        Raise(status);
        return this;
    }

    private void Raise(RowStatus status)
    {
        if (status > Status)
        {
            Status = status;
        }
    }
}

/// <summary>Summary of an operation.</summary>
public sealed record ImportSummary(int Total, int Ok, int Warnings, int Errors, int Skipped, bool Cancelled)
{
    public static ImportSummary From(IEnumerable<RowOutcome> outcomes, int total, bool cancelled)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        int ok = 0, warnings = 0, errors = 0, skipped = 0;
        foreach (RowOutcome o in outcomes)
        {
            switch (o.Status)
            {
                case RowStatus.Ok: ok++; break;
                case RowStatus.Warning: warnings++; break;
                case RowStatus.Error: errors++; break;
                case RowStatus.Skipped: skipped++; break;
            }
        }

        return new ImportSummary(total, ok, warnings, errors, skipped, cancelled);
    }

    public override string ToString()
    {
        string text = $"OK: {Ok}, warnings: {Warnings}, errors: {Errors}, skipped: {Skipped} (of {Total})";
        return Cancelled ? "Cancelled. " + text : text;
    }
}
