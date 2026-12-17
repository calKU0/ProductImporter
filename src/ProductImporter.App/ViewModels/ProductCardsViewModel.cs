using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ProductImporter.App.Services;
using ProductImporter.App.ViewModels.Import;
using ProductImporter.App.Xl;
using ProductImporter.Core.Data;
using ProductImporter.Core.Import;
using ProductImporter.Core.Import.Products;
using ProductImporter.Core.Spreadsheet;
using Microsoft.Data.SqlClient;

namespace ProductImporter.App.ViewModels;

/// <summary>Product card import row - with product group and eShop / price list / Generate EAN flags.</summary>
public partial class ProductRowViewModel : ImportRowViewModel
{
    public ProductRowViewModel(int index, SheetRow source)
        : base(index, source)
    {
    }

    [ObservableProperty]
    public partial string? GroupPath { get; set; }

    [ObservableProperty]
    public partial bool EShop { get; set; }

    [ObservableProperty]
    public partial bool InPriceList { get; set; }

    [ObservableProperty]
    public partial bool GenerateEan { get; set; }

    public string GroupDisplay => string.IsNullOrEmpty(GroupPath) ? "Select..." : GroupPath.Replace("\\|", " › ");

    public override ImportRow ToImportRow() => new ProductCardRow(Index, RowNumber, (string[])Cells.Clone())
    {
        Flags = Flags.Snapshot(),
        GroupPath = GroupPath,
        EShop = EShop,
        InPriceList = InPriceList,
        GenerateEan = GenerateEan,
    };

    partial void OnGroupPathChanged(string? value) => OnPropertyChanged(nameof(GroupDisplay));
}

public partial class ProductCardsViewModel : ImportViewModelBase
{
    private readonly ProductCardImportService _service;
    private readonly ProductRepository _products;
    private readonly ContractorRepository _contractors;
    private readonly XlDialogs _xlDialogs;

    public ProductCardsViewModel(ProductCardImportService service, ProductRepository products, ContractorRepository contractors, XlDialogs xlDialogs, IUserDialogs dialogs, SessionInfo session)
        : base(dialogs, session)
    {
        _service = service;
        _products = products;
        _contractors = contractors;
        _xlDialogs = xlDialogs;
    }

    public override string Title => "Product cards";

    public override string Description => "Create product cards in XL: basic data, supplier, prices, descriptions, name translations and photos.";

    protected override string ImportKey => "product-cards";

