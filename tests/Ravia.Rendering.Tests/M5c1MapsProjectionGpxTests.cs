using System.Net;
using Ravia.Gpu;
using Ravia.Maps;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class M5c1MapsProjectionGpxTests
{
    [Fact]
    public async Task DiskAndMemoryTileCaches_HttpRetinaTemplates_MagicGuard_AndProceduralNativeDecode()
    {
        // 1. ProceduralMapTileSource generates valid multi-block RGB8 PNGs decoded natively by RaviaGpuContext.
        ProceduralMapTileSource lightProc = MapTileSources.CreateProcedural(darkTheme: false);
        ProceduralMapTileSource darkProc = MapTileSources.CreateProcedural(darkTheme: true);
        var sampleKey = new MapTileKey(11, 1069, 722, 1);

        using UnmanagedByteBuffer? lightPng = lightProc.TryFetchTileSync(sampleKey);
        using UnmanagedByteBuffer? darkPng = darkProc.TryFetchTileSync(sampleKey);
        Assert.NotNull(lightPng);
        Assert.NotNull(darkPng);
        Assert.True(HttpMapTileSource.HasValidRasterImageMagic(lightPng.WrittenSpan));
        Assert.True(HttpMapTileSource.HasValidRasterImageMagic(darkPng.WrittenSpan));

        using (var gpu = new RaviaGpuContext())
        {
            Assert.True(gpu.TryDecodeOffThread(lightPng.WrittenSpan, 256, out nint ptr, out DecodedImageMetadata meta));
            Assert.Equal(256u, meta.NaturalWidth);
            Assert.Equal(256u, meta.NaturalHeight);
            gpu.FreeDecoded(ptr);
        }

        // 2. DiskMapTileCache: path traversal sanitization, atomic write/read sync+async, and LRU budget pruning.
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-maps-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var disk = new DiskMapTileCache(tempDir, maxBytes: 300 * 1024);
            string unsafePath = disk.GetTilePath("../../etc/passwd", sampleKey);
            Assert.StartsWith(Path.GetFullPath(tempDir), Path.GetFullPath(unsafePath), StringComparison.Ordinal);

            disk.TryWrite("spotgide", sampleKey, lightPng.WrittenSpan);
            using (UnmanagedByteBuffer? syncHit = disk.TryReadSync("spotgide", sampleKey, 4 * 1024 * 1024))
            {
                Assert.NotNull(syncHit);
                Assert.Equal(lightPng.Length, syncHit.Length);
            }

            using (UnmanagedByteBuffer? asyncHit = await disk.TryReadAsync("spotgide", sampleKey, 4 * 1024 * 1024, CancellationToken.None))
            {
                Assert.NotNull(asyncHit);
                Assert.Equal(lightPng.Length, asyncHit.Length);
            }

            // Write a second ~197 KiB tile (> 300 KiB combined) -> oldest must be evicted by LRU prune.
            var key2 = new MapTileKey(11, 1070, 722, 1);
            await Task.Delay(25);
            disk.TryWrite("spotgide", key2, darkPng.WrittenSpan);
            string[] remaining = Directory.GetFiles(tempDir, "*.tile", SearchOption.AllDirectories);
            Assert.Single(remaining);
            using UnmanagedByteBuffer? key2Hit = disk.TryReadSync("spotgide", key2, 4 * 1024 * 1024);
            Assert.NotNull(key2Hit);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        // 3. MemoryMapTileCache LRU eviction + clear.
        using var memCache = new MemoryMapTileCache(maxBytes: 250 * 1024);
        memCache.TryWrite("spotgide", sampleKey, lightPng.WrittenSpan);
        Assert.Equal(1, memCache.Count);
        memCache.TryWrite("spotgide", new MapTileKey(11, 1071, 722, 1), darkPng.WrittenSpan);
        Assert.Equal(1, memCache.Count);
        memCache.Clear();
        Assert.Equal(0, memCache.Count);

        // 4. HttpMapTileSource: {r} retina expansion, {s} subdomain, magic-byte validation, OfflineOnly, and Spotgide preset.
        byte[] validPngBytes = lightPng.WrittenSpan.ToArray();
        var recordedUrls = new List<string>();
        var handler = new StubTileHttpHandler(req =>
        {
            string url = req.RequestUri!.ToString();
            recordedUrls.Add(url);
            if (url.Contains("/404", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent("<html>Not a PNG</html>"u8.ToArray()),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(validPngBytes),
            };
        });

        using var sharedCache = new MemoryMapTileCache(maxBytes: 4 * 1024 * 1024);
        using HttpMapTileSource spotgide = MapTileSources.CreateSpotgide(cache: sharedCache, handler: handler);
        Assert.Equal("https://maps.spotgide.com/styles/Spotgide/10/534/361.png", spotgide.FormatTileUrl(new MapTileKey(10, 534, 361, 1)));
        Assert.Equal("https://maps.spotgide.com/styles/Spotgide/10/534/361@2x.png", spotgide.FormatTileUrl(new MapTileKey(10, 534, 361, 2)));

        using (UnmanagedByteBuffer? fetched = await spotgide.FetchTileAsync(new MapTileKey(10, 534, 361, 2), CancellationToken.None))
        {
            Assert.NotNull(fetched);
            Assert.Equal(validPngBytes.Length, fetched.Length);
        }

        Assert.Single(recordedUrls);
        Assert.EndsWith("@2x.png", recordedUrls[0], StringComparison.Ordinal);

        // Second fetch must hit cache with zero extra HTTP calls.
        using (UnmanagedByteBuffer? cached = await spotgide.FetchTileAsync(new MapTileKey(10, 534, 361, 2), CancellationToken.None))
        {
            Assert.NotNull(cached);
        }

        Assert.Single(recordedUrls);

        // Invalid HTML payload returning 200 must be rejected and NOT cached.
        using (UnmanagedByteBuffer? poisoned = await spotgide.FetchTileAsync(new MapTileKey(10, 404, 361, 1), CancellationToken.None))
        {
            Assert.Null(poisoned);
        }

        Assert.Null(sharedCache.TryReadSync(spotgide.CacheNamespace, new MapTileKey(10, 404, 361, 1), 4 * 1024 * 1024));

        // OfflineOnly must never touch HTTP.
        int callsBeforeOffline = recordedUrls.Count;
        using HttpMapTileSource offlineSpotgide = MapTileSources.CreateSpotgide(cache: sharedCache, offlineOnly: true, handler: handler);
        using (UnmanagedByteBuffer? miss = await offlineSpotgide.FetchTileAsync(new MapTileKey(10, 999, 999, 1), CancellationToken.None))
        {
            Assert.Null(miss);
        }

        Assert.Equal(callsBeforeOffline, recordedUrls.Count);

        // OSM preset & subdomain template check.
        using HttpMapTileSource osm = MapTileSources.CreateOpenStreetMap("RaviaTests/1.0");
        Assert.Equal("https://tile.openstreetmap.org/5/16/11.png", osm.FormatTileUrl(new MapTileKey(5, 16, 11, 2)));

        using HttpMapTileSource subSrc = MapTileSources.CreateUrlTemplate(new MapTileOptions
        {
            UrlTemplate = "https://{s}.tiles.example.com/{z}/{x}/{y}{r}.png",
            Subdomains = ["a", "b", "c"],
            SupportsRetina = true,
        });
        Assert.Equal("https://b.tiles.example.com/4/3/4@2x.png", subSrc.FormatTileUrl(new MapTileKey(4, 3, 4, 2)));
    }

    private sealed class StubTileHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
