using ProductImporter.App.Services;
using ProductImporter.App.ViewModels.Import;
using ProductImporter.Core.Import;
using ProductImporter.Core.Import.Oem;

namespace ProductImporter.App.ViewModels;

public sealed class OemViewModel : ImportViewModelBase
{
    private readonly OemImportService _service;

    public OemViewModel(OemImportService service, IUserDialogs dialogs, SessionInfo session)
        : base(dialogs, session)
    {
        _service = service;
    }

    public override string Title => "OEM codes";

    public override string Description => "Assign OEM codes to products (by product code or supplier code). Tick Show / Search B2B in the columns next to OEM. Existing links are skipped.";

    protected override string ImportKey => "oem";

    protected override IReadOnlyList<ImportField> Fields => _service.Fields;

    protected override Task InitializeServiceAsync(CancellationToken cancellationToken) => _service.InitializeAsync(cancellationToken);

    protected override IReadOnlyList<string> ValidateMapping(ColumnMap map) => _service.ValidateMapping(map);

    protected override Task<ImportSummary> CheckCoreAsync(IReadOnlyList<ImportRowViewModel> rows, ColumnMap map, Func<RowOutcome, ValueTask> report, CancellationToken cancellationToken)
    {
        return _service.CheckAsync(rows.Select(r => r.ToImportRow()).ToList(), map, report, cancellationToken);
    }

    protected override Task<ImportSummary> ImportCoreAsync(IReadOnlyList<ImportRowViewModel> rows, ColumnMap map, Func<RowOutcome, ValueTask> report, CancellationToken cancellationToken)
    {
        return _service.ImportAsync(rows.Select(r => r.ToImportRow()).ToList(), map, report, cancellationToken);
    }
}