    protected override IReadOnlyList<ImportField> Fields => _service.Fields;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SupplierDisplay), nameof(HasSupplier))]
    [NotifyCanExecuteChangedFor(nameof(UpdateGtuMppCommand))]
    public partial int? SupplierGid { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SupplierDisplay))]
    public partial string? SupplierName { get; set; }

    public string SupplierDisplay => SupplierGid is null ? "No supplier selected" : SupplierName ?? $"GID {SupplierGid}";

    public bool HasSupplier => SupplierGid is not null;

    /// <summary>Group path applied to all rows (Group column header).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AllGroupDisplay))]
    public partial string? AllGroupPath { get; set; }

    public string AllGroupDisplay => string.IsNullOrEmpty(AllGroupPath) ? "Group for all rows" : AllGroupPath.Replace("\\|", " › ");

    /// <summary>Header toggles: "select all".</summary>
    [ObservableProperty]
    public partial bool AllEShop { get; set; }

    [ObservableProperty]
    public partial bool AllInPriceList { get; set; }

    [ObservableProperty]
    public partial bool AllGenerateEan { get; set; }

    protected override Task InitializeServiceAsync(CancellationToken cancellationToken) => _service.InitializeAsync(cancellationToken);

    protected override IReadOnlyList<string> ValidateMapping(ColumnMap map)
    {
        _service.Settings = CurrentSettings();
        return _service.ValidateMapping(map);
    }

    protected override ImportRowViewModel CreateRow(int index, SheetRow row) => new ProductRowViewModel(index, row)
    {
        GroupPath = AllGroupPath,
        EShop = AllEShop,
        InPriceList = AllInPriceList,
        GenerateEan = AllGenerateEan,
    };

    protected override Task<ImportSummary> CheckCoreAsync(IReadOnlyList<ImportRowViewModel> rows, ColumnMap map, Func<RowOutcome, ValueTask> report, CancellationToken cancellationToken)
    {
        _service.Settings = CurrentSettings();
        return _service.CheckAsync(ToRows(rows), map, report, cancellationToken);
    }

    protected override Task<ImportSummary> ImportCoreAsync(IReadOnlyList<ImportRowViewModel> rows, ColumnMap map, Func<RowOutcome, ValueTask> report, CancellationToken cancellationToken)
    {
        _service.Settings = CurrentSettings();
        return _service.ImportAsync(ToRows(rows), map, report, cancellationToken);
    }

    protected override void OnTemplateSaving(MappingTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        template.GroupPath = AllGroupPath;
    }

    protected override void OnTemplateLoaded(MappingTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (!string.IsNullOrWhiteSpace(template.GroupPath))
        {
            AllGroupPath = template.GroupPath;
            foreach (ProductRowViewModel row in Rows.OfType<ProductRowViewModel>())
            {
                row.GroupPath = template.GroupPath;
            }
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task PickSupplierAsync()
    {
        XlGid? picked = _xlDialogs.PickContractor();
        if (picked is not XlGid gid)
        {
            return;
        }

        SupplierGid = gid.Number;
        try
        {
            SupplierName = await _contractors.GetDisplayNameAsync(gid.Number);
        }
        catch (SqlException)
        {
            SupplierName = null;
        }

        RevalidateMapping();
    }

    protected override void OnBusyStateChanged()
    {
        PickSupplierCommand.NotifyCanExecuteChanged();
        UpdateGtuMppCommand.NotifyCanExecuteChanged();
        PickGroupForAllCommand.NotifyCanExecuteChanged();
        PickGroupForRowCommand.NotifyCanExecuteChanged();
    }

    private bool CanUpdateGtuMpp() => HasSupplier && IsIdle;

    [RelayCommand(CanExecute = nameof(CanUpdateGtuMpp))]
    private async Task UpdateGtuMppAsync()
    {
        if (SupplierGid is not int supplier
            || !await Dialogs.ConfirmAsync("GTU i MPP", $"Update GTU and MPP on the products of supplier {SupplierDisplay}?", "Update"))
        {
            return;
        }

        IsBusy = true;
        IsProgressIndeterminate = true;
        try
        {
            int changed = await _products.UpdateGtuMppAsync(supplier);
            Dialogs.Notify("GTU / MPP updated", $"Records changed: {changed}", NotificationKind.Success);
        }
        catch (SqlException ex)
        {
            await Dialogs.ShowErrorAsync("GTU / MPP update error", ex.Message);
        }
        finally
        {
            IsProgressIndeterminate = false;
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task PickGroupForRowAsync(ProductRowViewModel? row)
    {
        string? path = await PickGroupAsync();
        if (row is not null && path is not null)
        {
            row.GroupPath = path;
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task PickGroupForAllAsync()
    {
        string? path = await PickGroupAsync();
        if (path is null)
        {
            return;
        }

        AllGroupPath = path;
        foreach (ProductRowViewModel row in Rows.OfType<ProductRowViewModel>())
        {
            row.GroupPath = path;
        }
    }

    partial void OnAllEShopChanged(bool value) => SetAll(r => r.EShop = value);

    partial void OnAllInPriceListChanged(bool value) => SetAll(r => r.InPriceList = value);

    partial void OnAllGenerateEanChanged(bool value) => SetAll(r => r.GenerateEan = value);

    private void SetAll(Action<ProductRowViewModel> apply)
    {
        foreach (ProductRowViewModel row in Rows.OfType<ProductRowViewModel>())
        {
            apply(row);
        }
    }

    private async Task<string?> PickGroupAsync()
    {
        if (IsBusy)
        {
            return null;
        }

        XlGid? picked = _xlDialogs.PickProductGroup();
        if (picked is not XlGid gid)
        {
            return null;
        }

        try
        {
            string? path = await _products.GetGroupPathAsync(gid.Number);
            if (string.IsNullOrWhiteSpace(path))
            {
                await Dialogs.ShowErrorAsync("Product group", $"Group with GID {gid.Number} not found.");
            }

            return path;
        }
        catch (SqlException ex)
        {
            await Dialogs.ShowErrorAsync("Product group", ex.Message);
            return null;
        }
    }

    private ProductCardSettings CurrentSettings() => new()
    {
        SupplierGid = SupplierGid,
    };

    private static List<ProductCardRow> ToRows(IReadOnlyList<ImportRowViewModel> rows) =>
        rows.Select(r => (ProductCardRow)r.ToImportRow()).ToList();
}
