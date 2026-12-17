using cdn_api;

namespace ProductImporter.App.Xl;

/// <summary>Comarch ERP XL API session. Login and API calls must happen on the UI thread.</summary>
public sealed class XlSession : IDisposable
{
    private bool _disposed;

    private XlSession(int sessionId, int apiVersion, string database, string server, string operatorIdent)
    {
        SessionId = sessionId;
        ApiVersion = apiVersion;
        Database = database;
        Server = server;
        OperatorIdent = operatorIdent;
    }

    public int SessionId { get; }

    public int ApiVersion { get; }

    /// <summary>SQL database the XL login connected to.</summary>
    public string Database { get; }

    public string Server { get; }

    public string OperatorIdent { get; }

    /// <summary>
    /// Logs in to XL (XL login window). Throws <see cref="XlLoginException"/> with a readable message.
    /// </summary>
    public static XlSession Login(XlOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        XlNativeLibrary.EnsureOnPath(options.InstallPath);

        int version = options.ApiVersion;
        int versionResult;
        try
        {
            versionResult = cdn_api.cdn_api.XLSprawdzWersje(ref version);
        }
        catch (DllNotFoundException ex)
        {
            throw new XlLoginException("cdn_api.dll library not found. Install the Comarch ERP XL client or set Xl:InstallPath in appsettings.json.", ex);
        }

        if (versionResult != 0)
        {
            throw new XlLoginException($"API version {options.ApiVersion} is not supported by the installed XL.");
        }

        var loginInfo = new XLLoginInfo_20231
        {
            Wersja = options.ApiVersion,
            ProgramID = options.ProgramId,
            Winieta = -1,
        };

        int sessionId = 0;
        int loginResult = cdn_api.cdn_api.XLLogin(loginInfo, ref sessionId);
        if (loginResult != 0 || string.IsNullOrWhiteSpace(loginInfo.Baza))
        {
            if (sessionId != 0)
            {
                _ = cdn_api.cdn_api.XLLogout(sessionId);
            }

            throw new XlLoginException(loginResult == 0 ? "Not logged in to XL." : $"XL login error (code {loginResult}).");
        }

        var connectionInfo = new XLPolaczenieInfo_20231 { Wersja = options.ApiVersion };
        int connectionResult = cdn_api.cdn_api.XLPolaczenie(connectionInfo);
        string database = connectionResult == 0 && !string.IsNullOrWhiteSpace(connectionInfo.Baza) ? connectionInfo.Baza : loginInfo.Baza;
        string server = connectionResult == 0 ? connectionInfo.Serwer ?? string.Empty : string.Empty;
        string operatorIdent = !string.IsNullOrWhiteSpace(loginInfo.OpeIdent) ? loginInfo.OpeIdent.Trim() : options.OperatorIdent?.Trim() ?? string.Empty;

        return new XlSession(sessionId, options.ApiVersion, database, server, operatorIdent);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _ = cdn_api.cdn_api.XLLogout(SessionId);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or SEHException)
        {
            // logout on shutdown - do not block closing the program
        }
    }
}

public sealed class XlLoginException : Exception
{
    public XlLoginException(string message)
        : base(message)
    {
    }

    public XlLoginException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public XlLoginException()
    {
    }
}
