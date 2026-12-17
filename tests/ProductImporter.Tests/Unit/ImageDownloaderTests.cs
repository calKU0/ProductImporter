using System.Net;
using System.Net.Sockets;
using System.Text;
using ProductImporter.Core.Configuration;
using ProductImporter.Core.Photos;
using ProductImporter.Tests.Integration;
using Microsoft.Extensions.Options;

namespace ProductImporter.Tests.Unit;

/// <summary>Photo download over HTTP - a minimal local server (no internet needed).</summary>
public sealed class ImageDownloaderTests : IAsyncLifetime
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Dictionary<string, (int Status, string ContentType, byte[] Body)> _routes = [];
    private readonly CancellationTokenSource _stop = new();
    private Task? _serverLoop;

    private string BaseUrl => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    public ValueTask InitializeAsync()
    {
        _listener.Start();
        _serverLoop = Task.Run(ServeAsync);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        if (_serverLoop is not null)
        {
            await Task.WhenAny(_serverLoop, Task.Delay(1000));
        }

        _stop.Dispose();
    }

    [Fact]
    public async Task Downloads_image_and_detects_extension()
    {
        byte[] png = Png.Unique();
        _routes["/a"] = (200, "image/png", png);

        DownloadedImage image = await Downloader().DownloadAsync(BaseUrl + "/a", TestContext.Current.CancellationToken);

        Assert.Equal("png", image.Extension);
        Assert.Equal(png, image.Data);
    }

    [Fact]
    public async Task Http_error_is_reported()
    {
        var ex = await Assert.ThrowsAsync<ImageDownloadException>(() => Downloader().DownloadAsync(BaseUrl + "/missing", TestContext.Current.CancellationToken));
        Assert.Contains("404", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Non_image_content_is_rejected()
    {
        _routes["/html"] = (200, "text/html", Encoding.UTF8.GetBytes("<html><body>No photo here</body></html>"));
        var ex = await Assert.ThrowsAsync<ImageDownloadException>(() => Downloader().DownloadAsync(BaseUrl + "/html", TestContext.Current.CancellationToken));
        Assert.Contains("is not an image", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Too_large_file_is_rejected()
    {
        _routes["/big"] = (200, "image/jpeg", new byte[2 * 1024 * 1024]);
        var options = Options.Create(new ProductImporterOptions { Photos = new PhotoOptions { MaxSizeMb = 1 } });
        var downloader = new ImageDownloader(new HttpClient(), options);
        var ex = await Assert.ThrowsAsync<ImageDownloadException>(() => downloader.DownloadAsync(BaseUrl + "/big", TestContext.Current.CancellationToken));
        Assert.Contains("larger than", ex.Message, StringComparison.Ordinal);
    }

    private static ImageDownloader Downloader() => new(new HttpClient(), Options.Create(new ProductImporterOptions()));

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }

            using (client)
            {
                NetworkStream stream = client.GetStream();
                var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                string requestLine = await reader.ReadLineAsync() ?? string.Empty;
                while (!string.IsNullOrEmpty(await reader.ReadLineAsync()))
                {
                    // request headers - skipped
                }

                string path = requestLine.Split(' ').ElementAtOrDefault(1) ?? "/";
                (int status, string contentType, byte[] body) = _routes.TryGetValue(path, out var route)
                    ? route
                    : (404, "text/plain", Encoding.ASCII.GetBytes("not found"));
                string header = $"HTTP/1.1 {status} {(status == 200 ? "OK" : "Not Found")}\r\nContent-Type: {contentType}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(header));
                await stream.WriteAsync(body);
                await stream.FlushAsync();
            }
        }
    }
}
