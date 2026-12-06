using System.Net;
using System.Text;
using System.Xml;
using Ravia.Gpu;
using Ravia.Maps;
using Xunit;

namespace Ravia.Tests;

public sealed class M5c1MapsProjectionGpxTests
{
    [Theory]
    [InlineData(0.0, 0.0, 0.0)]
    [InlineData(46.5475, 7.9826, 11.5)]
    [InlineData(-33.8688, 151.2093, 15.25)]
    [InlineData(64.1466, -21.9426, 18.0)]
    [InlineData(35.6762, 139.6503, 20.0)]
    public void WebMercator_RoundTripAccuracy_AcrossZoom0To20(double lat, double lon, double zoom)
    {
        WebMercatorProjection.ProjectWorld(lat, lon, zoom, out double wx, out double wy);
        GeoPoint roundTrip = WebMercatorProjection.UnprojectWorld(wx, wy, zoom);

        Assert.InRange(Math.Abs(roundTrip.Latitude - lat), 0.0, 1e-5);
        Assert.InRange(Math.Abs(roundTrip.Longitude - lon), 0.0, 1e-5);

        var viewport = new MapViewportSnapshot(lat + 0.01, lon - 0.01, zoom, 800f, 600f, 2f, 256, 1);
        viewport.Project(lat, lon, out float lx, out float ly);
        GeoPoint vpRoundTrip = viewport.Unproject(lx, ly);
        Assert.InRange(Math.Abs(vpRoundTrip.Latitude - lat), 0.0, 1e-3);
        Assert.InRange(Math.Abs(vpRoundTrip.Longitude - lon), 0.0, 1e-3);
    }

    [Fact]
    public void WebMercator_ClampsExtremeLatitudes_WrapsLongitudes_AndMultiCopyLowZoomTiles()
    {
        Assert.Equal(WebMercatorProjection.MaxLatitude, WebMercatorProjection.ClampLatitude(95.0), precision: 9);
        Assert.Equal(-WebMercatorProjection.MaxLatitude, WebMercatorProjection.ClampLatitude(-95.0), precision: 9);
        Assert.Equal(0.0, WebMercatorProjection.ClampLatitude(double.NaN));
        Assert.Equal(0.0, WebMercatorProjection.ClampLatitude(double.PositiveInfinity));

        Assert.Equal(-179.0, WebMercatorProjection.NormalizeLongitude(181.0), precision: 9);
        Assert.Equal(179.0, WebMercatorProjection.NormalizeLongitude(-181.0), precision: 9);
        Assert.Equal(-180.0, WebMercatorProjection.NormalizeLongitude(180.0), precision: 9);
        Assert.Equal(0.0, WebMercatorProjection.NormalizeLongitude(double.NaN));

        // Wide 1200px viewport at z=1 (world width = 512px) must emit multiple horizontal wrapped copies.
        Span<CoveringTile> tiles = stackalloc CoveringTile[64];
        int count = WebMercatorProjection.TilesCovering(0.0, 0.0, 1.0, tileZoom: 1, viewportWidth: 1200f, viewportHeight: 400f, tiles);
        Assert.True(count >= 8, $"Expected multi-copy world wrap tiles at z=1 for 1200px viewport, got {count}.");

        int minUnwrappedX = int.MaxValue;
        int maxUnwrappedX = int.MinValue;
        for (int i = 0; i < count; i++)
        {
            Assert.InRange(tiles[i].WrappedX, 0, 1);
            Assert.InRange(tiles[i].Y, 0, 1);
            if (tiles[i].UnwrappedX < minUnwrappedX) minUnwrappedX = tiles[i].UnwrappedX;
            if (tiles[i].UnwrappedX > maxUnwrappedX) maxUnwrappedX = tiles[i].UnwrappedX;
        }

        Assert.True(minUnwrappedX < 0 && maxUnwrappedX >= 2, $"Expected unwrapped copies spanning <0..>=2, got {minUnwrappedX}..{maxUnwrappedX}.");

        // Ancestor sub-rect UV calculation (2 levels up => 0.25 x 0.25 quadrant).
        TileDrawRect dst = new(100f, 200f, 256.5f, 256.5f);
        TileDrawRect sub = WebMercatorProjection.WithAncestorSubRect(in dst, childX: 11, childY: 9, levelsUp: 2);
        Assert.Equal(0.75f, sub.SrcX, precision: 5); // 11 & 3 = 3 => 0.75
        Assert.Equal(0.25f, sub.SrcY, precision: 5); // 9 & 3 = 1 => 0.25
        Assert.Equal(0.25f, sub.SrcWidth, precision: 5);
        Assert.Equal(0.25f, sub.SrcHeight, precision: 5);
    }

