using ProductImporter.App.Services;
using ProductImporter.App.ViewModels.Import;
using ProductImporter.Core.Import;
using ProductImporter.Core.Import.Attributes;

namespace ProductImporter.App.ViewModels;

public sealed class AttributesViewModel : ImportViewModelBase
{
    private readonly AttributeImportService _service;

    public AttributesViewModel(AttributeImportService service, IUserDialogs dialogs, SessionInfo session)
        : base(dialogs, session)
    {
        _service = service;
    }

    public override string Title => "Attributes";

    public override string Description => "Add and update product attributes. Empty cells are skipped - an attribute with an empty value is not added.";

    protected override string ImportKey => "attributes";

    protected override IReadOnlyList<ImportField> Fields => _service.Fields;

    protected override Task InitializeServiceAsync(CancellationToken cancellationToken) => _service.InitializeAsync(cancellationToken);

    protected override IReadOnlyList<string> ValidateMapping(ColumnMap map) => _service.ValidateMapping(map);

    protected override Task<ImportSummary> CheckCoreAsync(IReadOnlyList<ImportRowViewModel> rows, ColumnMap map, Func<RowOutcome, ValueTask> report, CancellationToken cancellationToken) =>
        _service.CheckAsync(rows.Select(r => r.ToImportRow()).ToList(), map, report, cancellationToken);

    protected override Task<ImportSummary> ImportCoreAsync(IReadOnlyList<ImportRowViewModel> rows, ColumnMap map, Func<RowOutcome, ValueTask> report, CancellationToken cancellationToken) =>
        _service.ImportAsync(rows.Select(r => r.ToImportRow()).ToList(), map, report, cancellationToken);
}
