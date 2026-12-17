using ProductImporter.App.Services;
using ProductImporter.App.ViewModels.Import;
using ProductImporter.Core.Import;
using ProductImporter.Core.Import.Photos;

namespace ProductImporter.App.ViewModels;

public sealed class PhotosViewModel : ImportViewModelBase
{
    private readonly PhotoImportService _service;

    public PhotosViewModel(PhotoImportService service, IUserDialogs dialogs, SessionInfo session)
        : base(dialogs, session)
    {
        _service = service;
    }

    public override string Title => "Photos";

    public override string Description => "Add photos to products: product code + URL (or file path). Photo 1..5 columns (each becomes available after the previous one is selected); tick B2B / API next to each of them.";

    protected override string ImportKey => "photos";

    protected override IReadOnlyList<ImportField> Fields => _service.Fields;

    private bool _deleteExistingPhotos;

    /// <summary>Before import: if products from the file already have photos, asks whether to delete them.</summary>
    protected override async Task<bool> BeforeRunAsync(bool import)
    {
        _deleteExistingPhotos = false;
        if (!import)
        {
            return true;
        }

        int withPhotos = await _service.CountProductsWithPhotosAsync(Rows.Select(r => r.ToImportRow()).ToList(), BuildMap());
        if (withPhotos == 0)
        {
            return true;
        }

        DialogChoice choice = await Dialogs.AskAsync(
            "Existing photos",
            $"{withPhotos} product cards already have photos. Delete them before importing?\n\n"
            + "Yes - delete existing photos and import the new ones.\nNo - import additional photos (existing ones are kept).",
            "Yes, delete",
            "No, add more");
        if (choice == DialogChoice.Cancel)
        {
            return false;
        }

        _deleteExistingPhotos = choice == DialogChoice.Primary;
        return true;
    }

    protected override Task InitializeServiceAsync(CancellationToken cancellationToken) => _service.InitializeAsync(cancellationToken);

    protected override IReadOnlyList<string> ValidateMapping(ColumnMap map) => _service.ValidateMapping(map);

    protected override Task<ImportSummary> CheckCoreAsync(IReadOnlyList<ImportRowViewModel> rows, ColumnMap map, Func<RowOutcome, ValueTask> report, CancellationToken cancellationToken)
    {
        ApplySettings();
        return _service.CheckAsync(rows.Select(r => r.ToImportRow()).ToList(), map, report, cancellationToken);
    }

    protected override Task<ImportSummary> ImportCoreAsync(IReadOnlyList<ImportRowViewModel> rows, ColumnMap map, Func<RowOutcome, ValueTask> report, CancellationToken cancellationToken)
    {
        ApplySettings();
        return _service.ImportAsync(rows.Select(r => r.ToImportRow()).ToList(), map, report, cancellationToken);
    }

    private void ApplySettings() => _service.Settings = new PhotoImportSettings { DeleteExistingPhotos = _deleteExistingPhotos };
}