    [Fact]
    public void WebMercator_FitBounds_ScaleBar_AndTileKeyRoundTrip()
    {
        GeoBounds alps = new(46.50, 7.85, 46.65, 8.10);
        WebMercatorProjection.FitBounds(alps, 800f, 600f, 40f, 0.0, 20.0, out GeoPoint center, out double zoom);
        Assert.InRange(center.Latitude, 46.50, 46.65);
        Assert.InRange(center.Longitude, 7.85, 8.10);
        Assert.InRange(zoom, 9.0, 13.0);

        ScaleBarStep step = WebMercatorProjection.SelectScaleBarStep(46.575, 11.0, maxWidthPt: 110f);
        Assert.InRange(step.WidthPt, 24f, 110f);
        Assert.True(step.Meters > 0.0);
        Assert.NotEmpty(step.LabelUtf8);

        var key = new MapTileKey(12, 2138, 1445, 2);
        string cacheKey = key.ToCacheKey();
        Assert.Equal("12/2138/1445@2x", cacheKey);
        Assert.True(MapTileKey.TryParseCacheKey(cacheKey.AsSpan(), out MapTileKey parsed));
        Assert.Equal(key, parsed);
        Assert.Equal(new MapTileKey(10, 2138 >> 2, 1445 >> 2, 2), key.GetAncestor(2));
        Assert.False(MapTileKey.TryParseCacheKey("bad-key".AsSpan(), out _));
    }

