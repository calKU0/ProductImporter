using System.Net;
using System.Net.Http;
using ProductImporter.App.Services;
using ProductImporter.App.ViewModels;
using ProductImporter.App.ViewModels.Import;
using ProductImporter.App.Views;
using ProductImporter.App.Views.Pages;
using ProductImporter.App.Xl;
using ProductImporter.Core.Configuration;
using ProductImporter.Core.Data;
using ProductImporter.Core.Import.Attributes;
using ProductImporter.Core.Import.Oem;
using ProductImporter.Core.Import.Photos;
using ProductImporter.Core.Import.Products;
using ProductImporter.Core.Photos;
using ProductImporter.Core.Xl;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui;

namespace ProductImporter.App;

/// <summary>Dependency registration (DI).</summary>
internal static class CompositionRoot
{
    public static ServiceProvider Build(IConfiguration configuration, XlSession session, DatabaseOptions database)
    {
        var services = new ServiceCollection();
        services.Configure<ProductImporterOptions>(configuration.GetSection(ProductImporterOptions.SectionName));

        // XL session and database
        services.AddSingleton(session);
        services.AddSingleton(new SessionInfo(
            string.IsNullOrWhiteSpace(database.DatabaseOverride) ? session.Database : database.DatabaseOverride,
            session.Server,
            session.OperatorIdent));
        services.AddSingleton<IDbConnectionFactory>(new SqlConnectionFactory(
            SqlConnectionFactory.BuildConnectionString(database.ConnectionString, session.Database, database.DatabaseOverride)));
        services.AddSingleton<IXlApi, CdnXlApi>();
        services.AddSingleton<XlDialogs>();

        // data access
        services.AddSingleton<ProductRepository>();
        services.AddSingleton<AttributeRepository>();
        services.AddSingleton<OemRepository>();
        services.AddSingleton<ContractorRepository>();
        services.AddSingleton<LanguageRepository>();
        services.AddSingleton<PhotoRepository>();

        // photos - a single HttpClient for the whole application
        services.AddSingleton(_ => CreateHttpClient());
        services.AddSingleton<IImageDownloader, ImageDownloader>();
        services.AddSingleton<PhotoUploader>();

        // imports
        services.AddSingleton<ProductCardImportService>();
        services.AddSingleton<AttributeImportService>();
        services.AddSingleton<OemImportService>();
        services.AddSingleton<PhotoImportService>();

        // UI
        services.AddSingleton<ISnackbarService, SnackbarService>();
        services.AddSingleton<IUserDialogs, UserDialogs>();
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<MainWindow>();
        services.AddSingleton<ProductCardsViewModel>();
        services.AddSingleton<AttributesViewModel>();
        services.AddSingleton<OemViewModel>();
        services.AddSingleton<PhotosViewModel>();
        services.AddSingleton<ProductCardsPage>();
        services.AddSingleton<AttributesPage>();
        services.AddSingleton<OemPage>();
        services.AddSingleton<PhotosPage>();

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    /// <summary>Quick SQL connection check at startup (a readable error instead of a failure during the first import).</summary>
    public static async Task VerifyDatabaseAsync(IServiceProvider services)
    {
        IDbConnectionFactory factory = services.GetRequiredService<IDbConnectionFactory>();
        await using SqlConnection connection = await factory.OpenAsync();
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            MaxConnectionsPerServer = 8,
        };

        var client = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan }; // per-request timeout is handled in ImageDownloader
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ProductImporter/2.0");
        return client;
    }
}
