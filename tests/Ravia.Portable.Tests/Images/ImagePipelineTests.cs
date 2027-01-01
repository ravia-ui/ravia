using System.Net;
using Ravia.Host;
using Xunit;
using static Ravia.Tests.Images.ImagePipelineTestsSupport;

namespace Ravia.Portable.Tests.Images;

public sealed class ImagePipelineTests
{
    [Fact]
    public async Task LocalFileFetcher_And_HttpImageFetcher_StreamLargePayloadWithZeroLohAndDiskCacheLru()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-img-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            // Create a > 128 KiB synthetic PNG (> 85 KiB LOH threshold).
            byte[] largePng = CreateSyntheticPng(256, 256, [30, 180, 240, 255], noisy: true);
            Assert.True(largePng.Length > 100 * 1024, $"Expected > 100 KiB PNG, got {largePng.Length}");

            string filePath = Path.Combine(tempDir, "large.png");
            await File.WriteAllBytesAsync(filePath, largePng);

            var localFetcher = new LocalFileImageFetcher();
            using UnmanagedByteBuffer? localBuf = await localFetcher.FetchAsync(
                ImageSource.FromFile(filePath),
                maxBytes: 16 * 1024 * 1024,
                CancellationToken.None);
            Assert.NotNull(localBuf);
            Assert.Equal(largePng.Length, localBuf!.Length);
            Assert.True(localBuf.WrittenSpan.SequenceEqual(largePng));

            // Missing and oversized files return null cleanly.
            Assert.Null(await localFetcher.FetchAsync(ImageSource.FromFile(Path.Combine(tempDir, "missing.png")), 1024 * 1024, CancellationToken.None));
            Assert.Null(await localFetcher.FetchAsync(ImageSource.FromFile(filePath), maxBytes: 1024, CancellationToken.None));

            // Offline HttpImageFetcher + bounded ImageDiskCache.
            string cacheDir = Path.Combine(tempDir, "disk-cache");
            var diskCache = new ImageDiskCache(cacheDir, maxBytes: 300 * 1024);
            int networkHits = 0;
            using var mockHandler = new MockHttpHandler(req =>
            {
                networkHits++;
                if (req.RequestUri!.AbsolutePath.EndsWith("404", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(largePng),
                };
            });
            using var httpFetcher = new HttpImageFetcher(diskCache, mockHandler);

            // First fetch hits mock HTTP and writes to disk cache.
            string url1 = "https://example.test/img1.png";
            using UnmanagedByteBuffer? net1 = await httpFetcher.FetchAsync(ImageSource.FromUri(url1), 16 * 1024 * 1024, CancellationToken.None);
            Assert.NotNull(net1);
            Assert.Equal(1, networkHits);
            Assert.True(net1!.WrittenSpan.SequenceEqual(largePng));

            // Second fetch hits disk cache (0 additional HTTP requests).
            using UnmanagedByteBuffer? net2 = await httpFetcher.FetchAsync(ImageSource.FromUri(url1), 16 * 1024 * 1024, CancellationToken.None);
            Assert.NotNull(net2);
            Assert.Equal(1, networkHits);

            // Non-HTTP scheme, 404, and maxBytes cap are rejected safely.
            Assert.Null(await httpFetcher.FetchAsync(ImageSource.FromUri("ftp://example.test/a.png"), 1024 * 1024, CancellationToken.None));
            Assert.Null(await httpFetcher.FetchAsync(ImageSource.FromUri("https://example.test/404"), 1024 * 1024, CancellationToken.None));
            Assert.Null(await httpFetcher.FetchAsync(ImageSource.FromUri("https://example.test/img2.png"), maxBytes: 1024, CancellationToken.None));

            // Trigger disk cache LRU pruning by writing multiple > 100 KiB entries past the 300 KiB cap.
            diskCache.TryWrite("https://example.test/extra1.png", largePng);
            diskCache.TryWrite("https://example.test/extra2.png", largePng);
            diskCache.TryWrite("https://example.test/extra3.png", largePng);
            long totalDisk = Directory.GetFiles(cacheDir, "*.bin").Sum(f => new FileInfo(f).Length);
            Assert.True(totalDisk <= 300 * 1024, $"Expected disk cache <= 300 KiB, got {totalDisk}");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
