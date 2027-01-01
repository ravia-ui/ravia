using System.Buffers.Binary;
using System.Text;
using Ravia.Maps;
using Xunit;

namespace Ravia.MapLibre.Tests;

public sealed class M5c3cMapLibreTier3ComponentTests
{
    private sealed class CountingObserver : IRaviaObserver
    {
        public int Count;
        public void OnObservableChanged() => Count++;
    }

    // Mock offline region lifecycle, cache DB ops, isolated network status, events with 0 idle demands,
    // 3D raster-DEM/terrain/sky/light pre-style buffering & style switch, and validation edge cases.
    [Fact]
    public async Task M5c3c_MockEngine_OfflineRegions_Cache_Network_And_TerrainSkyLight()
    {
        using var mock = new MockMapLibreEngine(autoLoadStyle: false);
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.0,
            engineFactory: _ => mock);

        // Isolated network status per mock engine.
        Assert.Equal(MapNetworkStatus.Online, ctrl.GetNetworkStatus());
        ctrl.SetNetworkStatus(MapNetworkStatus.Offline);
        Assert.Equal(MapNetworkStatus.Offline, ctrl.GetNetworkStatus());
        ctrl.SetNetworkStatus(MapNetworkStatus.Online);
        Assert.Throws<ArgumentOutOfRangeException>(() => ctrl.SetNetworkStatus((MapNetworkStatus)99));

