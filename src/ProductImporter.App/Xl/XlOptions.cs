namespace ProductImporter.App.Xl;

/// <summary>"Xl" section in appsettings.json.</summary>
public sealed class XlOptions
{
    public const string SectionName = "Xl";

    public int ApiVersion { get; set; } = 20231;

    public string ProgramId { get; set; } = "Product Importer";

    /// <summary>XL installation directory. Empty = PATH / automatic detection.</summary>
    public string? InstallPath { get; set; }

    /// <summary>Operator for the photo procedure when XL does not return one after login.</summary>
    public string? OperatorIdent { get; set; }
}

/// <summary>"Database" section in appsettings.json.</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    public string ConnectionString { get; set; } = string.Empty;

    public string? DatabaseOverride { get; set; }
}
