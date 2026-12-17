using ProductImporter.Core.Xl;

namespace ProductImporter.Tests.Integration;

/// <summary>Fake XL API - records calls (tests run without a logged-in XL session).</summary>
public sealed class FakeXlApi : IXlApi
{
    public string OperatorIdent { get; set; } = string.Empty;

    /// <summary>GID returned by CreateProduct (in tests - an existing test product).</summary>
    public int ProductGidToReturn { get; set; }

    public List<NewProduct> CreatedProducts { get; } = [];

    public List<SupplierLink> Suppliers { get; } = [];

    public List<(string Code, int Number, string Value)> Prices { get; } = [];

    public List<(int Gid, string Class, string Value)> Attributes { get; } = [];

    public XlResult CreateProduct(NewProduct product, out CreatedProduct created)
    {
        CreatedProducts.Add(product);
        created = new CreatedProduct(16, ProductGidToReturn);
        return XlResult.Ok;
    }

    public string? GenerateEan() => "5900000000000";

    public XlResult AddSupplier(SupplierLink link)
    {
        Suppliers.Add(link);
        return XlResult.Ok;
    }

    public XlResult SetPrice(string productCode, int priceNumber, string value)
    {
        Prices.Add((productCode, priceNumber, value));
        return XlResult.Ok;
    }

    public XlResult AddAttribute(int productGid, string className, string value)
    {
        Attributes.Add((productGid, className, value));
        return XlResult.Ok;
    }
}

internal static class Png
{
    /// <summary>A unique, valid 1x1 PNG (different bytes on every call - the test never hits "already exists").</summary>
    public static byte[] Unique()
    {
        byte[] baseImage = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        // bytes appended after the IEND chunk are ignored by decoders - the image stays valid
        byte[] marker = System.Text.Encoding.ASCII.GetBytes("ProductImporterTest" + Guid.NewGuid().ToString("N"));
        return [.. baseImage, .. marker];
    }
}
