using ProductImporter.Core.Data;
using ProductImporter.Core.Import;
using ProductImporter.Core.Import.Attributes;
using ProductImporter.Core.Import.Products;

namespace ProductImporter.Tests.Unit;

public class ImportFieldTests
{
    private static readonly IReadOnlyList<ImportField> CardFields = ProductCardFields.Build();

    // Polish headers/keys below are intentionally legacy data: old templates and spreadsheets must still auto-map.
    [Theory]
    [InlineData("Nazwa Angielski", "translation_en")] // legacy template
    [InlineData("tlumaczenie_dk", "translation_da")] // legacy "dk" = Danish (da)
    [InlineData("Nazwa Niemiecki", "translation_de")]
    [InlineData("zdjecie_1", "photo_1")]
    [InlineData("Zdjęcie 2", "photo_2")]
    [InlineData("TPO_OpisKrotki", "short_description")]
    [InlineData("Ilość Zam Wiel", "supplier_order_multiple")]
    [InlineData("kod", "code")]
    [InlineData("Product code", "code")]
    [InlineData("Photo 3", "photo_3")]
    [InlineData("translation_en", "translation_en")]
    public void Header_matches_field(string header, string expectedKey)
    {
        ImportField? field = CardFields.FirstOrDefault(f => f.Matches(header));
        Assert.NotNull(field);
        Assert.Equal(expectedKey, field.Key);
    }

    [Fact]
    public void Photos_form_a_chain()
    {
        Assert.Null(CardFields.Single(f => f.Key == "photo_1").RequiresKey);
        Assert.Equal("photo_1", CardFields.Single(f => f.Key == "photo_2").RequiresKey);
        Assert.Equal("photo_2", CardFields.Single(f => f.Key == "photo_3").RequiresKey);
        Assert.DoesNotContain(CardFields, f => f.Key == "photo_4");
    }

    [Fact]
    public void All_requested_translation_languages_are_available()
    {
        string[] requested = ["en", "de", "da", "es", "fr", "nl", "pt", "ro", "ru"];
        foreach (string code in requested)
        {
            Assert.Contains(CardFields, f => f.Key == "translation_" + code);
        }
    }

    [Fact]
    public void Field_keys_are_unique() => Assert.Equal(CardFields.Count, CardFields.Select(f => f.Key).Distinct().Count());
}

public class RowFlagTests
{
    [Fact]
    public void Missing_flag_uses_default_and_set_flag_wins()
    {
        var row = new ImportRow(0, 2, []) { Flags = new Dictionary<string, bool> { [FieldFlag.RowKey("photo_1", "api")] = false } };
        Assert.True(row.Flag("photo_1", PhotoFlags.B2B));   // no value - defaults to true
        Assert.False(row.Flag("photo_1", PhotoFlags.Api));  // unchecked in the grid
    }

    [Fact]
    public void Photo_fields_have_b2b_and_api_checkboxes()
    {
        IReadOnlyList<ImportField> fields = ProductCardFields.Build();
        Assert.Equal(["b2b", "api"], fields.Single(f => f.Key == "photo_2").Flags!.Select(f => f.Key));
        Assert.Null(fields.Single(f => f.Key == "code").Flags);
    }
}

public class ColumnMapTests
{
    [Fact]
    public void Reads_trimmed_values_and_empty_for_unmapped()
    {
        var map = new ColumnMap([new("code", 0), new("name", 2)]);
        string[] cells = [" AB\t1 ", "x", "  Nazwa  "];
        Assert.Equal("AB1", map.Code(cells, "code"));
        Assert.Equal("Nazwa", map.Text(cells, "name"));
        Assert.Equal(string.Empty, map.Text(cells, "description"));
    }

    [Fact]
    public void Rejects_same_field_in_two_columns() =>
        Assert.Throws<ArgumentException>(() => new ColumnMap([new("code", 0), new("code", 1)]));
}

public class LanguageResolutionTests
{
    // "Languages" dictionary from the CDNXL_TESTOWA_2014 database (Polish ERP dictionary names - intentional)
    private static readonly XlLanguage[] TestDatabaseLanguages =
    [
        new(745, "angielski", "en-GB"), new(746, "niemiecki", "de-DE"), new(747, "ukrainski", "uk-UA"),
        new(748, "francuski", "fr-FR"), new(749, "hiszpanski", "es-ES"), new(871, "angielski (US)", "en-US"),
        new(872, "rosyjski", "ru-RU"), new(873, "słowacki", "sk-SK"), new(1430, "Bułgarski", "bg-BG"),
        new(1431, "Rumuński", "ro-RO"),
    ];

    [Fact]
    public void Resolves_languages_by_culture()
    {
        Dictionary<string, XlLanguage> resolved = ProductCardImportService.ResolveLanguages(TestDatabaseLanguages);
        Assert.Equal(745, resolved["en"].Id); // en-GB, not en-US
        Assert.Equal(746, resolved["de"].Id);
        Assert.Equal(749, resolved["es"].Id);
        Assert.Equal(748, resolved["fr"].Id);
        Assert.Equal(1431, resolved["ro"].Id);
        Assert.Equal(872, resolved["ru"].Id);
        Assert.Equal(747, resolved["uk"].Id);
        Assert.Equal(1430, resolved["bg"].Id);
    }

