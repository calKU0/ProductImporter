namespace ProductImporter.Core.Xl;

/// <summary>Result of an XL API function call.</summary>
public readonly record struct XlResult(int Code, string? Message = null)
{
    public static readonly XlResult Ok = new(0);

    public bool Success => Code == 0;

    public override string ToString() => Success ? "OK" : $"{Message} (code {Code})";
}

/// <summary>Data of a new product card created by XLNowyTowar.</summary>
public sealed record NewProduct(string Code, string Name)
{
    public string? Description { get; init; }

    /// <summary>Group path in the format "A\|B\|C".</summary>
    public string? GroupPath { get; init; }

    public string? Symbol { get; init; }

    public string? Ean { get; init; }
}

/// <summary>Product supplier (XLDodajDostawce).</summary>
public sealed record SupplierLink
{
    public required int ProductGidTyp { get; init; }

    public required int ProductGid { get; init; }

    public required int SupplierGidTyp { get; init; }

    public required int SupplierGid { get; init; }

    public required string SupplierProductCode { get; init; }

    public string? AdditionalCode { get; init; }

    public string? Price { get; init; }

    public string? Currency { get; init; }

    public string? Notes { get; init; }

    public int DeliveryDays { get; init; }

    public int Proposed { get; init; }

    public string? Eoq { get; init; }

    public string? OrderMultiple { get; init; }
}

/// <summary>Created product.</summary>
public readonly record struct CreatedProduct(int GidType, int GidNumber);

/// <summary>
/// Write operations through the Comarch ERP XL API (cdn_api). Implemented in the WPF app;
/// the abstraction allows testing the import logic without a logged-in XL session.
/// </summary>
public interface IXlApi
{
    /// <summary>Identifier of the logged-in operator (Ope_Ident).</summary>
    string OperatorIdent { get; }

    XlResult CreateProduct(NewProduct product, out CreatedProduct created);

    /// <summary>A new EAN from the XL range, or null if it failed.</summary>
    string? GenerateEan();

    XlResult AddSupplier(SupplierLink link);

    /// <summary>Changes a product price (XL price list number).</summary>
    XlResult SetPrice(string productCode, int priceNumber, string value);

    XlResult AddAttribute(int productGid, string className, string value);
}
