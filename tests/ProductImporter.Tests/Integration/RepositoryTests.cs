using System.Text;
using Dapper;
using ProductImporter.Core.Data;
using ProductImporter.Core.Text;
using Microsoft.Data.SqlClient;

namespace ProductImporter.Tests.Integration;

/// <summary>Repository tests against the CDNXL_TESTOWA_2014 database (write + restore state).</summary>
[Collection(DatabaseCollection.Name)]
public class RepositoryTests
{
    [Fact]
    public async Task Languages_dictionary_is_read()
    {
        TestDatabase db = TestDatabase.Require();
        IReadOnlyList<XlLanguage> languages = await new LanguageRepository(db.Factory).GetLanguagesAsync();
        Assert.Contains(languages, l => l.Id == 745 && l.Culture == "en-GB");
        Assert.Contains(languages, l => l.Culture == "uk-UA");
    }

    [Fact]
    public async Task Product_ids_are_found_by_code_case_insensitively()
    {
        TestDatabase db = TestDatabase.Require();
        (int gid, string code) = await ProductSnapshot.TestProductAsync(db);
        var repository = new ProductRepository(db.Factory, db.Options);

        Dictionary<string, int> ids = await repository.GetIdsByCodeAsync([code.ToLowerInvariant(), "DOES-NOT-EXIST-" + Guid.NewGuid().ToString("N")]);

        Assert.Single(ids);
        Assert.Equal(gid, ids[code]);
    }

    [Fact]
    public async Task Name_translations_are_inserted_then_updated_with_language_code_pages()
    {
        TestDatabase db = TestDatabase.Require();
        await using ProductSnapshot product = await ProductSnapshot.TakeAsync(db);
        var repository = new ProductRepository(db.Factory, db.Options);

        await repository.UpsertNameTranslationsAsync(product.Gid,
        [
            new NameTranslation(745, XlTextEncoding.EncodeForDatabase("Test chain wheel", 1252)),
            new NameTranslation(747, XlTextEncoding.EncodeForDatabase("зубчате колесо", 1251)),
        ]);
        await repository.UpsertNameTranslationsAsync(product.Gid, [new NameTranslation(747, XlTextEncoding.EncodeForDatabase("ланцюг", 1251))]);

        await using SqlConnection connection = await db.OpenAsync();
        var rows = (await connection.QueryAsync<(int Jezyk, byte[] Bytes)>(
            "select TLM_Jezyk, cast(TLM_Tekst as varbinary(2048)) from CDN.Tlumaczenia where TLM_Typ = 16 and TLM_Numer = @gid and TLM_Pole = 2 and TLM_Jezyk in (745, 747)",
            new { gid = product.Gid })).ToList();

        Assert.Equal(2, rows.Count); // the update did not duplicate the row
        Assert.Equal(Encoding.ASCII.GetBytes("Test chain wheel"), rows.Single(r => r.Jezyk == 745).Bytes);
        Assert.Equal(Encoding.GetEncoding(1251).GetBytes("ланцюг"), rows.Single(r => r.Jezyk == 747).Bytes); // the way XL stores it
    }

    [Fact]
    public async Task Descriptions_are_upserted_without_touching_unspecified_columns()
    {
        TestDatabase db = TestDatabase.Require();
        await using ProductSnapshot product = await ProductSnapshot.TakeAsync(db);
        var repository = new ProductRepository(db.Factory, db.Options);

        await repository.UpsertDescriptionsAsync(product.Gid, new ProductDescriptions("Krótki opis TEST", "Meta TEST", null));
        await repository.UpsertDescriptionsAsync(product.Gid, new ProductDescriptions(null, null, "Parametry TEST"));

        await using SqlConnection connection = await db.OpenAsync();
        var row = await connection.QuerySingleAsync<(string Krotki, string Meta, string Slowa)>(
            "select TPO_OpisKrotki, TPO_MetaOpis, TPO_SlowaKluczowe from CDN.TwrAplikacjeOpisy where TPO_ObiTyp = 16 and TPO_ObiNumer = @gid and TPO_JezykId = 0",
            new { gid = product.Gid });
        Assert.Equal(("Krótki opis TEST", "Meta TEST", "Parametry TEST"), row);
    }

