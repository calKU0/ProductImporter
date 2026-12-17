namespace ProductImporter.Core.Configuration;

/// <summary>Settings from appsettings.json (the "ProductImporter" section).</summary>
public sealed class ProductImporterOptions
{
    public const string SectionName = "ProductImporter";

    /// <summary>GIDFirma in the XL database.</summary>
    public int CompanyGid { get; set; }

    public PhotoOptions Photos { get; set; } = new();
}

public sealed class PhotoOptions
{
    /// <summary>Number of photos downloaded in parallel.</summary>
    public int MaxParallelDownloads { get; set; } = 4;

    /// <summary>Maximum photo size.</summary>
    public int MaxSizeMb { get; set; } = 20;

    public int TimeoutSeconds { get; set; } = 60;
}
