using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ProductImporter.App.Services;
using ProductImporter.Core.Import;
using ProductImporter.Core.Spreadsheet;
using Microsoft.Data.SqlClient;

namespace ProductImporter.App.ViewModels.Import;

/// <summary>
/// Shared logic of the import pages: file loading, column mapping in the grid headers,
/// validation, import with progress and cancellation, report, mapping templates.
/// </summary>
public abstract partial class ImportViewModelBase : ObservableObject
{
    private static readonly TimeSpan UiRefreshInterval = TimeSpan.FromMilliseconds(60);

    private CancellationTokenSource? _cancellation;
    private bool _suspendMappingRefresh;
    private Task? _initialization;

    protected ImportViewModelBase(IUserDialogs dialogs, SessionInfo session)
    {
        Dialogs = dialogs;
        Session = session;
        RowsView = CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = row => !ShowOnlyProblems || ((ImportRowViewModel)row).HasProblem;
    }

    public abstract string Title { get; }

    public abstract string Description { get; }

    public SessionInfo Session { get; }

    public ObservableCollection<ImportRowViewModel> Rows { get; } = [];

    public ICollectionView RowsView { get; }

    public ObservableCollection<ColumnMappingViewModel> Columns { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand), nameof(ImportCommand), nameof(LoadFileCommand), nameof(CancelCommand), nameof(ExportReportCommand), nameof(SaveTemplateCommand), nameof(LoadTemplateCommand))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IsInitializing { get; set; }

    [ObservableProperty]
    public partial string? FileName { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = "Load an Excel file (first row = column headers).";

    [ObservableProperty]
    public partial int ProgressValue { get; set; }

    [ObservableProperty]
    public partial int ProgressMaximum { get; set; } = 1;

    [ObservableProperty]
    public partial bool IsProgressIndeterminate { get; set; }

    [ObservableProperty]
    public partial int OkCount { get; set; }

    [ObservableProperty]
    public partial int WarningCount { get; set; }

    [ObservableProperty]
    public partial int ErrorCount { get; set; }

    [ObservableProperty]
    public partial int SkippedCount { get; set; }

    [ObservableProperty]
    public partial bool ShowOnlyProblems { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMappingErrors))]
    public partial string MappingErrors { get; set; } = string.Empty;

    public bool HasMappingErrors => MappingErrors.Length > 0;

    public bool IsIdle => !IsBusy;

    public bool HasRows => Rows.Count > 0;

    protected IUserDialogs Dialogs { get; }

    /// <summary>Fields available for mapping.</summary>
    protected abstract IReadOnlyList<ImportField> Fields { get; }

    /// <summary>Name used in templates and reports.</summary>
    protected abstract string ImportKey { get; }

    /// <summary>Loads dictionaries (called once, when the page is first shown).</summary>
    public Task EnsureInitializedAsync() => _initialization ??= InitializeAsync();

    protected abstract Task InitializeServiceAsync(CancellationToken cancellationToken);

    protected abstract IReadOnlyList<string> ValidateMapping(ColumnMap map);

    protected abstract Task<ImportSummary> CheckCoreAsync(IReadOnlyList<ImportRowViewModel> rows, ColumnMap map, Func<RowOutcome, ValueTask> report, CancellationToken cancellationToken);

    protected abstract Task<ImportSummary> ImportCoreAsync(IReadOnlyList<ImportRowViewModel> rows, ColumnMap map, Func<RowOutcome, ValueTask> report, CancellationToken cancellationToken);

    protected virtual ImportRowViewModel CreateRow(int index, SheetRow row) => new(index, row);

    /// <summary>Additional data saved in the template (e.g. product group).</summary>
    protected virtual void OnTemplateSaving(MappingTemplate template)
    {
    }

    protected virtual void OnTemplateLoaded(MappingTemplate template)
    {
    }

    /// <summary>Additional checks before the import (e.g. supplier selection). Returns false to cancel.</summary>
    protected virtual Task<bool> BeforeRunAsync(bool import) => Task.FromResult(true);

    protected ColumnMap BuildMap() =>
        new(Columns.Where(c => c.IsMapped).Select(c => new KeyValuePair<string, int>(c.SelectedField.Key, c.Index)));

    private bool CanEdit() => !IsBusy;

    private bool CanRun() => !IsBusy && Rows.Count > 0;

    private bool CanUseColumns() => !IsBusy && Columns.Count > 0;

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task LoadFileAsync()
    {
        string? path = Dialogs.OpenSpreadsheet();
        if (path is null)
        {
            return;
        }

        await EnsureInitializedAsync();
        IsBusy = true;
        IsProgressIndeterminate = true;
        StatusText = "Loading file...";
        try
        {
            SheetData sheet = await Task.Run(() => SpreadsheetReader.Read(path));
            LoadSheet(sheet);
        }
        catch (IOException ex)
        {
            await Dialogs.ShowErrorAsync("Cannot open file", ex.Message);
            StatusText = "File not loaded.";
        }
        catch (Exception ex) when (ex is ExcelDataReader.Exceptions.ExcelReaderException or InvalidDataException or NotSupportedException)
        {
            await Dialogs.ShowErrorAsync("Invalid file", "Could not read the sheet: " + ex.Message);
            StatusText = "File not loaded.";
        }
        finally
        {
            IsProgressIndeterminate = false;
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task CheckAsync() => RunAsync(import: false);

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task ImportAsync() => RunAsync(import: true);

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Cancel()
    {
        _cancellation?.Cancel();
        StatusText = "Cancelling...";
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task ExportReportAsync()
    {
        string? path = Dialogs.SaveReport($"Report_{ImportKey}_{DateTime.Now:yyyyMMdd_HHmm}.xlsx");
        if (path is null)
        {
            return;
        }

        try
        {
            var headers = new List<string> { "Row", "Status", "Message" };
            headers.AddRange(Columns.Select(c => c.IsMapped ? $"{c.SourceHeader} [{c.SelectedField.DisplayName}]" : c.SourceHeader));
            IEnumerable<IReadOnlyList<string>> rows = RowsView.Cast<ImportRowViewModel>().Select(r =>
            {
                var cells = new List<string> { r.RowNumber.ToString(), StatusName(r.Status), r.Message };
                cells.AddRange(r.Cells);
                return (IReadOnlyList<string>)cells;
            });

            await Task.Run(() => ReportWriter.Write(path, headers, rows.ToList()));
            Dialogs.OpenFile(path);
        }
        catch (IOException ex)
        {
            await Dialogs.ShowErrorAsync("Report not saved", ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanUseColumns))]
    private async Task SaveTemplateAsync()
    {
        string? path = Dialogs.SaveTemplate($"Template_{ImportKey}.json");
        if (path is null)
        {
            return;
        }

        var template = new MappingTemplate
        {
            Import = ImportKey,
            Columns = Columns.Where(c => c.IsMapped).ToDictionary(c => c.Index + 1, c => c.SelectedField.Key),
        };
        OnTemplateSaving(template);

        try
        {
            template.Save(path);
            Dialogs.Notify("Template saved", Path.GetFileName(path), NotificationKind.Success);
        }
        catch (IOException ex)
        {
            await Dialogs.ShowErrorAsync("Template not saved", ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanUseColumns))]
    private async Task LoadTemplateAsync()
    {
        string? path = Dialogs.OpenTemplate();
        if (path is null)
        {
            return;
        }

        MappingTemplate template;
        try
        {
            template = MappingTemplate.Load(path);
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException)
        {
            await Dialogs.ShowErrorAsync("Template not loaded", ex.Message);
            return;
        }

        var unknown = new List<string>();
        var assignments = new List<(ColumnMappingViewModel Column, ImportField Field)>();
        foreach ((int columnNumber, string fieldName) in template.Columns)
        {
            ColumnMappingViewModel? column = Columns.FirstOrDefault(c => c.Index == columnNumber - 1);
            ImportField? field = Fields.FirstOrDefault(f => f.Key == fieldName) ?? Fields.FirstOrDefault(f => f.Matches(fieldName));
            if (column is null || field is null)
            {
                unknown.Add($"column {columnNumber}: {fieldName}");
                continue;
            }

            assignments.Add((column, field));
        }

        ApplyMapping(assignments, clearOthers: true);
        OnTemplateLoaded(template);

        if (unknown.Count > 0)
        {
            await Dialogs.ShowInfoAsync("Template partially loaded", "Unknown entries were skipped:\n" + string.Join("\n", unknown));
        }
        else
        {
            Dialogs.Notify("Template loaded", Path.GetFileName(path), NotificationKind.Success);
        }
    }

    partial void OnShowOnlyProblemsChanged(bool value) => RowsView.Refresh();

    partial void OnIsBusyChanged(bool value) => OnBusyStateChanged();

    /// <summary>Refreshes the availability of commands in derived classes.</summary>
    protected virtual void OnBusyStateChanged()
    {
    }

    private async Task InitializeAsync()
    {
        IsInitializing = true;
        try
        {
            await InitializeServiceAsync(CancellationToken.None);
            if (Columns.Count > 0)
            {
                RefreshMapping(); // the mapping may have been created before the dictionaries were loaded (the field list changed)
            }
        }
        catch (SqlException ex)
        {
            _initialization = null; // retry on the next action
            await Dialogs.ShowErrorAsync("Database error", "Could not load dictionaries from the database:\n" + ex.Message);
        }
        finally
        {
            IsInitializing = false;
        }
    }

    private void LoadSheet(SheetData sheet)
    {
        RowsView.Filter = null;
        Rows.Clear();
        Columns.Clear();
        ResetCounters();

        for (int i = 0; i < sheet.ColumnCount; i++)
        {
            Columns.Add(new ColumnMappingViewModel(i, sheet.Headers[i], OnColumnSelectionChanged));
        }

        for (int i = 0; i < sheet.Rows.Count; i++)
        {
            Rows.Add(CreateRow(i, sheet.Rows[i]));
        }

        RowsView.Filter = row => !ShowOnlyProblems || ((ImportRowViewModel)row).HasProblem;
        FileName = sheet.FileName;
        OnPropertyChanged(nameof(HasRows));
        NotifyCommands();

        // automatic mapping by headers (e.g. "Code", "photo_1", "English Name")
        var auto = new List<(ColumnMappingViewModel, ImportField)>();
        var used = new HashSet<string>();
        foreach (ColumnMappingViewModel column in Columns)
        {
            ImportField? field = Fields.FirstOrDefault(f => !used.Contains(f.Key) && f.Matches(column.SourceHeader));
            if (field is not null)
            {
                used.Add(field.Key);
                auto.Add((column, field));
            }
        }

        ApplyMapping(auto, clearOthers: true);
        StatusText = $"Loaded {Rows.Count} rows, {Columns.Count} columns" + (auto.Count > 0 ? $" ({auto.Count} columns mapped automatically)." : ". Assign columns in the grid headers.");
    }

    /// <summary>Bulk field assignment (template, auto-mapping). Dependent fields are set after the fields they depend on.</summary>
    protected void ApplyMapping(IEnumerable<(ColumnMappingViewModel Column, ImportField Field)> assignments, bool clearOthers)
    {
        ArgumentNullException.ThrowIfNull(assignments);
        _suspendMappingRefresh = true;
        try
        {
            if (clearOthers)
            {
                foreach (ColumnMappingViewModel column in Columns)
                {
                    column.SetSilently(ImportField.None);
                }
            }

            var fieldOrder = Fields.Select((f, i) => (f.Key, i)).ToDictionary(x => x.Key, x => x.i);
            foreach ((ColumnMappingViewModel column, ImportField field) in assignments.OrderBy(a => fieldOrder.GetValueOrDefault(a.Field.Key)))
            {
                if (Columns.Any(c => c != column && c.SelectedField.Key == field.Key))
                {
                    continue; // field already assigned to another column
                }

                column.SetSilently(field);
            }
        }
        finally
        {
            _suspendMappingRefresh = false;
        }

        RefreshMapping();
    }

    private void OnColumnSelectionChanged(ColumnMappingViewModel column)
    {
        if (!_suspendMappingRefresh)
        {
            RefreshMapping();
        }
    }

    /// <summary>
    /// Recalculates the available fields in each column: a field can be used only once, and dependent fields
    /// (e.g. Photo 2) appear only after the required field (Photo 1) is assigned.
    /// </summary>
    private void RefreshMapping()
    {
        _suspendMappingRefresh = true;
        try
        {
            // cascading deselection of fields whose required field disappeared (e.g. Photo 1 deselected -> Photo 2 and 3 are removed)
            bool changed;
            do
            {
                changed = false;
                var used = Columns.Where(c => c.IsMapped).Select(c => c.SelectedField.Key).ToHashSet();
                foreach (ColumnMappingViewModel column in Columns)
                {
                    if (column.SelectedField.RequiresKey is string required && !used.Contains(required))
                    {
                        column.SetSilently(ImportField.None);
                        changed = true;
                    }
                }
            }
            while (changed);

            var owners = Columns.Where(c => c.IsMapped).ToDictionary(c => c.SelectedField.Key);
            foreach (ColumnMappingViewModel column in Columns)
            {
                var available = new List<ImportField>(Fields.Count + 1) { ImportField.None };
                foreach (ImportField field in Fields)
                {
                    bool takenElsewhere = owners.TryGetValue(field.Key, out ColumnMappingViewModel? owner) && owner != column;
                    bool requirementMet = field.RequiresKey is null
                        || (owners.TryGetValue(field.RequiresKey, out ColumnMappingViewModel? requiredOwner) && requiredOwner != column);
                    if (field.Key == column.SelectedField.Key || (!takenElsewhere && requirementMet))
                    {
                        available.Add(field);
                    }
                }

                column.SyncAvailable(available);
            }
        }
        finally
        {
            _suspendMappingRefresh = false;
        }

        RefreshFlagColumns();
        IReadOnlyList<string> errors = Columns.Count == 0 ? [] : ValidateMapping(BuildMap());
        MappingErrors = string.Join(Environment.NewLine, errors);
    }

    /// <summary>Checkbox columns appear next to a column only after a field that has them is selected (e.g. Photo 1 -> B2B, API).</summary>
    private void RefreshFlagColumns()
    {
        foreach (ColumnMappingViewModel column in Columns)
        {
            IReadOnlyList<FieldFlag> flags = column.IsMapped ? column.SelectedField.Flags ?? [] : [];
            var wanted = flags.Select(f => FieldFlag.RowKey(column.SelectedField.Key, f.Key)).ToList();
            if (wanted.SequenceEqual(column.FlagColumns.Select(f => f.RowKey)))
            {
                continue;
            }

            column.FlagColumns.Clear();
            foreach (FieldFlag flag in flags)
            {
                string rowKey = FieldFlag.RowKey(column.SelectedField.Key, flag.Key);
                foreach (ImportRowViewModel row in Rows)
                {
                    row.Flags.EnsureDefault(rowKey, flag.DefaultValue);
                }

                column.FlagColumns.Add(new FlagColumnViewModel(rowKey, flag, SetFlagForAllRows));
            }
        }
    }

    private void SetFlagForAllRows(string rowKey, bool value)
    {
        foreach (ImportRowViewModel row in Rows)
        {
            row.Flags[rowKey] = value;
        }
    }

    /// <summary>Re-validates the mapping (e.g. after a supplier is selected).</summary>
    protected void RevalidateMapping()
    {
        if (Columns.Count > 0)
        {
            MappingErrors = string.Join(Environment.NewLine, ValidateMapping(BuildMap()));
        }
    }

    private async Task RunAsync(bool import)
    {
        ColumnMap map = BuildMap();
        IReadOnlyList<string> errors = ValidateMapping(map);
        if (errors.Count > 0)
        {
            MappingErrors = string.Join(Environment.NewLine, errors);
            await Dialogs.ShowErrorAsync("Complete the column mapping", MappingErrors);
            return;
        }

        if (!await BeforeRunAsync(import))
        {
            return;
        }

        if (import && !await Dialogs.ConfirmAsync(
                "Import",
                $"Import {Rows.Count} rows into database {Session.Database}?\nRows with errors will be skipped.",
                "Import"))
        {
            return;
        }

        foreach (ImportRowViewModel row in Rows)
        {
            row.Reset();
        }

        ResetCounters();
        ProgressMaximum = Math.Max(1, Rows.Count);
        ProgressValue = 0;
        IsBusy = true;
        string progressLabel = import ? "Import in progress" : "Validating";
        StatusText = $"{progressLabel}: 0 / {Rows.Count}";
        using var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        var stopwatch = Stopwatch.StartNew();
        TimeSpan lastRefresh = TimeSpan.Zero;

        async ValueTask Report(RowOutcome outcome)
        {
            Rows[outcome.RowIndex].Apply(outcome);
            ProgressValue++;
            Count(outcome.Status);
            StatusText = $"{progressLabel}: {ProgressValue} / {ProgressMaximum}";

            // yield control to the window (grid refresh, "Cancel" button) every ~60 ms
            if (stopwatch.Elapsed - lastRefresh > UiRefreshInterval)
            {
                lastRefresh = stopwatch.Elapsed;
                await Dispatcher.Yield(DispatcherPriority.Background);
            }
        }

        try
        {
            IReadOnlyList<ImportRowViewModel> rows = Rows.ToList();
            ImportSummary summary = import
                ? await ImportCoreAsync(rows, map, Report, cancellation.Token)
                : await CheckCoreAsync(rows, map, Report, cancellation.Token);

            StatusText = $"{(import ? "Import completed" : "Validation completed")} in {stopwatch.Elapsed:mm\\:ss}. {summary}";
            Dialogs.Notify(
                import ? "Import completed" : "Validation completed",
                summary.ToString(),
                summary.Errors > 0 ? NotificationKind.Warning : NotificationKind.Success);
            if (summary.Errors + summary.Warnings > 0 && !ShowOnlyProblems)
            {
                StatusText += " Check \"Only problems\" to review them.";
            }
        }
        catch (ImportConfigurationException ex)
        {
            StatusText = "Cancelled - configuration error.";
            await Dialogs.ShowErrorAsync("Cannot start", ex.Message);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Cancelled.";
        }
        catch (SqlException ex)
        {
            StatusText = "Cancelled - database error.";
            await Dialogs.ShowErrorAsync("Database error", ex.Message);
        }
        finally
        {
            _cancellation = null;
            IsBusy = false;
            RowsView.Refresh();
        }
    }

    private void Count(RowStatus status)
    {
        switch (status)
        {
            case RowStatus.Ok: OkCount++; break;
            case RowStatus.Warning: WarningCount++; break;
            case RowStatus.Error: ErrorCount++; break;
            case RowStatus.Skipped: SkippedCount++; break;
        }
    }

    private void ResetCounters()
    {
        OkCount = WarningCount = ErrorCount = SkippedCount = 0;
        ProgressValue = 0;
    }

    private void NotifyCommands()
    {
        CheckCommand.NotifyCanExecuteChanged();
        ImportCommand.NotifyCanExecuteChanged();
        ExportReportCommand.NotifyCanExecuteChanged();
        SaveTemplateCommand.NotifyCanExecuteChanged();
        LoadTemplateCommand.NotifyCanExecuteChanged();
    }

    public static string StatusName(RowStatus status) => status switch
    {
        RowStatus.Ok => "OK",
        RowStatus.Warning => "Warning",
        RowStatus.Error => "Error",
        RowStatus.Skipped => "Skipped",
        _ => string.Empty,
    };
}

/// <summary>Session information (status bar, confirmations).</summary>
public sealed record SessionInfo(string Database, string Server, string OperatorIdent);
