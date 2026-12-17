namespace ProductImporter.Core.Import;

/// <summary>Row passed to the import.</summary>
/// <param name="Index">Row index in the list (identifies the row in the outcome).</param>
/// <param name="RowNumber">Row number in the source file (for messages).</param>
/// <param name="Cells">Cell values.</param>
public record ImportRow(int Index, int RowNumber, string[] Cells)
{
    private static readonly IReadOnlyDictionary<string, bool> NoFlags = new Dictionary<string, bool>();

    /// <summary>Row flags (checkboxes next to columns), key <see cref="FieldFlag.RowKey"/>.</summary>
    public IReadOnlyDictionary<string, bool> Flags { get; init; } = NoFlags;

    public bool Flag(string fieldKey, FieldFlag flag)
    {
        ArgumentNullException.ThrowIfNull(flag);
        return Flags.TryGetValue(FieldFlag.RowKey(fieldKey, flag.Key), out bool value) ? value : flag.DefaultValue;
    }
}

/// <summary>
/// Shared "Check" and "Import" flow for all import types (Template Method pattern):
/// 1) a single bulk fetch of data from the database (instead of per-cell queries),
/// 2) validation of every row,
/// 3) import of rows without errors.
/// </summary>
/// <remarks>
/// <c>report</c> is called after every row - the UI updates the grid and may yield control (window refresh).
/// The methods deliberately do not use ConfigureAwait(false): the import calls the XL API (cdn_api), which must run
/// on the UI thread where the login happened. Continuations return to the UI thread, and SQL awaits do not block the window.
/// </remarks>
public abstract class ImportServiceBase<TRow, TContext>
    where TRow : ImportRow
{
    /// <summary>Fields available for mapping (after <see cref="InitializeAsync"/>).</summary>
    public abstract IReadOnlyList<ImportField> Fields { get; }

    /// <summary>Loads the dictionaries needed to build the field list (e.g. attribute classes, languages).</summary>
    public virtual Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>Column mapping errors (e.g. missing required fields). Empty list = OK.</summary>
    public virtual IReadOnlyList<string> ValidateMapping(ColumnMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        return Fields
            .Where(f => f.IsRequired && !map.Has(f.Key))
            .Select(f => $"Required column not mapped: {f.DisplayName}")
            .ToList();
    }

    public async Task<ImportSummary> CheckAsync(IReadOnlyList<TRow> rows, ColumnMap map, Func<RowOutcome, ValueTask> report, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(report);
        EnsureMappingValid(map);

        TContext context = await PrepareAsync(rows, map, cancellationToken);
        var outcomes = new List<RowOutcome>(rows.Count);
        bool cancelled = false;
        foreach (TRow row in rows)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            RowOutcome outcome = ValidateRow(row, map, context);
            outcomes.Add(outcome);
            await report(outcome);
        }

        return ImportSummary.From(outcomes, rows.Count, cancelled);
    }

    public async Task<ImportSummary> ImportAsync(IReadOnlyList<TRow> rows, ColumnMap map, Func<RowOutcome, ValueTask> report, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(report);
        EnsureMappingValid(map);

        TContext context = await PrepareAsync(rows, map, cancellationToken);

        var validated = new List<(TRow Row, RowOutcome Validation)>(rows.Count);
        foreach (TRow row in rows)
        {
            validated.Add((row, ValidateRow(row, map, context)));
        }

        await BeforeImportAsync(validated.Where(v => !v.Validation.HasErrors && v.Validation.Status != RowStatus.Skipped).Select(v => v.Row).ToList(), map, context, cancellationToken);

        var outcomes = new List<RowOutcome>(rows.Count);
        bool cancelled = false;
        foreach ((TRow row, RowOutcome validation) in validated)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            RowOutcome outcome;
            if (validation.HasErrors || validation.Status == RowStatus.Skipped)
            {
                outcome = validation;
            }
            else
            {
                try
                {
                    outcome = await ImportRowAsync(row, map, context, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    cancelled = true;
                    break;
                }
                catch (Exception ex)
                {
                    // an error in one row does not abort the whole import
                    outcome = new RowOutcome(row.Index).Error("Unexpected error: " + ex.Message);
                }

                outcome.Merge(validation);
            }

            outcomes.Add(outcome);
            await report(outcome);
        }

        return ImportSummary.From(outcomes, rows.Count, cancelled);
    }

    /// <summary>Bulk fetch of the data needed for validation/import.</summary>
    protected abstract Task<TContext> PrepareAsync(IReadOnlyList<TRow> rows, ColumnMap map, CancellationToken cancellationToken);

    /// <summary>Row validation (no database writes).</summary>
    protected abstract RowOutcome ValidateRow(TRow row, ColumnMap map, TContext context);

    /// <summary>Writes the row. Called only for rows without validation errors.</summary>
    protected abstract Task<RowOutcome> ImportRowAsync(TRow row, ColumnMap map, TContext context, CancellationToken cancellationToken);

    /// <summary>Extension point before the import (e.g. parallel photo downloads).</summary>
    protected virtual Task BeforeImportAsync(IReadOnlyList<TRow> rowsToImport, ColumnMap map, TContext context, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Indexes of rows whose key value already appeared earlier in the file.</summary>
    protected static HashSet<int> FindDuplicates(IEnumerable<TRow> rows, Func<TRow, string> keySelector)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(keySelector);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var duplicates = new HashSet<int>();
        foreach (TRow row in rows)
        {
            string key = keySelector(row);
            if (key.Length > 0 && !seen.Add(key))
            {
                duplicates.Add(row.Index);
            }
        }

        return duplicates;
    }

    private void EnsureMappingValid(ColumnMap map)
    {
        IReadOnlyList<string> errors = ValidateMapping(map);
        if (errors.Count > 0)
        {
            throw new ImportConfigurationException(string.Join(Environment.NewLine, errors));
        }
    }
}

/// <summary>Import configuration error (mapping, no supplier selected, etc.) - message intended for the user.</summary>
public sealed class ImportConfigurationException : Exception
{
    public ImportConfigurationException(string message)
        : base(message)
    {
    }

    public ImportConfigurationException()
    {
    }

    public ImportConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