    [Fact]
    public async Task Product_fields_are_updated_in_one_statement()
    {
        TestDatabase db = TestDatabase.Require();
        await using ProductSnapshot product = await ProductSnapshot.TakeAsync(db);
        var repository = new ProductRepository(db.Factory, db.Options);

        await repository.UpdateFieldsAsync(product.Gid, new ProductFieldUpdate
        {
            Name1 = "Nazwa1 TEST",
            Weight = 1.235m,
            Pcn = "84829900",
            CountryOfOrigin = "DE",
            EShop = true,
            InPriceList = false,
            Certificate = "CERT-TEST",
            VolumeLiters = 2.5m,
            VolumeUnit = "l",
        });

        await using SqlConnection connection = await db.OpenAsync();
        dynamic row = await connection.QuerySingleAsync(
            "select Twr_Nazwa1, Twr_Waga, Twr_WagaBrutto, Twr_WJm, Twr_PCN, Twr_KrajPoch, Twr_ESklep, Twr_WCenniku, Twr_Certyfikat, Twr_ObjetoscL, Twr_WymJm from CDN.TwrKarty where Twr_GIDNumer = @gid",
            new { gid = product.Gid });
        Assert.Equal("Nazwa1 TEST", (string)row.Twr_Nazwa1);
        Assert.Equal(1.235m, (decimal)row.Twr_Waga);
        Assert.Equal(1.235m, (decimal)row.Twr_WagaBrutto);
        Assert.Equal("Kg", ((string)row.Twr_WJm).Trim());
        Assert.Equal("DE", (string)row.Twr_KrajPoch);
        Assert.Equal(1, (int)(byte)row.Twr_ESklep);
        Assert.Equal(0, (int)(byte)row.Twr_WCenniku);
        Assert.Equal(2.5m, (decimal)row.Twr_ObjetoscL);
    }

    [Fact]
    public async Task Attribute_names_and_classes_are_loaded()
    {
        TestDatabase db = TestDatabase.Require();
        var repository = new AttributeRepository(db.Factory);
        IReadOnlyList<string> names = await repository.GetProductAttributeNamesAsync();
        Assert.NotEmpty(names);

        Dictionary<string, AttributeClass> classes = await repository.GetClassesAsync(names.Select(Core.Import.Attributes.AttributeImportService.ClassNameOf));
        Assert.NotEmpty(classes);

        // a class with a value list in CDN.AtrybutyWartosci has its allowed values loaded
        int listClassId = await db.ScalarAsync<int>("select top 1 AtW_AtKId from CDN.AtrybutyWartosci join CDN.AtrybutyKlasy on AtK_ID = AtW_AtKId where AtK_ZListy = 1 and AtK_Typ <> 1");
        Dictionary<string, AttributeClass> listClass = await repository.GetClassesAsync([await db.ScalarAsync<string>("select rtrim(AtK_Nazwa) from CDN.AtrybutyKlasy where AtK_ID = @id", new { id = listClassId })]);
        Assert.NotEmpty(Assert.Single(listClass.Values).AllowedValues);
    }

    [Fact]
    public async Task Photo_procedure_adds_attachment_and_duplicate_is_detected()
    {
        TestDatabase db = TestDatabase.Require();
        await using ProductSnapshot product = await ProductSnapshot.TakeAsync(db);
        var repository = new PhotoRepository(db.Factory);
        byte[] png = Png.Unique();
        int before = await product.PhotoCountAsync();

        var targets = new PhotoTargets(ForB2B: true, ForApi: false);
        Assert.False(await repository.ExistsAsync(product.Gid, png, targets));
        AddPhotoResult result = await repository.AddAsync(product.Gid, png, "png", targets, operatorIdent: string.Empty);

        Assert.True(result.Success, result.Describe());
        Assert.Equal(before + 1, await product.PhotoCountAsync());
        Assert.True(await repository.ExistsAsync(product.Gid, png, targets));
        Assert.False(await repository.ExistsAsync(product.Gid, png, new PhotoTargets(true, true))); // different flags = different photo

        // flags stored by the procedure: B2B -> PKPrawa, API -> eSklep (in DaneBinarne and DaneObiekty), without the "-bez-logo" suffix
        var flags = await (await db.OpenAsync()).QuerySingleAsync<(bool PkB, bool EsB, bool PkO, bool EsO, string Kod)>(
            "select cast(DAB_PKPrawa as bit), cast(DAB_eSklep as bit), cast(DAO_PKPrawa as bit), cast(DAO_eSklep as bit), DAB_Kod from CDN.DaneBinarne join CDN.DaneObiekty on DAO_DABId = DAB_ID where DAB_ID = @id",
            new { id = result.DabId });
        Assert.Equal((true, false, true, false), (flags.PkB, flags.EsB, flags.PkO, flags.EsO));
        Assert.DoesNotContain("bez-logo", flags.Kod, StringComparison.Ordinal);
        Assert.Equal(png.Length, await db.ScalarAsync<int>("select datalength(DAB_Dane) from CDN.DaneBinarne where DAB_ID = @id", new { id = result.DabId }));
        Assert.Equal("png", (await db.ScalarAsync<string>("select DAB_Rozszerzenie from CDN.DaneBinarne where DAB_ID = @id", new { id = result.DabId })).Trim());
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DatabaseCollection
{
    public const string Name = "Test database";
}
