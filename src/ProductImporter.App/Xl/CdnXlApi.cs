using cdn_api;
using ProductImporter.Core.Configuration;
using ProductImporter.Core.Xl;
using Microsoft.Extensions.Options;

namespace ProductImporter.App.Xl;

/// <summary><see cref="IXlApi"/> implementation on top of the cdn_api library (Comarch ERP XL).</summary>
public sealed class CdnXlApi : IXlApi
{
    // function numbers for XLOpisBledu
    private const int FunctionNewProduct = 26;
    private const int FunctionChangePrice = 29;

    private readonly XlSession _session;
    private readonly int _companyGid;

    public CdnXlApi(XlSession session, IOptions<ProductImporterOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _session = session;
        _companyGid = options.Value.CompanyGid;
    }

    public string OperatorIdent => _session.OperatorIdent;

    private int Version => _session.ApiVersion;

    public XlResult CreateProduct(NewProduct product, out CreatedProduct created)
    {
        ArgumentNullException.ThrowIfNull(product);
        var info = new XLTowarInfo_20231
        {
            Wersja = Version,
            Typ = 1,
            Kod = product.Code,
            Nazwa = product.Name,
            Opis = product.Description ?? string.Empty,
        };

        if (product.GroupPath is not null)
        {
            info.TwrGrupa = product.GroupPath;
        }

        if (product.Symbol is not null)
        {
            info.Symbol = product.Symbol;
        }

        if (product.Ean is not null)
        {
            info.EAN = product.Ean;
        }

        int productId = -1;
        int result = cdn_api.cdn_api.XLNowyTowar(_session.SessionId, ref productId, info);
        created = new CreatedProduct(info.GIDTyp, info.GIDNumer);
        if (result != 0)
        {
            return new XlResult(result, Describe(FunctionNewProduct, result));
        }

        // code 0 without a GID number cannot be a success - later steps would write data for GID 0
        return info.GIDNumer > 0 ? XlResult.Ok : new XlResult(-1, "XL did not return the GID number of the created product");
    }

    public string? GenerateEan()
    {
        var info = new XLEANInfo_20231 { Wersja = Version, Zakres = 1 };
        return cdn_api.cdn_api.XLGenerujEAN(info) == 0 && !string.IsNullOrWhiteSpace(info.EAN) ? info.EAN : null;
    }

    public XlResult AddSupplier(SupplierLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        var info = new XLTwDInfo_20231
        {
            Wersja = Version,
            KlasaKnt = 8,
            TwrTyp = link.ProductGidTyp,
            TwrNumer = link.ProductGid,
            KntTyp = link.SupplierGidTyp,
            KntNumer = link.SupplierGid,
            KodKnt = link.SupplierProductCode,
            KodDodatkowyKnt = link.AdditionalCode!,
            Cena = link.Price ?? string.Empty,
            Waluta = link.Currency ?? string.Empty,
            Notatki = link.Notes ?? string.Empty,
            Czas = link.DeliveryDays,
            ProponowanyDst = link.Proposed,
            MrpEoq = link.Eoq ?? string.Empty,
            IloscZam = link.OrderMultiple ?? string.Empty,
        };

        int result = cdn_api.cdn_api.XLDodajDostawce(_session.SessionId, info);
        return result == 0 ? XlResult.Ok : new XlResult(result, "XLDodajDostawce");
    }

    public XlResult SetPrice(string productCode, int priceNumber, string value)
    {
        var info = new XLCenaInfo_20231
        {
            Wersja = Version,
            Kod = productCode,
            Numer = priceNumber,
            Wartosc = value,
            Aktualizacja = 1,
        };

        int result = cdn_api.cdn_api.XLZmienCene(info);
        return result == 0 ? XlResult.Ok : new XlResult(result, Describe(FunctionChangePrice, result));
    }

    public XlResult AddAttribute(int productGid, string className, string value)
    {
        var info = new XLAtrybutInfo_20231
        {
            Wersja = Version,
            GIDTyp = 16,
            GIDNumer = productGid,
            GIDFirma = _companyGid,
            Klasa = className,
            Wartosc = value,
        };

        int result = cdn_api.cdn_api.XLDodajAtrybut(_session.SessionId, info);
        return result == 0 ? XlResult.Ok : new XlResult(result, "XLDodajAtrybut");
    }

    /// <summary>Error description from XL (XLOpisBledu).</summary>
    private string Describe(int function, int errorCode)
    {
        try
        {
            var info = new XLKomunikatInfo_20231 { Wersja = Version, Funkcja = function, Blad = errorCode, Tryb = 0 };
            return cdn_api.cdn_api.XLOpisBledu(info) == 0 && !string.IsNullOrWhiteSpace(info.OpisBledu) ? info.OpisBledu.Trim() : "XL API error";
        }
        catch (Exception ex) when (ex is SEHException or EntryPointNotFoundException)
        {
            return "XL API error";
        }
    }
}