    [Fact]
    public void GpxParser_ParsesTracksRoutesWaypoints_AndRejectsXxeDtd()
    {
        const string gpxXml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <gpx version="1.1" creator="RaviaTests">
              <metadata><name>Alpine Loop</name></metadata>
              <wpt lat="46.5475" lon="7.9826"><ele>3454</ele><name>Jungfraujoch</name><desc>Summit</desc></wpt>
              <trk>
                <name>Main Track</name>
                <trkseg>
                  <trkpt lat="46.5935" lon="7.9091"><ele>796</ele><time>2026-07-01T08:00:00Z</time></trkpt>
                  <trkpt lat="46.5475" lon="7.9826"><ele>3454</ele></trkpt>
                  <trkpt lat="46.6242" lon="8.0414"><ele>1034</ele></trkpt>
                </trkseg>
              </trk>
              <rte>
                <name>Return Route</name>
                <rtept lat="46.6242" lon="8.0414" />
                <rtept lat="46.5935" lon="7.9091" />
              </rte>
            </gpx>
            """;

        GpxDocument doc = GpxParser.Parse(gpxXml);
        Assert.Equal("Alpine Loop", doc.Name);
        Assert.Single(doc.Waypoints);
        Assert.Equal("Jungfraujoch", doc.Waypoints[0].Name);
        Assert.Equal(3454.0, doc.Waypoints[0].ElevationMeters);
        Assert.Single(doc.Tracks);
        Assert.Equal("Main Track", doc.Tracks[0].Name);
        Assert.Equal(3, doc.Tracks[0].Segments[0].Count);
        Assert.Single(doc.Routes);
        Assert.Equal(2, doc.Routes[0].Points.Count);

        Assert.True(doc.TryGetBounds(out GeoBounds bounds));
        Assert.Equal(46.5475, bounds.MinLatitude, precision: 4);
        Assert.Equal(46.6242, bounds.MaxLatitude, precision: 4);

        MapPolyline[] polylines = doc.ToPolylines(ColorToken.FromHexRgba(0x2563EBFFu), strokeWidth: 4f, casingColor: ColorToken.FromHexRgba(0xFFFFFFFFu), casingWidth: 6f);
        Assert.Equal(2, polylines.Length);

        // Stream overload parity.
        using var ms = new MemoryStream(Encoding.UTF8.GetBytes(gpxXml));
        GpxDocument fromStream = GpxParser.Parse(ms);
        Assert.Equal(doc.Tracks[0].Segments[0].Count, fromStream.Tracks[0].Segments[0].Count);

        // XXE DTD must be prohibited.
        const string xxeXml = """
            <?xml version="1.0"?>
            <!DOCTYPE gpx [ <!ENTITY xxe SYSTEM "file:///etc/passwd"> ]>
            <gpx version="1.1"><wpt lat="0" lon="0"><name>&xxe;</name></wpt></gpx>
            """;
        Assert.Throws<XmlException>(() => GpxParser.Parse(xxeXml));
    }

    [Fact]
    public void PolylineSimplifier_ClipsSpanningSegments_UnwrapsAntimeridian_AndCaps15000Points()
    {
        var simplifier = new PolylineSimplifier();

        // 1. Long spanning segment whose endpoints are BOTH outside the viewport must still emit a clipped segment!
        var spanPts = new GeoPoint[] { new(46.575, 7.0), new(46.575, 9.0) };
        var spanPoly = new MapPolyline(spanPts, ColorToken.FromHexRgba(0x2563EBFFu), strokeWidth: 3f);
        var vp = new MapViewportSnapshot(46.575, 8.0, 12.0, 400f, 300f, 1f, 256, 1);

        using var arena = new FrameArena();
        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f);
        CanvasDrawContext ctx = b.BeginCanvas(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) }, out uint nodeIdx, out _, out _);
        int spanEmitted = simplifier.DrawPolyline(ref ctx, spanPoly, in vp);
        b.CommitCanvasCommands(nodeIdx, ctx);
        b.EndCanvas();

        Assert.Equal(2, spanEmitted);
        Assert.Equal(1u, arena.CanvasCommandCount);
        Assert.Equal(CanvasOp.Polyline, arena.ActiveCanvasCommands[0].Op);

        // 2. Antimeridian crossing (+179.9 -> -179.9) must produce a short ~0.2° segment, NOT a world-spanning horizontal streak!
        var antiPts = new GeoPoint[] { new(0.0, 179.9), new(0.0, -179.9) };
        var antiPoly = new MapPolyline(antiPts, ColorToken.FromHexRgba(0xFF0000FFu), strokeWidth: 3f);
        var antiVp = new MapViewportSnapshot(0.0, 179.95, 10.0, 400f, 300f, 1f, 256, 1);

        FrameBuilder b2 = arena.BeginFrame(400f, 300f, 1f);
        CanvasDrawContext ctx2 = b2.BeginCanvas(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) }, out uint nodeIdx2, out _, out _);
        int antiEmitted = simplifier.DrawPolyline(ref ctx2, antiPoly, in antiVp);
        b2.CommitCanvasCommands(nodeIdx2, ctx2);
        b2.EndCanvas();

        Assert.Equal(2, antiEmitted);
        ReadOnlySpan<CanvasPoint> antiCanvasPts = arena.ActiveCanvasPoints;
        float dx = MathF.Abs(antiCanvasPts[1].X - antiCanvasPts[0].X);
        Assert.True(dx < 200f, $"Antimeridian crossing streaked across the map (dx={dx:F1} px).");

        // 3. 15,000-point dense zigzag track must simplify cleanly and stay well within FrameArena.MaxCanvasPoints (8,192).
        var dense = new GeoPoint[15_000];
        for (int i = 0; i < dense.Length; i++)
        {
            double t = i / (double)(dense.Length - 1);
            dense[i] = new GeoPoint(46.50 + (0.15 * t) + (Math.Sin(i * 0.25) * 0.002), 7.90 + (0.15 * t));
        }

        var densePoly = new MapPolyline(dense, ColorToken.FromHexRgba(0x2563EBFFu), strokeWidth: 3f, casingColor: ColorToken.FromHexRgba(0xFFFFFFFFu), casingWidth: 5f);
        var denseVp = new MapViewportSnapshot(46.575, 7.975, 11.0, 600f, 400f, 1f, 256, 1);

        FrameBuilder b3 = arena.BeginFrame(600f, 400f, 1f);
        CanvasDrawContext ctx3 = b3.BeginCanvas(Style.Default with { Width = Dimension.Px(600f), Height = Dimension.Px(400f) }, out uint nodeIdx3, out _, out _);
        int denseEmitted = simplifier.DrawPolyline(ref ctx3, densePoly, in denseVp);
        b3.CommitCanvasCommands(nodeIdx3, ctx3);
        b3.EndCanvas();

        Assert.True(denseEmitted > 2);
        Assert.True(arena.CanvasPointCount <= FrameArena.MaxCanvasPoints);
        Assert.False(b3.Truncated);
    }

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

    [Fact]
    public void FitBounds_AndGeoTypes_Handle180MeridianAndBoundsOperations()
    {
        // Regression: MaxLongitude == 180.0 must NOT wrap to -180.0!
        var fullWorld = new GeoBounds(-60.0, -180.0, 60.0, 180.0);
        WebMercatorProjection.FitBounds(fullWorld, viewportWidth: 512f, viewportHeight: 512f, paddingPt: 0f, minZoom: 0.0, maxZoom: 20.0, out GeoPoint worldCenter, out double worldZoom);
        Assert.InRange(worldCenter.Longitude, -1e-4, 1e-4);
        Assert.InRange(worldCenter.Latitude, -1e-4, 1e-4);
        Assert.True(worldZoom >= 0.0 && worldZoom <= 2.5);

        var eastEdge = new GeoBounds(0.0, 170.0, 10.0, 180.0);
        WebMercatorProjection.FitBounds(eastEdge, viewportWidth: 400f, viewportHeight: 300f, paddingPt: 20f, minZoom: 0.0, maxZoom: 20.0, out GeoPoint eastCenter, out double eastZoom);
        Assert.InRange(eastCenter.Longitude, 174.9, 175.1);
        Assert.True(eastZoom > 4.0);

        // Single-point bounds defaults cleanly to zoom 14 clamped to [min, max].
        var single = new GeoBounds(46.5, 7.9, 46.5, 7.9);
        WebMercatorProjection.FitBounds(single, 400f, 300f, 16f, minZoom: 2.0, maxZoom: 12.0, out GeoPoint singleCenter, out double singleZoom);
        Assert.Equal(12.0, singleZoom, 6);
        Assert.InRange(singleCenter.Latitude, 46.49, 46.51);

        // Invalid bounds fallback.
        var invalidBounds = new GeoBounds(10.0, 0.0, -10.0, 0.0);
        WebMercatorProjection.FitBounds(invalidBounds, 400f, 300f, 0f, minZoom: 3.0, maxZoom: 20.0, out GeoPoint emptyCenter, out double emptyZoom);
        Assert.Equal(GeoPoint.Zero, emptyCenter);
        Assert.Equal(3.0, emptyZoom, 6);

        // GeoBounds operations.
        GeoBounds built = new GeoBounds(46.0, 7.0, 46.0, 7.0).Include(new GeoPoint(47.0, 8.0)).Include(new GeoPoint(double.NaN, 0.0));
        Assert.True(built.IsValid);
        Assert.Equal(46.5, built.Center.Latitude, 6);
        Assert.Equal(7.5, built.Center.Longitude, 6);
        Assert.True(GeoBounds.TryFromPoints([new GeoPoint(46.0, 7.0), new GeoPoint(47.0, 8.0)], out GeoBounds fromPts));
        Assert.Equal(built, fromPts);
        Assert.False(GeoBounds.TryFromPoints([new GeoPoint(double.NaN, 0.0)], out _));

        // MapTileKey cache key parsing & invalid inputs.
        var tk = new MapTileKey(12, 2134, 1445, 2);
        string ck = tk.ToCacheKey();
        Assert.Equal("12/2134/1445@2x", ck);
        Assert.True(MapTileKey.TryParseCacheKey(ck.AsSpan(), out MapTileKey parsedTk));
        Assert.Equal(tk, parsedTk);
        Assert.False(MapTileKey.TryParseCacheKey("bad".AsSpan(), out _));
        Assert.False(MapTileKey.TryParseCacheKey("12/2134/1445".AsSpan(), out _));
        Assert.False(MapTileKey.TryParseCacheKey("x/2134/1445@1x".AsSpan(), out _));

        // Scale bar formatting & MetersPerLogicalPixel.
        ScaleBarStep step = WebMercatorProjection.SelectScaleBarStep(46.5, 10.0, maxWidthPt: 120f);
        Assert.True(step.WidthPt > 0f && step.WidthPt <= 120f);
        Assert.True(step.Meters > 0.0);
        Assert.NotEmpty(step.LabelUtf8);
    }

    [Fact]
    public void GpxParser_DepthScoping_Routes_AndEdgeCases()
    {
        const string gpxWithNestedAuthorAndExtensions = """
            <?xml version="1.0" encoding="UTF-8"?>
            <gpx version="1.1" creator="Ravia">
              <metadata>
                <name>Alpine Loop</name>
                <author><name>Should Not Overwrite Metadata</name></author>
              </metadata>
              <wpt lat="46.55" lon="7.98">
                <name>Summit</name>
                <desc>Glacier saddle</desc>
                <ele>3454.5</ele>
                <extensions><name>Nested Ext</name><desc>Wrong</desc><ele>9999</ele></extensions>
              </wpt>
              <wpt lat="invalid" lon="7.98"><name>Skip</name></wpt>
              <wpt lat="46.50" lon="7.90" />
              <rte>
                <name>Ridge Route</name>
                <rtept lat="46.51" lon="7.91"><ele>1200</ele><extensions><ele>1</ele><time>2000-01-01T00:00:00Z</time></extensions></rtept>
                <rtept lat="46.52" lon="7.92" />
              </rte>
              <trk>
                <name>MultiSeg</name>
                <trkseg>
                  <trkpt lat="46.53" lon="7.93"><ele>1500</ele><time>2026-06-01T08:00:00Z</time><extensions><ele>5</ele></extensions></trkpt>
                  <trkpt lat="46.54" lon="7.94"><ele>1600</ele></trkpt>
                </trkseg>
                <trkseg />
              </trk>
            </gpx>
            """;

        GpxDocument doc = GpxParser.Parse(gpxWithNestedAuthorAndExtensions);
        Assert.Equal("Alpine Loop", doc.Name);
        Assert.Equal(2, doc.Waypoints.Count);
        Assert.Equal("Summit", doc.Waypoints[0].Name);
        Assert.Equal("Glacier saddle", doc.Waypoints[0].Description);
        Assert.Equal(3454.5, doc.Waypoints[0].ElevationMeters);
        Assert.Single(doc.Routes);
        Assert.Equal("Ridge Route", doc.Routes[0].Name);
        Assert.Equal(2, doc.Routes[0].Points.Count);
        Assert.Equal(1200.0, doc.Routes[0].Points[0].ElevationMeters);
        Assert.Null(doc.Routes[0].Points[0].TimestampUtc);
        Assert.Single(doc.Tracks);
        Assert.Single(doc.Tracks[0].Segments);
        Assert.Equal(1500.0, doc.Tracks[0].Segments[0][0].ElevationMeters);
        Assert.Equal(2026, doc.Tracks[0].Segments[0][0].TimestampUtc?.Year);

        MapPolyline[] polys = doc.ToPolylines(ColorToken.FromHexRgba(0x2563EBFFu), strokeWidth: 3f);
        Assert.Equal(2, polys.Length);
        Assert.True(doc.TryGetBounds(out GeoBounds bounds));
        Assert.True(bounds.IsValid);
        Assert.InRange(46.55, bounds.MinLatitude, bounds.MaxLatitude);
        Assert.True(polys[0].TryGetBounds(out GeoBounds polyBounds));
        Assert.True(polyBounds.IsValid);

        // Parse overloads (Stream) + empty document.
        byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(gpxWithNestedAuthorAndExtensions);
        using var ms = new MemoryStream(utf8);
        GpxDocument fromStream = GpxParser.Parse(ms);
        Assert.Equal("Alpine Loop", fromStream.Name);

        GpxDocument emptyDoc = GpxParser.Parse("<gpx />");
        Assert.False(emptyDoc.TryGetBounds(out _));
        Assert.Empty(emptyDoc.Tracks);
    }

    [Fact]
    public void PolylineSimplifier_CasingBudget_NonFiniteGaps_AndClosedPolylines()
    {
        var simplifier = new PolylineSimplifier();
        using var arena = new FrameArena();

        // 1. Regression: dense zigzag with casing enabled at full MapView budget (MaxCanvasPoints - 64) must NEVER truncate!
        var dense = new GeoPoint[12_000];
        for (int i = 0; i < dense.Length; i++)
        {
            double t = i / (double)(dense.Length - 1);
            dense[i] = new GeoPoint(46.50 + (0.12 * t) + ((i % 2 == 0 ? 1 : -1) * 0.008), 7.90 + (0.12 * t));
        }

        var casedPoly = new MapPolyline(
            dense,
            ColorToken.FromHexRgba(0x2563EBFFu),
            strokeWidth: 3f,
            casingColor: ColorToken.FromHexRgba(0xFFFFFFFFu),
            casingWidth: 6f);
        var vp = new MapViewportSnapshot(46.56, 7.96, 12.0, 640f, 480f, 1f, 256, 1);

        FrameBuilder b1 = arena.BeginFrame(640f, 480f, 1f);
        CanvasDrawContext ctx1 = b1.BeginCanvas(Style.Default with { Width = Dimension.Px(640f), Height = Dimension.Px(480f) }, out uint n1, out _, out _);
        int emitted1 = simplifier.DrawPolyline(ref ctx1, casedPoly, in vp, epsilonPt: 0.25f, maxPointsBudget: FrameArena.MaxCanvasPoints - 64);
        b1.CommitCanvasCommands(n1, ctx1);
        b1.EndCanvas();

        Assert.False(b1.Truncated, "Cased polyline exceeded FrameArena.MaxCanvasPoints and truncated!");
        Assert.True(arena.CanvasPointCount <= FrameArena.MaxCanvasPoints);
        Assert.True(emitted1 >= 4);
        Assert.True(arena.ActiveCanvasCommands.Length >= 2, "Expected both casing and primary stroke polyline commands.");

        // 2. Regression: leading NaN and mid-track NaN gap must split into two clean runs without drawing a chord across the gap.
        var gapped = new GeoPoint[]
        {
            new(double.NaN, double.NaN),
            new(46.55, 7.92),
            new(46.56, 7.93),
            new(double.NaN, 7.95),
            new(46.57, 7.98),
            new(46.58, 7.99),
        };
        var gapPoly = new MapPolyline(gapped, ColorToken.FromHexRgba(0xFF0000FFu), strokeWidth: 2f);

        FrameBuilder b2 = arena.BeginFrame(640f, 480f, 1f);
        CanvasDrawContext ctx2 = b2.BeginCanvas(Style.Default with { Width = Dimension.Px(640f), Height = Dimension.Px(480f) }, out uint n2, out _, out _);
        int emitted2 = simplifier.DrawPolyline(ref ctx2, gapPoly, in vp);
        b2.CommitCanvasCommands(n2, ctx2);
        b2.EndCanvas();

        Assert.Equal(4, emitted2);
        Assert.Equal(2, arena.ActiveCanvasCommands.Length);

        // 3. Closed polygon + Simplify edge cases (epsilon <= 0, empty output).
        var ring = new GeoPoint[] { new(46.55, 7.95), new(46.55, 7.97), new(46.57, 7.97), new(46.57, 7.95) };
        var closedPoly = new MapPolyline(ring, ColorToken.FromHexRgba(0x00FF00FFu), strokeWidth: 2f, closed: true);
        FrameBuilder b3 = arena.BeginFrame(640f, 480f, 1f);
        CanvasDrawContext ctx3 = b3.BeginCanvas(Style.Default with { Width = Dimension.Px(640f), Height = Dimension.Px(480f) }, out uint n3, out _, out _);
        int emitted3 = simplifier.DrawPolyline(ref ctx3, closedPoly, in vp);
        b3.CommitCanvasCommands(n3, ctx3);
        b3.EndCanvas();
        Assert.Equal(5, emitted3);

        Span<CanvasPoint> outPts = stackalloc CanvasPoint[4];
        Assert.Equal(0, simplifier.Simplify(ReadOnlySpan<CanvasPoint>.Empty, 1f, outPts));
        ReadOnlySpan<CanvasPoint> samplePts = [new(0, 0), new(5, 0.1f), new(10, 0)];
        Assert.Equal(3, simplifier.Simplify(samplePts, 0f, outPts));
    }

    [Fact]
    public async Task MapController_AndTileSources_CoverHeadersErrorsCacheLruAndDispose()
    {
        // 1. MapController API coverage (ZoomIn/Out/ZoomAt/FitBounds/PanByPixels/SetZoomBounds).
        var ctrl = new MapController(new GeoPoint(46.5, 7.9), zoom: 10.0, minZoom: 2.0, maxZoom: 16.0);
        uint initialVer = ctrl.CameraVersion;
        Assert.Equal(2.0, ctrl.MinZoom, 6);
        Assert.Equal(16.0, ctrl.MaxZoom, 6);
        Assert.Equal(256, ctrl.TileSize);
        ctrl.ZoomIn(1.5);
        Assert.Equal(11.5, ctrl.Zoom, 6);
        ctrl.ZoomOut(0.5);
        Assert.Equal(11.0, ctrl.Zoom, 6);
        ctrl.ZoomAt(0.5, 200f, 150f, 400f, 300f);
        Assert.Equal(11.5, ctrl.Zoom, 6);
        ctrl.PanByPixels(10f, -10f);
        ctrl.SetZoomBounds(3.0, 14.0);
        Assert.Equal(3.0, ctrl.MinZoom, 6);
        Assert.Equal(14.0, ctrl.MaxZoom, 6);
        ctrl.FitBounds(new GeoBounds(46.4, 7.8, 46.7, 8.2), 400f, 300f, 20f);
        Assert.True(ctrl.CameraVersion >= initialVer + 5);

        // 2. MemoryMapTileCache LRU touch promotion, oversized reject, and dispose.
        using var mem = new MemoryMapTileCache(maxBytes: 256 * 1024);
        byte[] chunkA = new byte[100 * 1024];
        byte[] chunkB = new byte[100 * 1024];
        byte[] chunkC = new byte[100 * 1024];
        chunkA[0] = 1;
        chunkB[0] = 2;
        chunkC[0] = 3;
        var k1 = new MapTileKey(5, 1, 1, 1);
        var k2 = new MapTileKey(5, 2, 1, 1);
        var k3 = new MapTileKey(5, 3, 1, 1);
        mem.TryWrite("ns", k1, chunkA);
        mem.TryWrite("ns", k2, chunkB);
        // Touch k1 via async read -> promotes k1 to MRU so k2 is evicted when k3 arrives!
        using (UnmanagedByteBuffer? hit1 = await mem.TryReadAsync("ns", k1, 512 * 1024, CancellationToken.None))
        {
            Assert.NotNull(hit1);
            Assert.Equal((byte)1, hit1.WrittenSpan[0]);
        }

        mem.TryWrite("ns", k3, chunkC);
        Assert.NotNull(mem.TryReadSync("ns", k1, 512 * 1024));
        Assert.Null(mem.TryReadSync("ns", k2, 512 * 1024));
        Assert.NotNull(mem.TryReadSync("ns", k3, 512 * 1024));
        mem.TryWrite("ns", new MapTileKey(5, 4, 1, 1), new byte[300 * 1024]); // > maxBytes ignored
        Assert.Equal(2, mem.Count);

        // 3. HttpMapTileSource custom HttpClient ctor, headers, JPEG/WebP magic, 500 error, oversized, dispose.
        byte[] jpegPayload = [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, 0x4A, 0x46, 0x49, 0x46, 0, 1, 1, 0, 0, 1];
        byte[] webpPayload = [0x52, 0x49, 0x46, 0x46, 12, 0, 0, 0, 0x57, 0x45, 0x42, 0x50, 0, 0, 0, 0];
        string? seenHeader = null;
        using var stubClient = new HttpClient(new StubTileHttpHandler(req =>
        {
            if (req.Headers.TryGetValues("X-Api-Key", out IEnumerable<string>? vals))
            {
                seenHeader = string.Join(",", vals);
            }

            string url = req.RequestUri!.ToString();
            if (url.EndsWith("/1/1.png", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(jpegPayload) };
            }

            if (url.EndsWith("/2/1.png", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(webpPayload) };
            }

            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        }));

        using var httpCache = new MemoryMapTileCache();
        var httpOpts = new MapTileOptions
        {
            UrlTemplate = "https://tiles.example.com/{z}/{x}/{y}.png",
            Cache = httpCache,
            UserAgent = "RaviaTests/1.0",
            Headers = new Dictionary<string, string> { ["X-Api-Key"] = "secret-key" },
        };
        var httpSrc = new HttpMapTileSource(httpOpts, stubClient, disposeClient: false);
        Assert.False(httpSrc.OfflineOnly);
        using (UnmanagedByteBuffer? jpg = await httpSrc.FetchTileAsync(new MapTileKey(4, 1, 1, 1), CancellationToken.None))
        {
            Assert.NotNull(jpg);
            Assert.Equal("secret-key", seenHeader);
        }

        using (UnmanagedByteBuffer? webp = await httpSrc.FetchTileAsync(new MapTileKey(4, 2, 1, 1), CancellationToken.None))
        {
            Assert.NotNull(webp);
        }

        using (UnmanagedByteBuffer? syncCached = httpSrc.TryFetchTileSync(new MapTileKey(4, 1, 1, 1)))
        {
            Assert.NotNull(syncCached);
        }

        Assert.Null(await httpSrc.FetchTileAsync(new MapTileKey(4, 9, 9, 1), CancellationToken.None));
        httpSrc.Dispose();
        httpSrc.Dispose(); // idempotent
        Assert.Null(httpSrc.TryFetchTileSync(new MapTileKey(4, 1, 1, 1)));
        Assert.Null(await httpSrc.FetchTileAsync(new MapTileKey(4, 1, 1, 1), CancellationToken.None));

        // 4. DiskMapTileCache edge cases (empty namespace, empty directory prune, properties).
        Assert.Equal("default", DiskMapTileCache.SanitizeNamespace(""));
        string emptyDir = Path.Combine(Path.GetTempPath(), "ravia-maps-empty-" + Guid.NewGuid().ToString("N"));
        var emptyDisk = new DiskMapTileCache(emptyDir, maxBytes: 512 * 1024);
        Assert.Equal(Path.GetFullPath(emptyDir), emptyDisk.CacheDirectory);
        Assert.Equal(512 * 1024L, emptyDisk.MaxBytes);
        emptyDisk.PruneIfOverBudget(); // non-existent dir no-op
    }

    [Fact]
    public void GeoBounds_AndFitBounds_HandleAntimeridianShortestArc()
    {
        // Regression: 179° and -179° must produce a 2° antimeridian-crossing box (Min=179, Max=-179), NOT a 358° global box!
        GeoPoint[] pacificPts = [new(-18.0, 179.0), new(-16.0, -179.0)];
        Assert.True(GeoBounds.TryFromPoints(pacificPts, out GeoBounds bounds));
        Assert.True(bounds.CrossesAntimeridian);
        Assert.Equal(179.0, bounds.MinLongitude, 6);
        Assert.Equal(-179.0, bounds.MaxLongitude, 6);
        Assert.Equal(-17.0, bounds.Center.Latitude, 6);
        Assert.Equal(-180.0, bounds.Center.Longitude, 6);

        // Expanding east/west around the antimeridian preserves the shortest arc.
        GeoBounds expanded = bounds.Include(new GeoPoint(-17.0, -178.0)).Include(new GeoPoint(-17.0, 178.5));
        Assert.True(expanded.CrossesAntimeridian);
        Assert.Equal(178.5, expanded.MinLongitude, 6);
        Assert.Equal(-178.0, expanded.MaxLongitude, 6);

        // Already-enclosed point (180° -> -180°) leaves bounds unchanged.
        GeoBounds same = expanded.Include(new GeoPoint(-17.0, 180.0));
        Assert.Equal(expanded, same);

        // FitBounds on the 2° antimeridian box centers on ±180° (NOT 0° Prime Meridian) and picks a tight zoom (> 5).
        WebMercatorProjection.FitBounds(bounds, 512f, 512f, paddingPt: 16f, minZoom: 0.0, maxZoom: 20.0, out GeoPoint fitCenter, out double fitZoom);
        Assert.True(Math.Abs(fitCenter.Longitude) > 179.5, $"Expected center near ±180°, got {fitCenter.Longitude:F2}°.");
        Assert.InRange(fitCenter.Latitude, -17.2, -16.8);
        Assert.True(fitZoom > 5.0, $"Expected tight 2° Pacific zoom > 5, got {fitZoom:F2}.");

        // GPX track crossing the antimeridian produces the same tight antimeridian bounds.
        const string pacificGpx = """
            <gpx version="1.1">
              <trk><trkseg>
                <trkpt lat="-18.0" lon="179.0" />
                <trkpt lat="-16.0" lon="-179.0" />
              </trkseg></trk>
            </gpx>
            """;
        GpxDocument gpx = GpxParser.Parse(pacificGpx);
        Assert.True(gpx.TryGetBounds(out GeoBounds gpxBounds));
        Assert.True(gpxBounds.CrossesAntimeridian);
        Assert.Equal(179.0, gpxBounds.MinLongitude, 6);
        Assert.Equal(-179.0, gpxBounds.MaxLongitude, 6);
    }

    [Fact]
    public async Task TileCacheAndHttpSource_PreserveCancellationSemantics()
    {
        var key = new MapTileKey(6, 32, 21, 1);

        // 1. DiskMapTileCache.TryReadAsync propagates OperationCanceledException when caller cancels.
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-maps-cancel-" + Guid.NewGuid().ToString("N"));
        try
        {
            var disk = new DiskMapTileCache(tempDir);
            using UnmanagedByteBuffer png = ProceduralMapTileSource.GenerateTilePng(key);
            disk.TryWrite("cancel-ns", key, png.WrittenSpan);

            using var preCanceled = new CancellationTokenSource();
            preCanceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                _ = await disk.TryReadAsync("cancel-ns", key, 4 * 1024 * 1024, preCanceled.Token));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        // 2. HttpMapTileSource.FetchTileAsync propagates caller cancellation (both pre-canceled and mid-flight),
        //    while non-caller HttpClient timeout still degrades to null cleanly.
        using var inFlightCts = new CancellationTokenSource();
        using var cancelClient = new HttpClient(new CancelingTileHttpHandler(inFlightCts));
        using var httpSource = new HttpMapTileSource(
            new MapTileOptions { UrlTemplate = "https://tiles.example.com/{z}/{x}/{y}.png" },
            cancelClient,
            disposeClient: false);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            _ = await httpSource.FetchTileAsync(key, inFlightCts.Token));

        using var timeoutClient = new HttpClient(new TimeoutTileHttpHandler());
        using var timeoutSource = new HttpMapTileSource(
            new MapTileOptions { UrlTemplate = "https://tiles.example.com/{z}/{x}/{y}.png" },
            timeoutClient,
            disposeClient: false);
        Assert.Null(await timeoutSource.FetchTileAsync(key, CancellationToken.None));
    }

    private sealed class CancelingTileHttpHandler(CancellationTokenSource ctsToCancel) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            ctsToCancel.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromCanceled<HttpResponseMessage>(cancellationToken);
        }
    }

    private sealed class TimeoutTileHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new TaskCanceledException("Simulated HttpClient timeout (caller token not canceled).");
    }

    private sealed class StubTileHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
