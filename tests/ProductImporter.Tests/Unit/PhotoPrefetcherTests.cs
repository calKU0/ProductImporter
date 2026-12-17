using ProductImporter.Core.Photos;

namespace ProductImporter.Tests.Unit;

public class PhotoPrefetcherTests
{
    private static (PhotoPrefetcher Prefetcher, List<string> Started) Create(int count, int window)
    {
        var started = new List<string>();
        var sources = Enumerable.Range(1, count).Select(i => $"u{i}").ToList();
        var prefetcher = new PhotoPrefetcher(sources, window, s =>
        {
            started.Add(s);
            return Task.FromResult(new PhotoDownload(new DownloadedImage([1, 2, 3], "jpg"), null));
        });
        return (prefetcher, started);
    }

    [Fact]
    public async Task Never_holds_more_than_window_downloads()
    {
        (PhotoPrefetcher prefetcher, List<string> started) = Create(count: 1000, window: 8);
        Assert.Equal(8, started.Count); // only the window at start, not the whole file

        for (int i = 1; i <= 1000; i++)
        {
            PhotoDownload download = await prefetcher.TakeAsync($"u{i}");
            Assert.NotNull(download.Image);
            Assert.True(prefetcher.InFlight <= 8);
        }

        Assert.Equal(1000, started.Count); // every photo downloaded exactly once
        Assert.Equal(0, prefetcher.InFlight);
    }

    [Fact]
    public async Task Skipped_items_are_released_and_not_downloaded_twice()
    {
        (PhotoPrefetcher prefetcher, List<string> started) = Create(count: 50, window: 4);

        await prefetcher.TakeAsync("u1");
        await prefetcher.TakeAsync("u3"); // u2 skipped (e.g. a row with an error) - released from the queue
        await prefetcher.TakeAsync("u30"); // jump beyond the window - the queue moves ahead

        Assert.True(prefetcher.InFlight <= 4);
        Assert.Equal(started.Count, started.Distinct().Count());
        Assert.DoesNotContain("u20", started); // items between u7 and u29 are not downloaded
    }
}
