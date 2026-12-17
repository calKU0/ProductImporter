using System.Net.Http.Headers;
using ProductImporter.Core.Configuration;
using Microsoft.Extensions.Options;

namespace ProductImporter.Core.Photos;

/// <summary>A downloaded photo (raw file bytes) with the extension detected from its content.</summary>
public sealed record DownloadedImage(byte[] Data, string Extension);

public interface IImageDownloader
{
    Task<DownloadedImage> DownloadAsync(string source, CancellationToken cancellationToken = default);
}

/// <summary>Downloads photos from http(s) addresses or file paths (local / UNC).</summary>
public sealed class ImageDownloader : IImageDownloader
{
    private readonly HttpClient _http;
    private readonly PhotoOptions _options;

    public ImageDownloader(HttpClient http, IOptions<ProductImporterOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _http = http;
        _options = options.Value.Photos;
    }

    private long MaxBytes => (long)_options.MaxSizeMb * 1024 * 1024;

    /// <summary>Validates the address/path (without downloading).</summary>
    public static bool TryValidateSource(string? source, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(source))
        {
            error = "empty photo address";
            return false;
        }

        if (Uri.TryCreate(source.Trim(), UriKind.Absolute, out Uri? uri))
        {
            if (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps || uri.IsFile)
            {
                return true;
            }

            error = $"unsupported protocol '{uri.Scheme}' (allowed: http, https, file path)";
            return false;
        }

        error = $"invalid photo address '{source}'";
        return false;
    }

    public async Task<DownloadedImage> DownloadAsync(string source, CancellationToken cancellationToken = default)
    {
        if (!TryValidateSource(source, out string error))
        {
            throw new ImageDownloadException(error);
        }

        var uri = new Uri(source.Trim(), UriKind.Absolute);
        byte[] data = uri.IsFile
            ? await ReadFileAsync(uri.LocalPath, cancellationToken).ConfigureAwait(false)
            : await ReadHttpAsync(uri, cancellationToken).ConfigureAwait(false);

        string? extension = ImageFormat.Detect(data);
        if (extension is null)
        {
            throw new ImageDownloadException("the file is not an image (supported: jpg, png, gif, webp, bmp, tiff)");
        }

        return new DownloadedImage(data, extension);
    }

    private async Task<byte[]> ReadFileAsync(string path, CancellationToken ct)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new ImageDownloadException($"file does not exist: {path}");
        }

        if (info.Length > MaxBytes)
        {
            throw new ImageDownloadException($"file larger than {_options.MaxSizeMb} MB");
        }

        return await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
    }

    private async Task<byte[]> ReadHttpAsync(Uri uri, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, _options.TimeoutSeconds)));

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("image/*"));
            using HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new ImageDownloadException($"server returned {(int)response.StatusCode} {response.ReasonPhrase}");
            }

            if (response.Content.Headers.ContentLength > MaxBytes)
            {
                throw new ImageDownloadException($"file larger than {_options.MaxSizeMb} MB");
            }

            await using Stream stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            byte[] chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, timeout.Token).ConfigureAwait(false)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > MaxBytes)
                {
                    throw new ImageDownloadException($"file larger than {_options.MaxSizeMb} MB");
                }
            }

            return buffer.ToArray();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ImageDownloadException($"download timed out ({_options.TimeoutSeconds} s)");
        }
        catch (HttpRequestException ex)
        {
            throw new ImageDownloadException("download error: " + ex.Message, ex);
        }
    }
}

/// <summary>Detects the image format from the file signature.</summary>
public static class ImageFormat
{
    public static string? Detect(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12)
        {
            return null;
        }

        if (data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
        {
            return "jpg";
        }

        if (data[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
        {
            return "png";
        }

        if (data[0] == 'G' && data[1] == 'I' && data[2] == 'F' && data[3] == '8')
        {
            return "gif";
        }

        if (data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F' && data[8] == 'W' && data[9] == 'E' && data[10] == 'B' && data[11] == 'P')
        {
            return "webp";
        }

        if (data[0] == 'B' && data[1] == 'M')
        {
            return "bmp";
        }

        if ((data[0] == 'I' && data[1] == 'I' && data[2] == 42 && data[3] == 0) || (data[0] == 'M' && data[1] == 'M' && data[2] == 0 && data[3] == 42))
        {
            return "tif";
        }

        return null;
    }
}

public sealed class ImageDownloadException : Exception
{
    public ImageDownloadException(string message)
        : base(message)
    {
    }

    public ImageDownloadException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ImageDownloadException()
    {
    }
}