        // Validation checks for MapOfflineRegionDefinition.
        var bounds = new GeoBounds(50.0, 19.8, 50.1, 20.0);
        Assert.Throws<ArgumentException>(() => MapOfflineRegionDefinition.FromBounds("", bounds));
        Assert.Throws<ArgumentOutOfRangeException>(() => MapOfflineRegionDefinition.FromBounds("https://s", bounds, minZoom: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => MapOfflineRegionDefinition.FromBounds("https://s", bounds, minZoom: 5, maxZoom: 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => MapOfflineRegionDefinition.FromBounds("https://s", bounds, pixelRatio: 0f));
        Assert.Throws<ArgumentException>(() => MapOfflineRegionDefinition.FromGeometry("https://s", "[]"));
        Assert.Throws<ArgumentException>(() => MapOfflineRegionDefinition.FromGeometry("https://s", ""));

        MapOfflineRegionDefinition pyramidDef = MapOfflineRegionDefinition.FromBounds(
            MapLibreStylePresets.SpotgideStyleUrl, bounds, minZoom: 10, maxZoom: 14, pixelRatio: 2f, includeIdeographs: true);
        MapOfflineRegionDefinition geomDef = MapOfflineRegionDefinition.FromGeometry(
            MapLibreStylePresets.SpotgideStyleUrl,
            """{"type":"Polygon","coordinates":[[[19.8,50.0],[20.0,50.0],[20.0,50.1],[19.8,50.1],[19.8,50.0]]]}""",
            minZoom: 10,
            maxZoom: 12);
        Assert.True(pyramidDef == MapOfflineRegionDefinition.FromBounds(MapLibreStylePresets.SpotgideStyleUrl, bounds, 10, 14, 2f, true));
        Assert.True(pyramidDef != geomDef);
        Assert.NotEqual(0, pyramidDef.GetHashCode());

        // Offline region CRUD + observe + progress/error events with 0 GPU frame demands.
        byte[] meta1 = Encoding.UTF8.GetBytes("""{"name":"Krakow"}""");
        MapOfflineRegionInfo r1 = await ctrl.CreateOfflineRegionAsync(pyramidDef, meta1);
        MapOfflineRegionInfo r2 = await ctrl.CreateOfflineRegionAsync(geomDef);
        Assert.Equal(pyramidDef, r1.Definition);
        Assert.Equal(meta1, r1.Metadata);
        Assert.Equal(geomDef, r2.Definition);

        Assert.NotNull(await ctrl.GetOfflineRegionAsync(r1.Id));
        Assert.Null(await ctrl.GetOfflineRegionAsync(99999));
        Assert.Equal(2, (await ctrl.ListOfflineRegionsAsync()).Count);

        byte[] meta2 = Encoding.UTF8.GetBytes("""{"name":"Krakow v2"}""");
        MapOfflineRegionInfo updated = await ctrl.UpdateOfflineRegionMetadataAsync(r1.Id, meta2);
        Assert.Equal(meta2, updated.Metadata);

        var expiryFixture = new MapOfflineRegionExpiry(
            StaleAfter: DateTimeOffset.FromUnixTimeSeconds(1800000000),
            UsableOfflineUntil: DateTimeOffset.FromUnixTimeSeconds(1900000000),
            StaleResourceCount: 2,
            UnusableResourceCount: 0);
        mock.SetMockOfflineRegionExpiry(r1.Id, expiryFixture);
        Assert.Equal(expiryFixture, await ctrl.GetOfflineRegionExpiryAsync(r1.Id));

        MapOfflineRegionStatusEvent? seenStatus = null;
        MapOfflineRegionErrorEvent? seenError = null;
        ctrl.OfflineRegionStatusChanged += ev => seenStatus = ev;
        ctrl.OfflineRegionError += ev => seenError = ev;

        var notifyObserver = new CountingObserver();
        ctrl.Subscribe(notifyObserver);

        await ctrl.StartOfflineRegionDownloadAsync(r1.Id, observeEvents: true);
        MapOfflineRegionStatus activeStatus = await ctrl.GetOfflineRegionStatusAsync(r1.Id);
        Assert.Equal(MapOfflineRegionDownloadState.Active, activeStatus.DownloadState);

        int demandsBeforeOfflineEv = mock.DemandedFrameCount;
        int notifiesBeforeOfflineEv = notifyObserver.Count;
        var simStatus = new MapOfflineRegionStatus(MapOfflineRegionDownloadState.Active, 10, 4096, 8, 12, 3072, 14, true, false);
        mock.SimulateOfflineProgress(r1.Id, simStatus);
        mock.SimulateOfflineError(r1.Id, MapResourceErrorReason.RateLimit, "HTTP 429");
        mock.DrainEventsOnUiThread();

        Assert.Equal(demandsBeforeOfflineEv, mock.DemandedFrameCount); // 0.0% idle CPU!
        Assert.Equal(notifiesBeforeOfflineEv, notifyObserver.Count); // 0 NotifyChanged()!
        Assert.Equal(r1.Id, seenStatus?.RegionId);
        Assert.Equal(simStatus, seenStatus?.Status);
        Assert.Equal(r1.Id, seenError?.RegionId);
        Assert.Equal(MapResourceErrorReason.RateLimit, seenError?.Reason);
        Assert.Equal("HTTP 429", seenError?.Message);
        ctrl.Unsubscribe(notifyObserver);

        // Pre-cancelled CancellationToken throws OperationCanceledException cleanly.
        using (var preCancelled = new CancellationTokenSource())
        {
            preCancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ctrl.ListOfflineRegionsAsync(preCancelled.Token));
        }

        await ctrl.PauseOfflineRegionDownloadAsync(r1.Id);
        Assert.Equal(MapOfflineRegionDownloadState.Inactive, (await ctrl.GetOfflineRegionStatusAsync(r1.Id)).DownloadState);
        await ctrl.InvalidateOfflineRegionAsync(r1.Id);
        await ctrl.SetOfflineRegionObservedAsync(r1.Id, observed: false);

        // Merge side database regions (new + duplicate dedupe).
        mock.RegisterMergeDatabaseRegions("/tmp/side.db", [updated, new MapOfflineRegionInfo(99, geomDef, Encoding.UTF8.GetBytes("side"))]);
        IReadOnlyList<MapOfflineRegionInfo> merged = await ctrl.MergeOfflineRegionsAsync("/tmp/side.db");
        Assert.Equal(2, merged.Count);
        Assert.Equal(3, (await ctrl.ListOfflineRegionsAsync()).Count);

        await ctrl.DeleteOfflineRegionAsync(r2.Id);
        Assert.Null(await ctrl.GetOfflineRegionAsync(r2.Id));

        // Cache DB ops + ambient limit.
        await ctrl.SetMaximumAmbientCacheSizeAsync(32UL * 1024UL * 1024UL);
        Assert.Equal(32UL * 1024UL * 1024UL, mock.MaxAmbientCacheBytes);
        await ctrl.RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation.Pack);
        Assert.Equal(MapCacheDatabaseOperation.Pack, mock.LastCacheDatabaseOperation);
        await ctrl.RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation.Reset);
        Assert.Empty(await ctrl.ListOfflineRegionsAsync());

        // Pre-style buffering for DEM/Terrain/Sky/Light -> flushes FIFO on style load, NOT replayed on reload.
        var demSpec = new MapRasterDemSourceSpec("dem-src", Tiles: ["https://dem.example/{z}/{x}/{y}.png"], Encoding: MapRasterDemEncoding.Terrarium, TileSize: 256);
        var terrainSpec = new MapTerrainSpec("dem-src", Exaggeration: 1.5);
        var skySpec = new MapSkySpec(SkyColor: "#88c6fc", HorizonColor: "#ffffff", FogColor: "#dbe8f4", SkyHorizonBlend: 0.5, HorizonFogBlend: 0.4, FogGroundBlend: 0.2, AtmosphereBlend: 0.8);
        var lightSpec = new MapLightSpec(Anchor: "viewport", Color: "#ffffff", Intensity: 0.75, PositionRadial: 1.15, PositionAzimuthal: 210.0, PositionPolar: 30.0);

        Task tDem = ctrl.AddRasterDemSourceAsync(demSpec);
        Task tTerrain = ctrl.SetTerrainAsync(terrainSpec);
        Task tSky = ctrl.SetSkyAsync(skySpec);
        Task tLight = ctrl.SetLightAsync(lightSpec);
        Assert.False(tDem.IsCompleted);

        ctrl.SetStyleUrl(MapLibreStylePresets.SpotgideStyleUrl);
        mock.CompleteStyleLoad();
        mock.DrainEventsOnUiThread();
        await Task.WhenAll(tDem, tTerrain, tSky, tLight);

        Assert.True(mock.RasterDemSources.ContainsKey("dem-src"));
        Assert.Equal(terrainSpec, await ctrl.GetTerrainAsync());
        MapSkySpec? readSky = await ctrl.GetSkyAsync();
        Assert.NotNull(readSky);
        Assert.Equal("#88c6fc", readSky.Value.SkyColor);
        Assert.Equal(0.8, readSky.Value.AtmosphereBlend);
        MapLightSpec? readLight = await ctrl.GetLightAsync();
        Assert.NotNull(readLight);
        Assert.Equal("viewport", readLight.Value.Anchor);
        Assert.Equal(0.75, readLight.Value.Intensity);
        Assert.Equal(210.0, readLight.Value.PositionAzimuthal);

        // Reset with null clears properties.
        await ctrl.SetTerrainAsync(null);
        await ctrl.SetSkyAsync(null);
        await ctrl.SetLightAsync(null);
        Assert.Null(await ctrl.GetTerrainAsync());
        Assert.Null(await ctrl.GetSkyAsync());
        Assert.Null(await ctrl.GetLightAsync());
    }

    // Must-Fail #7 (Component/Encoder half): RequestStillImageAsync on MockMapLibreEngine,
    // streaming PNG IHDR/IDAT/IEND validation, premultiplied->straight unpremultiplication,
    // WritePng(Stream), ObjectDisposedException after Dispose(), and UnavailableMapLibreEngine guards.
    [Fact]
    public async Task M5c3c_StillImage_StreamingPng_Unpremultiply_Dispose_And_UnavailableEngine()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.0,
            engineFactory: _ => mock);

        // Missing style throws InvalidOperationException.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ctrl.RequestStillImageAsync(new MapStillImageRequest(Width: 64, Height: 48, ScaleFactor: 1f)));

        ctrl.SetStyleUrl(MapLibreStylePresets.SpotgideStyleUrl);
        ctrl.SyncViewportMetrics(200f, 150f, 2f);

        // Invalid negative or NaN ScaleFactor MUST throw ArgumentOutOfRangeException (never silently fallback to viewport DPI).
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            ctrl.RequestStillImageAsync(new MapStillImageRequest(Width: 64, Height: 48, ScaleFactor: -1f)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            ctrl.RequestStillImageAsync(new MapStillImageRequest(Width: 64, Height: 48, ScaleFactor: float.NaN)));

        // Omitted fields inherit viewport/camera/padding/style.
        using MapStillImage inherited = await ctrl.RequestStillImageAsync();
        Assert.Equal(400u, inherited.Width);
        Assert.Equal(300u, inherited.Height);
        Assert.Equal(2f, inherited.ScaleFactor);
        Assert.Equal(400 * 300 * 4, inherited.Pixels.Length);

        byte[] png = inherited.EncodePng();
        Assert.True(png.Length > 64);
        // Verify PNG magic header.
        ReadOnlySpan<byte> magic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        Assert.True(png.AsSpan(0, 8).SequenceEqual(magic));
        // Verify IHDR chunk type & dimensions.
        Assert.Equal("IHDR", Encoding.ASCII.GetString(png, 12, 4));
        Assert.Equal(400u, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4)));
        Assert.Equal(300u, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4)));
        Assert.Equal((byte)8, png[24]); // 8-bit depth
        Assert.Equal((byte)6, png[25]); // RGBA color type
        // Verify IEND trailer at end.
        Assert.Equal("IEND", Encoding.ASCII.GetString(png, png.Length - 8, 4));

        // Stream overload writes identical bytes and chunks large noisy payloads across multiple SOH IDAT chunks (0 B LOH).
        using var ms = new MemoryStream();
        inherited.WritePng(ms);
        Assert.Equal(png, ms.ToArray());

        byte[] noisyPixels = new byte[128 * 128 * 4];
        uint rng = 0x1234_5678u;
        for (int i = 0; i < noisyPixels.Length; i++)
        {
            rng ^= rng << 13;
            rng ^= rng >> 17;
            rng ^= rng << 5;
            noisyPixels[i] = (byte)rng;
        }

        using (var noisyImg = new MapStillImage(OwnedRgbaBuffer.CreateFromTightSpan(128, 128, noisyPixels), scaleFactor: 1f, isPremultiplied: false))
        {
            using var noisyStream = new MemoryStream();
            noisyImg.WritePng(noisyStream);
            byte[] noisyPng = noisyStream.ToArray();
            Assert.True(CountIdatChunks(noisyPng) >= 2, "ChunkedIdatStream should emit multiple <=32 KiB IDAT chunks for >32 KiB compressed streams.");
            byte[] inflated = DecodeFirstIdatInflate(noisyPng);
            Assert.Equal((1 + (128 * 4)) * 128, inflated.Length);
        }

        // Premultiplied -> straight unpremultiplication accuracy check (semi-transparent + alpha=0 + alpha=255).
        byte[] premul =
        [
            0x00, 0x00, 0x00, 0x00, // alpha == 0 -> (0, 0, 0, 0)
            0x40, 0x80, 0x20, 0x80, // alpha == 128 (~0.502) -> straight ~(128, 255, 64, 128)
            0x12, 0x34, 0x56, 0xFF, // alpha == 255 -> unchanged (0x12, 0x34, 0x56, 0xFF)
            0xFF, 0x80, 0x00, 0x40, // clamped when premul > alpha -> (255, 255, 0, 64)
        ];
        OwnedRgbaBuffer buf = OwnedRgbaBuffer.CreateFromTightSpan(2, 2, premul);
        var tiny = new MapStillImage(buf, scaleFactor: 1f, isPremultiplied: true);
        byte[] tinyPng = tiny.EncodePng();
        Assert.True(tinyPng.AsSpan(0, 8).SequenceEqual(magic));
        // Verify unpremultiplied scanline helper directly via decompressing IDAT.
        byte[] decoded = DecodeFirstIdatInflate(tinyPng);
        // Row 0: filter=0, pixel 0=(0,0,0,0), pixel 1=(128,255,64,128)
        Assert.Equal((byte)0, decoded[0]);
        Assert.Equal((byte)0, decoded[1]);
        Assert.Equal((byte)0, decoded[4]);
        Assert.InRange(decoded[5], (byte)126, (byte)129);
        Assert.Equal((byte)255, decoded[6]);
        Assert.InRange(decoded[7], (byte)63, (byte)65);
        Assert.Equal((byte)128, decoded[8]);
        // Row 1: filter=0, pixel 2=(0x12,0x34,0x56,0xFF), pixel 3=(255,255,0,64)
        Assert.Equal((byte)0x12, decoded[10]);
        Assert.Equal((byte)0x34, decoded[11]);
        Assert.Equal((byte)0x56, decoded[12]);
        Assert.Equal((byte)0xFF, decoded[13]);
        Assert.Equal((byte)255, decoded[14]);
        Assert.Equal((byte)255, decoded[15]);
        Assert.Equal((byte)0, decoded[16]);
        Assert.Equal((byte)64, decoded[17]);

        // Dispose throws ObjectDisposedException on subsequent reads/encodes.
        tiny.Dispose();
        Assert.Throws<ObjectDisposedException>(() => _ = tiny.Pixels.Length);
        Assert.Throws<ObjectDisposedException>(() => tiny.EncodePng());
        Assert.Throws<ObjectDisposedException>(() => tiny.WritePng(Stream.Null));

        // UnavailableMapLibreEngine guards on all Tier 3 operations.
        using var unavail = new UnavailableMapLibreEngine("no native lib");
        unavail.AttachOfflineEventHandlers(null, null);
        Assert.Throws<InvalidOperationException>(() => unavail.GetNetworkStatus());
        Assert.Throws<InvalidOperationException>(() => unavail.SetNetworkStatus(MapNetworkStatus.Offline));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation.Pack));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.SetMaximumAmbientCacheSizeAsync(1024));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.CreateOfflineRegionAsync(MapOfflineRegionDefinition.FromBounds("https://s", new GeoBounds(0, 0, 1, 1))));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.GetOfflineRegionAsync(1));
        Assert.Empty(await unavail.ListOfflineRegionsAsync());
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.MergeOfflineRegionsAsync("/tmp/x.db"));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.UpdateOfflineRegionMetadataAsync(1, default));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.GetOfflineRegionStatusAsync(1));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.GetOfflineRegionExpiryAsync(1));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.SetOfflineRegionObservedAsync(1, true));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.SetOfflineRegionDownloadStateAsync(1, MapOfflineRegionDownloadState.Active));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.InvalidateOfflineRegionAsync(1));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.DeleteOfflineRegionAsync(1));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.AddRasterDemSourceAsync(new MapRasterDemSourceSpec("d", Url: "https://d")));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.SetTerrainAsync(null));
        Assert.Null(await unavail.GetTerrainAsync());
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.SetSkyAsync(null));
        Assert.Null(await unavail.GetSkyAsync());
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.SetLightAsync(null));
        Assert.Null(await unavail.GetLightAsync());
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavail.RequestStillImageAsync(new MapStillImageRequest(64, 64, 1f, StyleUrl: "https://s")));
    }

    private static byte[] DecodeFirstIdatInflate(byte[] png)
    {
        int offset = 8;
        using var zlibBytes = new MemoryStream();
        while (offset + 12 <= png.Length)
        {
            uint len = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset, 4));
            string type = Encoding.ASCII.GetString(png, offset + 4, 4);
            if (type == "IDAT")
            {
                zlibBytes.Write(png, offset + 8, (int)len);
            }

            offset += 12 + (int)len;
        }

        zlibBytes.Position = 0;
        using var z = new System.IO.Compression.ZLibStream(zlibBytes, System.IO.Compression.CompressionMode.Decompress);
        using var raw = new MemoryStream();
        z.CopyTo(raw);
        return raw.ToArray();
    }

    private static int CountIdatChunks(byte[] png)
    {
        int offset = 8;
        int count = 0;
        while (offset + 12 <= png.Length)
        {
            uint len = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset, 4));
            if (Encoding.ASCII.GetString(png, offset + 4, 4) == "IDAT")
            {
                count++;
            }

            offset += 12 + (int)len;
        }

        return count;
    }
}
