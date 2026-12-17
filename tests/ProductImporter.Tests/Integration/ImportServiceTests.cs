using System.Text;
using Dapper;
using ProductImporter.Core.Data;
using ProductImporter.Core.Import;
using ProductImporter.Core.Import.Attributes;
using ProductImporter.Core.Import.Oem;
using ProductImporter.Core.Import.Photos;
using ProductImporter.Core.Import.Products;
using ProductImporter.Core.Photos;
using ProductImporter.Core.Xl;
using Microsoft.Data.SqlClient;
using F = ProductImporter.Core.Import.Products.ProductCardFields;

namespace ProductImporter.Tests.Integration;

/// <summary>Full import scenarios against the CDNXL_TESTOWA_2014 database (the XL API is replaced by a fake).</summary>
[Collection(DatabaseCollection.Name)]
public class ImportServiceTests
{
    private static Func<RowOutcome, ValueTask> Collect(List<RowOutcome> outcomes) => o =>
    {
        outcomes.Add(o);
        return ValueTask.CompletedTask;
    };

    private static PhotoUploader Uploader(TestDatabase db) =>
        new(new ImageDownloader(new HttpClient(), db.Options), new PhotoRepository(db.Factory), db.Options);

    [Fact]
    public async Task Product_card_import_saves_all_parts_and_validates_rows()
    {
        TestDatabase db = TestDatabase.Require();
        await using ProductSnapshot product = await ProductSnapshot.TakeAsync(db);
        string photoPath = Path.Combine(Path.GetTempPath(), $"ik_{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(photoPath, Png.Unique());

        var xl = new FakeXlApi { ProductGidToReturn = product.Gid };
        var service = new ProductCardImportService(xl, new ProductRepository(db.Factory, db.Options), new LanguageRepository(db.Factory), Uploader(db))
        {
            Settings = new ProductCardSettings { SupplierGid = 1 },
        };
        await service.InitializeAsync();

        string newCode = "TEST-IK-" + Guid.NewGuid().ToString("N")[..10];
        string[] keys = [F.Code, F.Name, F.Name1, F.Weight, F.ShortDescription, F.TranslationPrefix + "en", F.TranslationPrefix + "uk", F.PriceRetail, F.SupplierCode, F.PhotoKey(1)];
        var map = new ColumnMap(keys.Select((k, i) => new KeyValuePair<string, int>(k, i)));
        ProductCardRow[] rows =
        [
            new(0, 2, [newCode, "Koło zębate TEST", "Nazwa1 TEST", "1,5", "Opis krótki TEST", "Chain wheel", "зубчате колесо", "12,50", "DST-" + newCode, photoPath])
            {
                GroupPath = "TEST\\|GRUPA", EShop = true, InPriceList = true,
                Flags = new Dictionary<string, bool>
                {
                    [FieldFlag.RowKey(F.PhotoKey(1), PhotoFlags.B2B.Key)] = true,
                    [FieldFlag.RowKey(F.PhotoKey(1), PhotoFlags.Api.Key)] = false,
                },
            },
            new(1, 3, [product.Code, "Istniejący", "", "", "", "", "", "", "", ""]),
            new(2, 4, ["TEST-IK-BAD", "Zła waga", "", "abc", "", "", "", "", "", ""]),
        ];

        IReadOnlyList<string> mappingErrors = service.ValidateMapping(map);
        Assert.Empty(mappingErrors);

        var outcomes = new List<RowOutcome>();
        ImportSummary summary = await service.ImportAsync(rows, map, Collect(outcomes));

        try
        {
            RowOutcome ok = outcomes.Single(o => o.RowIndex == 0);
            Assert.True(ok.Status == RowStatus.Ok, ok.Message);
            Assert.Equal(RowStatus.Error, outcomes.Single(o => o.RowIndex == 1).Status); // product already exists
            Assert.Equal(RowStatus.Error, outcomes.Single(o => o.RowIndex == 2).Status); // invalid weight
            Assert.Equal((1, 2), (summary.Ok, summary.Errors));

            NewProduct created = Assert.Single(xl.CreatedProducts);
            Assert.Equal((newCode, "Koło zębate TEST", "TEST\\|GRUPA"), (created.Code, created.Name, created.GroupPath));
            Assert.Equal([(newCode, 4, "12,50")], xl.Prices);
            Assert.Equal("DST-" + newCode, Assert.Single(xl.Suppliers).SupplierProductCode);

            await using SqlConnection connection = await db.OpenAsync();
            dynamic card = await connection.QuerySingleAsync("select Twr_Nazwa1, Twr_Waga, Twr_ESklep, Twr_WCenniku from CDN.TwrKarty where Twr_GIDNumer = @gid", new { gid = product.Gid });
            Assert.Equal("Nazwa1 TEST", (string)card.Twr_Nazwa1);
            Assert.Equal(1.5m, (decimal)card.Twr_Waga);
            Assert.Equal(1, (int)(byte)card.Twr_ESklep);
            Assert.Equal(1, (int)(byte)card.Twr_WCenniku);

            Assert.Equal("Opis krótki TEST", await db.ScalarAsync<string>("select TPO_OpisKrotki from CDN.TwrAplikacjeOpisy where TPO_ObiTyp = 16 and TPO_ObiNumer = @gid and TPO_JezykId = 0", new { gid = product.Gid }));

            byte[] ukrainian = await db.ScalarAsync<byte[]>("select cast(TLM_Tekst as varbinary(2048)) from CDN.Tlumaczenia where TLM_Typ = 16 and TLM_Numer = @gid and TLM_Pole = 2 and TLM_Jezyk = 747", new { gid = product.Gid });
            Assert.Equal(Encoding.GetEncoding(1251).GetBytes("зубчате колесо"), ukrainian);
            Assert.Equal("Chain wheel", await db.ScalarAsync<string>("select TLM_Tekst from CDN.Tlumaczenia where TLM_Typ = 16 and TLM_Numer = @gid and TLM_Pole = 2 and TLM_Jezyk = 745", new { gid = product.Gid }));

            // checkboxes of the Photo 1 column: B2B checked, API unchecked
            Assert.Equal(1, await db.ScalarAsync<int>(
                "select count(*) from CDN.DaneObiekty o join CDN.DaneBinarne b on b.DAB_ID = o.DAO_DABId where o.DAO_ObiTyp = 16 and o.DAO_ObiNumer = @gid and datalength(b.DAB_Dane) = @len and b.DAB_PKPrawa = 1 and b.DAB_eSklep = 0",
                new { gid = product.Gid, len = new FileInfo(photoPath).Length }));
        }
        finally
        {
            File.Delete(photoPath);
        }
    }

    [Fact]
    public async Task Existing_photos_are_counted_and_deleted_before_import_when_requested()
    {
        TestDatabase db = TestDatabase.Require();

        // product without any photos - the test does not delete real data
        (int gid, string code) = await (await db.OpenAsync()).QueryFirstAsync<(int, string)>(
            "select top 1 Twr_GIDNumer, rtrim(Twr_Kod) from CDN.TwrKarty t where Twr_GIDTyp = 16 and not exists (select 1 from CDN.DaneObiekty o where o.DAO_ObiTyp = 16 and o.DAO_ObiNumer = t.Twr_GIDNumer) order by Twr_GIDNumer desc");
        var photos = new PhotoRepository(db.Factory);
        string photoPath = Path.Combine(Path.GetTempPath(), $"ik_{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(photoPath, Png.Unique());
        var service = new PhotoImportService(new FakeXlApi(), new ProductRepository(db.Factory, db.Options), Uploader(db), photos);
        var map = new ColumnMap([new(PhotoImportService.ProductCode, 0), new(PhotoImportService.PhotoKey(1), 1)]);
        ImportRow[] rows = [new(0, 2, [code, photoPath])];
        string countSql = "select count(*) from CDN.DaneObiekty where DAO_ObiTyp = 16 and DAO_ObiNumer = @gid";

        try
        {
            Assert.Equal(0, await service.CountProductsWithPhotosAsync(rows, map));
            AddPhotoResult old = await photos.AddAsync(gid, Png.Unique(), "png", new PhotoTargets(true, true), operatorIdent: string.Empty);
            Assert.True(old.Success);
            Assert.Equal(1, await service.CountProductsWithPhotosAsync(rows, map));

            // "No" - the new photo is added next to the existing one
            service.Settings = new PhotoImportSettings { DeleteExistingPhotos = false };
            await service.ImportAsync(rows, map, Collect([]));
            Assert.Equal(2, await db.ScalarAsync<int>(countSql, new { gid }));

            // "Yes" - old photos are deleted, only the new one remains
            await File.WriteAllBytesAsync(photoPath, Png.Unique());
            service.Settings = new PhotoImportSettings { DeleteExistingPhotos = true };
            var outcomes = new List<RowOutcome>();
            await service.ImportAsync(rows, map, Collect(outcomes));
            Assert.Equal(RowStatus.Ok, outcomes.Single().Status);
            Assert.Equal(1, await db.ScalarAsync<int>(countSql, new { gid }));
            Assert.Equal(0, await db.ScalarAsync<int>("select count(*) from CDN.DaneBinarne where DAB_ID = @id", new { id = old.DabId }));
        }
        finally
        {
            File.Delete(photoPath);
            await using SqlConnection connection = await db.OpenAsync();
            await ProductSnapshot.DeletePhotosAsync(connection, (await connection.QueryAsync<int>("select DAO_DABId from CDN.DaneObiekty where DAO_ObiTyp = 16 and DAO_ObiNumer = @gid", new { gid })).ToList());
        }
    }

    [Fact]
    public async Task Translation_fields_are_offered_only_for_languages_defined_in_xl()
    {
        TestDatabase db = TestDatabase.Require();
        var service = new ProductCardImportService(new FakeXlApi(), new ProductRepository(db.Factory, db.Options), new LanguageRepository(db.Factory), Uploader(db));
        await service.InitializeAsync();

        Assert.Contains(service.Fields, f => f.Key == F.TranslationPrefix + "en");
        Assert.DoesNotContain(service.Fields, f => f.Key == F.TranslationPrefix + "da"); // no Danish in the test database
        Assert.DoesNotContain(service.Fields, f => f.Key == F.TranslationPrefix + "nl");
    }

    [Fact]
    public async Task Product_card_mapping_requires_supplier_and_known_languages()
    {
        TestDatabase db = TestDatabase.Require();
        var service = new ProductCardImportService(new FakeXlApi(), new ProductRepository(db.Factory, db.Options), new LanguageRepository(db.Factory), Uploader(db));
        await service.InitializeAsync();

        var map = new ColumnMap([new(F.Code, 0), new(F.Name, 1), new(F.SupplierCode, 2), new(F.TranslationPrefix + "da", 3)]);
        IReadOnlyList<string> errors = service.ValidateMapping(map);

        Assert.Contains(errors, e => e.Contains("supplier", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("DA", StringComparison.Ordinal)); // no Danish in the test database dictionary
    }

    [Fact]
    public async Task Attribute_import_skips_empty_cells_and_updates_existing_values()
    {
        TestDatabase db = TestDatabase.Require();
        await using SqlConnection connection = await db.OpenAsync();

        // product with an existing text attribute (not list-based)
        var existing = await connection.QueryFirstAsync<(int Gid, string Code, int ClassId, string ClassName, string Value)>(
            """
            select top 1 a.Atr_ObiNumer, rtrim(t.Twr_Kod), k.AtK_ID, rtrim(k.AtK_Nazwa), a.Atr_Wartosc
            from CDN.Atrybuty a
            join CDN.AtrybutyKlasy k on k.AtK_ID = a.Atr_AtkId
            join CDN.TwrKarty t on t.Twr_GIDNumer = a.Atr_ObiNumer
            where a.Atr_ObiTyp = 16 and k.AtK_Typ <> 1 and k.AtK_ZListy = 0 and k.AtK_Format like '@s%'
              and (select count(*) from CDN.AtrybutyKlasy k2 where k2.AtK_Nazwa = k.AtK_Nazwa) = 1
            order by a.Atr_ObiNumer desc
            """);

        // a class this product does not have - its cell will be empty
        string emptyClass = await connection.QueryFirstAsync<string>(
            "select top 1 rtrim(AtK_Nazwa) from CDN.AtrybutyKlasy k where AtK_Typ <> 1 and AtK_ZListy = 0 and not exists (select 1 from CDN.Atrybuty a where a.Atr_ObiTyp = 16 and a.Atr_ObiNumer = @gid and a.Atr_AtkId = k.AtK_ID)",
            new { gid = existing.Gid });

        var xl = new FakeXlApi();
        var service = new AttributeImportService(xl, new AttributeRepository(db.Factory), new ProductRepository(db.Factory, db.Options));
        var map = new ColumnMap(
        [
            new(AttributeImportService.ProductCodeKey, 0),
            new(AttributeImportService.AttributePrefix + existing.ClassName, 1),
            new(AttributeImportService.AttributePrefix + emptyClass, 2),
        ]);
        string newValue = "TEST " + Guid.NewGuid().ToString("N")[..8];
        ImportRow[] rows =
        [
            new(0, 2, [existing.Code, newValue, "   "]),
            new(1, 3, [existing.Code, "", ""]),
        ];

        try
        {
            var outcomes = new List<RowOutcome>();
            await service.ImportAsync(rows, map, Collect(outcomes));

            Assert.Empty(xl.Attributes); // empty cell = no attribute added with an empty value
            RowOutcome first = outcomes.Single(o => o.RowIndex == 0);
            Assert.Equal(RowStatus.Ok, first.Status);
            Assert.Equal(CellStatus.Ok, first.Cells[1]);
            Assert.Equal(CellStatus.Skipped, first.Cells[2]);
            Assert.Equal(RowStatus.Skipped, outcomes.Single(o => o.RowIndex == 1).Status);
            Assert.Equal(newValue, (await db.ScalarAsync<string>("select Atr_Wartosc from CDN.Atrybuty where Atr_ObiTyp = 16 and Atr_ObiNumer = @gid and Atr_AtkId = @cls", new { gid = existing.Gid, cls = existing.ClassId })).TrimEnd());

            // re-importing the same values - no change
            outcomes.Clear();
            await service.ImportAsync(rows.Take(1).ToArray(), map, Collect(outcomes));
            Assert.Equal(RowStatus.Skipped, outcomes.Single().Status);
        }
        finally
        {
            await db.ExecuteAsync(
                "update CDN.Atrybuty set Atr_Wartosc = @value where Atr_ObiTyp = 16 and Atr_ObiNumer = @gid and Atr_AtkId = @cls",
                new { value = existing.Value, gid = existing.Gid, cls = existing.ClassId });
        }
    }

    [Fact]
    public async Task Attribute_import_adds_new_attribute_through_xl_api()
    {
        TestDatabase db = TestDatabase.Require();
        await using SqlConnection connection = await db.OpenAsync();
        (int gid, string code) = await ProductSnapshot.TestProductAsync(db);
        string className = await connection.QueryFirstAsync<string>(
            "select top 1 rtrim(AtK_Nazwa) from CDN.AtrybutyKlasy k where AtK_Typ = 1 and not exists (select 1 from CDN.Atrybuty a where a.Atr_ObiTyp = 16 and a.Atr_ObiNumer = @gid and a.Atr_AtkId = k.AtK_ID)",
            new { gid });

        var xl = new FakeXlApi();
        var service = new AttributeImportService(xl, new AttributeRepository(db.Factory), new ProductRepository(db.Factory, db.Options));
        var map = new ColumnMap([new(AttributeImportService.ProductCodeKey, 0), new(AttributeImportService.AttributePrefix + className, 1)]);

        var outcomes = new List<RowOutcome>();
        await service.ImportAsync([new ImportRow(0, 2, [code, "1"])], map, Collect(outcomes));

        Assert.Equal(RowStatus.Ok, outcomes.Single().Status);
        Assert.Equal((gid, className, "TAK"), Assert.Single(xl.Attributes)); // flag 1 -> TAK (database value, intentionally Polish)
    }

    [Fact]
    public async Task Oem_import_inserts_link_and_skips_duplicates()
    {
        TestDatabase db = TestDatabase.Require();
        (int gid, string code) = await ProductSnapshot.TestProductAsync(db);
        string oem = "TESTIK" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        var service = new OemImportService(new OemRepository(db.Factory), new ProductRepository(db.Factory, db.Options), new ContractorRepository(db.Factory));
        var map = new ColumnMap([new(OemImportService.ProductCode, 0), new(OemImportService.OemCode, 1)]);
        var flags = new Dictionary<string, bool>
        {
            [FieldFlag.RowKey(OemImportService.OemCode, OemImportService.ShowInB2B.Key)] = true,
            [FieldFlag.RowKey(OemImportService.OemCode, OemImportService.SearchInB2B.Key)] = true,
        };
        ImportRow[] rows =
        [
            new(0, 2, [code, oem]) { Flags = flags },
            new(1, 3, [code, oem]),                // duplicate in the file
            new(2, 4, ["MISSING-" + oem, oem]),     // product not found
        ];

        try
        {
            var outcomes = new List<RowOutcome>();
            await service.ImportAsync(rows, map, Collect(outcomes));

            Assert.Equal(RowStatus.Ok, outcomes.Single(o => o.RowIndex == 0).Status);
            Assert.Equal(RowStatus.Skipped, outcomes.Single(o => o.RowIndex == 1).Status);
            Assert.Equal(RowStatus.Error, outcomes.Single(o => o.RowIndex == 2).Status);

            var saved = await (await db.OpenAsync()).QuerySingleAsync<(int Twr, int? Knt, byte Szukaj, byte Pokaz)>(
                "select TKO_TwrNumer, TKO_KntNumer, TKO_SzukajB2B, TKO_PokazB2B from dbo.TwrKodyOem where TKO_Oem = @oem", new { oem });
            Assert.Equal((gid, (int?)null, (byte)1, (byte)1), saved);

            // re-import - already exists
            outcomes.Clear();
            await service.ImportAsync(rows.Take(1).ToArray(), map, Collect(outcomes));
            Assert.Equal(RowStatus.Skipped, outcomes.Single().Status);
            Assert.Equal(1, await db.ScalarAsync<int>("select count(*) from dbo.TwrKodyOem where TKO_Oem = @oem", new { oem }));
        }
        finally
        {
            await db.ExecuteAsync("delete from dbo.TwrKodyOem where TKO_Oem = @oem", new { oem });
        }
    }

    [Fact]
    public async Task Photo_import_saves_several_photo_columns_with_their_own_flags()
    {
        TestDatabase db = TestDatabase.Require();
        await using ProductSnapshot product = await ProductSnapshot.TakeAsync(db);
        string first = Path.Combine(Path.GetTempPath(), $"ik_{Guid.NewGuid():N}.png");
        string second = Path.Combine(Path.GetTempPath(), $"ik_{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(first, Png.Unique());
        await File.WriteAllBytesAsync(second, Png.Unique());

        var service = new PhotoImportService(new FakeXlApi(), new ProductRepository(db.Factory, db.Options), Uploader(db), new PhotoRepository(db.Factory));
        var map = new ColumnMap([new(PhotoImportService.ProductCode, 0), new(PhotoImportService.PhotoKey(1), 1), new(PhotoImportService.PhotoKey(2), 2)]);
        var flags = new Dictionary<string, bool>
        {
            [FieldFlag.RowKey(PhotoImportService.PhotoKey(2), PhotoFlags.B2B.Key)] = false, // photo 2 for API only
        };

        try
        {
            var outcomes = new List<RowOutcome>();
            await service.ImportAsync([new ImportRow(0, 2, [product.Code, first, second]) { Flags = flags }], map, Collect(outcomes));

            Assert.True(outcomes.Single().Status == RowStatus.Ok, outcomes.Single().Message);
            var saved = (await (await db.OpenAsync()).QueryAsync<(long Size, bool B2B, bool Api)>(
                "select datalength(b.DAB_Dane), cast(b.DAB_PKPrawa as bit), cast(b.DAB_eSklep as bit) from CDN.DaneObiekty o join CDN.DaneBinarne b on b.DAB_ID = o.DAO_DABId where o.DAO_ObiTyp = 16 and o.DAO_ObiNumer = @gid and datalength(b.DAB_Dane) in @sizes",
                new { gid = product.Gid, sizes = new[] { new FileInfo(first).Length, new FileInfo(second).Length } })).ToList();
            Assert.Contains(saved, s => s.Size == new FileInfo(first).Length && s.B2B && s.Api);
            Assert.Contains(saved, s => s.Size == new FileInfo(second).Length && !s.B2B && s.Api);
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
    }

    [Fact]
    public async Task Photo_import_adds_photo_and_skips_identical_one()
    {
        TestDatabase db = TestDatabase.Require();
        await using ProductSnapshot product = await ProductSnapshot.TakeAsync(db);
        string photoPath = Path.Combine(Path.GetTempPath(), $"ik_{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(photoPath, Png.Unique());

        var service = new PhotoImportService(new FakeXlApi(), new ProductRepository(db.Factory, db.Options), Uploader(db), new PhotoRepository(db.Factory));
        var map = new ColumnMap([new(PhotoImportService.ProductCode, 0), new(PhotoImportService.PhotoKey(1), 1)]);
        ImportRow[] rows =
        [
            new(0, 2, [product.Code, photoPath]),
            new(1, 3, ["NO-SUCH-CODE", photoPath]),
            new(2, 4, [product.Code, "ftp://bad/address.jpg"]),
        ];

        try
        {
            int before = await product.PhotoCountAsync();
            var outcomes = new List<RowOutcome>();
            await service.ImportAsync(rows, map, Collect(outcomes));

            RowOutcome first = outcomes.Single(o => o.RowIndex == 0);
            Assert.True(first.Status == RowStatus.Ok, first.Message);
            Assert.Equal(RowStatus.Error, outcomes.Single(o => o.RowIndex == 1).Status);
            Assert.Equal(RowStatus.Error, outcomes.Single(o => o.RowIndex == 2).Status);
            Assert.Equal(before + 1, await product.PhotoCountAsync());

            outcomes.Clear();
            await service.ImportAsync(rows.Take(1).ToArray(), map, Collect(outcomes));
            Assert.Equal(RowStatus.Skipped, outcomes.Single().Status); // an identical photo already exists
            Assert.Equal(before + 1, await product.PhotoCountAsync());
        }
        finally
        {
            File.Delete(photoPath);
        }
    }
}