    [Fact]
    public void Missing_languages_are_not_resolved()
    {
        Dictionary<string, XlLanguage> resolved = ProductCardImportService.ResolveLanguages(TestDatabaseLanguages);
        Assert.False(resolved.ContainsKey("da"));
        Assert.False(resolved.ContainsKey("nl"));
        Assert.False(resolved.ContainsKey("pt"));
    }

    [Fact]
    public void Resolves_by_language_prefix_when_exact_culture_differs()
    {
        Dictionary<string, XlLanguage> resolved = ProductCardImportService.ResolveLanguages([new(5000, "duński", "da-DK"), new(5001, "portugalski", "pt-BR")]);
        Assert.Equal(5000, resolved["da"].Id);
        Assert.Equal(5001, resolved["pt"].Id);
    }
}

public class AttributeValueTests
{
    private static AttributeClass Class(AttributeKind kind, bool fromList = false, params string[] allowed)
    {
        var c = new AttributeClass { Id = 1, Name = "Test", Kind = kind, FromList = fromList };
        foreach (string value in allowed)
        {
            c.AllowedValues.Add(value);
        }

        return c;
    }

    [Theory]
    [InlineData("1", "TAK")]
    [InlineData("0", "NIE")]
    [InlineData("tak", "TAK")]
    [InlineData("NIE", "NIE")]
    public void Flag_values_are_normalized(string raw, string expected) =>
        Assert.Equal(expected, AttributeImportService.NormalizeValue(Class(AttributeKind.Flag), raw, out _));

    [Fact]
    public void Invalid_flag_is_rejected()
    {
        Assert.Null(AttributeImportService.NormalizeValue(Class(AttributeKind.Flag), "chyba", out string? error));
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("32,1", "32.1")] // the XL database stores numbers with a dot
    [InlineData("12", "12")]
    [InlineData("0.020", "0.02")]
    public void Numbers_accept_decimals(string raw, string expected) =>
        Assert.Equal(expected, AttributeImportService.NormalizeValue(Class(AttributeKind.Number), raw, out _));

    [Fact]
    public void List_value_is_matched_case_insensitively_and_canonicalized() =>
        Assert.Equal("Czerwony", AttributeImportService.NormalizeValue(Class(AttributeKind.Text, true, "Czerwony", "Niebieski"), "czerwony", out _));

    [Fact]
    public void Value_outside_list_is_rejected() =>
        Assert.Null(AttributeImportService.NormalizeValue(Class(AttributeKind.Text, true, "Czerwony"), "Zielony", out _));

    [Fact]
    public void List_defined_by_sql_query_is_not_validated_locally() =>
        Assert.Equal("653269-G", AttributeImportService.NormalizeValue(Class(AttributeKind.Text, fromList: true), "653269-G", out _));

    [Fact]
    public void Class_name_is_taken_after_set_name()
    {
        Assert.Equal("Średnica", AttributeImportService.ClassNameOf("Wymiary\\Średnica"));
        Assert.Equal("Kolor", AttributeImportService.ClassNameOf("Kolor"));
    }
}

public class RowOutcomeTests
{
    [Fact]
    public void Status_is_the_worst_reported()
    {
        var outcome = new RowOutcome(0).Skip("a").Warning("b");
        Assert.Equal(RowStatus.Warning, outcome.Status);
        outcome.Error("c");
        Assert.Equal(RowStatus.Error, outcome.Status);
        Assert.Equal("a; b; c", outcome.Message);
    }

    [Fact]
    public void Summary_counts_statuses()
    {
        RowOutcome[] outcomes = [new RowOutcome(0), new RowOutcome(1).Warning("w"), new RowOutcome(2).Error("e"), new RowOutcome(3).Skip("s")];
        ImportSummary summary = ImportSummary.From(outcomes, 4, cancelled: false);
        Assert.Equal((1, 1, 1, 1), (summary.Ok, summary.Warnings, summary.Errors, summary.Skipped));
    }
}

public class MappingTemplateTests
{
    [Fact]
    public void Loads_legacy_winforms_template()
    {
        // legacy WinForms template: Polish column names are intentional backward-compatibility data
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{ "combo1": "Kod", "combo2": null, "combo3": "Nazwa Angielski", "BtnGrupa": "A\\|B" }""");
            MappingTemplate template = MappingTemplate.Load(path);
            Assert.Equal("Kod", template.Columns[1]);
            Assert.Equal("Nazwa Angielski", template.Columns[3]);
            Assert.False(template.Columns.ContainsKey(2));
            Assert.Equal("A\\|B", template.GroupPath);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Roundtrips_v2_template()
    {
        string path = Path.GetTempFileName();
        try
        {
            new MappingTemplate { Import = "cards", Columns = { [1] = "code", [4] = "photo_1" }, GroupPath = "X" }.Save(path);
            MappingTemplate loaded = MappingTemplate.Load(path);
            Assert.Equal(2, loaded.Version);
            Assert.Equal("photo_1", loaded.Columns[4]);
            Assert.Equal("X", loaded.GroupPath);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Legacy_default_group_label_is_ignored()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{ "combo1": "Kod", "BtnGrupa": "Grupa towarowa" }""");
            Assert.Null(MappingTemplate.Load(path).GroupPath);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
