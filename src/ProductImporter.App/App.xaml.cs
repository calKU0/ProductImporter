using System.Windows;
using System.Windows.Threading;
using ProductImporter.App.Xl;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui.Appearance;

namespace ProductImporter.App;

public partial class App : Application
{
    private ServiceProvider? _services;
    private XlSession? _session;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => ErrorLog.Write(args.ExceptionObject as Exception);
        ApplicationThemeManager.Apply(ApplicationTheme.Dark); // the application only supports the dark theme

        try
        {
            IConfiguration configuration = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: false)
                .AddJsonFile("appsettings.local.json", optional: true)
                .AddEnvironmentVariables("PRODUCTIMPORTER_")
                .Build();

            var xlOptions = configuration.GetSection(XlOptions.SectionName).Get<XlOptions>() ?? new XlOptions();
            var dbOptions = configuration.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>() ?? new DatabaseOptions();
            if (string.IsNullOrWhiteSpace(dbOptions.ConnectionString))
            {
                Fail("SQL connection is not configured (Database:ConnectionString).\n\nFill in appsettings.local.json next to ProductImporter.exe (see appsettings.local.example.json for a template).");
                return;
            }

            // XL login on the UI thread - API calls must come from the same thread
            _session = XlSession.Login(xlOptions);
            _services = CompositionRoot.Build(configuration, _session, dbOptions);
            await CompositionRoot.VerifyDatabaseAsync(_services);
            if (Dispatcher.HasShutdownStarted)
            {
                return;
            }

            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow = _services.GetRequiredService<Views.MainWindow>();
            MainWindow.Show();
        }
        catch (XlLoginException ex)
        {
            Fail(ex.Message);
        }
        catch (Exception ex) when (ex is Microsoft.Data.SqlClient.SqlException or InvalidOperationException)
        {
            ErrorLog.Write(ex);
            Fail("Could not connect to the database:\n" + ex.Message);
        }
        catch (Exception ex)
        {
            // e.g. a corrupted appsettings.json - without a main window the process would stay in the background
            string? log = ErrorLog.Write(ex);
            Fail("Could not start the application:\n" + ex.Message + (log is null ? string.Empty : $"\n\nDetails: {log}"));
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        _session?.Dispose(); // log out of XL
        base.OnExit(e);
    }

    private void Fail(string message)
    {
        System.Windows.MessageBox.Show(message, "Product Importer", MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown(1);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        string? logPath = ErrorLog.Write(e.Exception);
        System.Windows.MessageBox.Show(
            $"An unexpected error occurred:\n{e.Exception.Message}" + (logPath is null ? string.Empty : $"\n\nDetails: {logPath}"),
            "Product Importer",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
