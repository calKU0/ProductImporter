using cdn_api;
using ProductImporter.Core.Configuration;
using Microsoft.Extensions.Options;

namespace ProductImporter.App.Xl;

/// <summary>Object selected in an XL window.</summary>
public readonly record struct XlGid(int Type, int Number);

/// <summary>XL picker windows (contractor list, product group tree).</summary>
public sealed class XlDialogs
{
    private const int ContractorGidTyp = 32;
    private const int ProductGroupGidTyp = -16;

    private readonly XlSession _session;
    private readonly int _companyGid;

    public XlDialogs(XlSession session, IOptions<ProductImporterOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _session = session;
        _companyGid = options.Value.CompanyGid;
    }

    /// <summary>XL contractor list. Null - cancelled.</summary>
    public XlGid? PickContractor() => Pick(ContractorGidTyp, gidLp: 0, _companyGid);

    /// <summary>XL product group tree. Null - cancelled.</summary>
    public XlGid? PickProductGroup() => Pick(ProductGroupGidTyp, gidLp: -1, gidFirma: null);

    private XlGid? Pick(int gidTyp, int gidLp, int? gidFirma)
    {
        var info = new XLGIDGrupaInfo_20231
        {
            Wersja = _session.ApiVersion,
            GIDTyp = gidTyp,
            GIDNumer = -1,
            GIDLp = gidLp,
        };

        if (gidFirma is int firma)
        {
            info.GIDFirma = firma;
        }

        int result = cdn_api.cdn_api.XLUruchomFormatkeWgGID(info);

        // cancelling the window leaves GIDNumer = -1 (the previous program version treated that as a selection)
        return result == 0 && info.GIDNumer > 0 ? new XlGid(info.GIDTyp, info.GIDNumer) : null;
    }
}
