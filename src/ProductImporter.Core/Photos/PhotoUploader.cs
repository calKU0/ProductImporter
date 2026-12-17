using ProductImporter.Core.Configuration;
using ProductImporter.Core.Data;
using Microsoft.Extensions.Options;

namespace ProductImporter.Core.Photos;

/// <summary>Result of a photo download - an image or an error message.</summary>
public sealed record PhotoDownload(DownloadedImage? Image, string? Error);

/// <summary>Downloads photos (in parallel, with a limit) and saves them to the product using the XL procedure.</summary>
public sealed class PhotoUploader
{
    private readonly IImageDownloader _downloader;
    private readonly PhotoRepository _repository;
    private readonly PhotoOptions _options;

    public PhotoUploader(IImageDownloader downloader, PhotoRepository repository, IOptions<ProductImporterOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _downloader = downloader;
        _repository = repository;
        _options = options.Value.Photos;
    }

    /// <summary>
    /// Look-ahead-limited downloading: photos in row order, with at most a few in memory at once
    /// (downloading all of them up front ended in OutOfMemory in a 32-bit process with thousands of photos).
    /// </summary>
    public PhotoPrefetcher CreatePrefetcher(IEnumerable<string> sourcesInOrder, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sourcesInOrder);
        int parallel = Math.Max(1, _options.MaxParallelDownloads);
        var throttle = new SemaphoreSlim(parallel);
        return new PhotoPrefetcher(
            sourcesInOrder.Where(s => !string.IsNullOrWhiteSpace(s)).ToList(),
            window: parallel * 2,
            source => Task.Run(() => DownloadThrottledAsync(source, throttle, ct), ct));
    }

    /// <summary>Saves a downloaded photo. Returns null on success, "skipped..." if it already exists, or an error description.</summary>
    public async Task<PhotoSaveResult> SaveAsync(int productGid, PhotoDownload download, PhotoTargets targets, string operatorIdent, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(download);
        if (download.Image is null)
        {
            return PhotoSaveResult.Failed(download.Error ?? "photo was not downloaded");
        }

        if (await _repository.ExistsAsync(productGid, download.Image.Data, targets, ct))
        {
            return PhotoSaveResult.AlreadyExists;
        }

        AddPhotoResult result = await _repository.AddAsync(productGid, download.Image.Data, download.Image.Extension, targets, operatorIdent, ct);
        return result.Success ? PhotoSaveResult.Saved : PhotoSaveResult.Failed("procedure DodajZdjecieDoTowaru: " + result.Describe());
    }

    private async Task<PhotoDownload> DownloadThrottledAsync(string source, SemaphoreSlim throttle, CancellationToken ct)
    {
        await throttle.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            DownloadedImage image = await _downloader.DownloadAsync(source, ct).ConfigureAwait(false);
            return new PhotoDownload(image, null);
        }
        catch (ImageDownloadException ex)
        {
            return new PhotoDownload(null, ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new PhotoDownload(null, ex.Message);
        }
        finally
        {
            throttle.Release();
        }
    }
}

/// <summary>
/// Download queue with a look-ahead window. Photos are requested in import order; at most <c>window</c> photos are held in memory (downloading or downloaded,
/// but not yet saved). A downloaded photo is released once it has been taken.
/// </summary>
public sealed class PhotoPrefetcher
{
    private readonly IReadOnlyList<string> _sources;
    private readonly int _window;
    private readonly Func<string, Task<PhotoDownload>> _start;
    private readonly LinkedList<(string Source, Task<PhotoDownload> Task)> _inFlight = new();
    private int _next;

    public PhotoPrefetcher(IReadOnlyList<string> sourcesInOrder, int window, Func<string, Task<PhotoDownload>> start)
    {
        _sources = sourcesInOrder;
        _window = Math.Max(1, window);
        _start = start;
        Fill();
    }

    /// <summary>Number of photos currently held in memory (diagnostics/tests).</summary>
    public int InFlight => _inFlight.Count;

    /// <summary>Takes a photo (waits for the download). Skipped earlier queue entries are discarded.</summary>
    public async Task<PhotoDownload> TakeAsync(string source)
    {
        Task<PhotoDownload>? task = null;
        while (_inFlight.First is { } first)
        {
            _inFlight.RemoveFirst();
            if (string.Equals(first.Value.Source, source, StringComparison.Ordinal))
            {
                task = first.Value.Task;
                break;
            }

            // the entry before the requested one will no longer be taken (row skipped / error) - free the slot
        }

        if (task is null)
        {
            // the requested photo has not been ordered yet - skip the queue past it so skipped ones are not downloaded
            for (int i = _next; i < _sources.Count; i++)
            {
                if (string.Equals(_sources[i], source, StringComparison.Ordinal))
                {
                    _next = i + 1;
                    break;
                }
            }

            task = _start(source);
        }

        Fill();
        return await task;
    }

    private void Fill()
    {
        while (_inFlight.Count < _window && _next < _sources.Count)
        {
            string source = _sources[_next++];
            _inFlight.AddLast((source, _start(source)));
        }
    }
}

public enum PhotoSaveStatus
{
    Saved,
    AlreadyExists,
    Failed,
}

public sealed record PhotoSaveResult(PhotoSaveStatus Status, string? Error = null)
{
    public static readonly PhotoSaveResult Saved = new(PhotoSaveStatus.Saved);

    public static readonly PhotoSaveResult AlreadyExists = new(PhotoSaveStatus.AlreadyExists);

    public static PhotoSaveResult Failed(string error) => new(PhotoSaveStatus.Failed, error);
}
