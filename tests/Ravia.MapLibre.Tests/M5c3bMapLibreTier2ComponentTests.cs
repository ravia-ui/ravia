using System.Text.Json;
using Ravia.Maps;
using Xunit;

namespace Ravia.MapLibre.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M5c3bMapLibreTier2ComponentTests
{
    // Must-Fail #3: QuerySourceFeaturesAsync (sourceLayerIds + filterJson) & filtered QueryRenderedFeatures*Async,
    // preserving 4-arg unfiltered compat and passing Filter even when layerIds is null.
    [Fact]
    public async Task M5c3b_QuerySourceFeatures_And_FilteredQueryRenderedFeatures()
    {
        using var mock = new MockMapLibreEngine();
        using var ctrl = new MapLibreController(engineFactory: _ => mock);

        mock.AddMockFeature(new MapRenderedFeature(
            "poi-layer", "openmaptiles", "poi",
            """{"type":"Feature","id":101,"properties":{"name":"Wawel","rank":1,"open":true,"tags":"castle"},"geometry":{"type":"Point","coordinates":[19.935,50.054]}}""",
            """{"name":"Wawel","rank":1,"open":true,"tags":"castle"}"""));
        mock.AddMockFeature(new MapRenderedFeature(
            "poi-layer", "openmaptiles", "poi",
            """{"type":"Feature","id":102,"properties":{"name":"Cafe","rank":5,"open":false},"geometry":{"type":"Point","coordinates":[19.936,50.061]}}""",
            """{"name":"Cafe","rank":5,"open":false}"""));
        mock.AddMockFeature(new MapRenderedFeature(
            "road-layer", "openmaptiles", "transportation",
            """{"type":"Feature","id":201,"properties":{"class":"primary","rank":2},"geometry":{"type":"LineString","coordinates":[[19.93,50.05],[19.94,50.06]]}}""",
            """{"class":"primary","rank":2}"""));

        // 4-arg unfiltered compat
        IReadOnlyList<MapRenderedFeature> all = await ctrl.QueryRenderedFeaturesAsync(100f, 100f);
        Assert.Equal(3, all.Count);

        // 5-arg filtered with layerIds == null
        IReadOnlyList<MapRenderedFeature> topRank = await ctrl.QueryRenderedFeaturesAsync(
            100f, 100f, layerIds: null, filterJson: """["<=",["get","rank"],2]""");
        Assert.Equal(2, topRank.Count);

        // 5-arg filtered with layerIds + filterJson
        IReadOnlyList<MapRenderedFeature> openPois = await ctrl.QueryRenderedFeaturesAsync(
            100f, 100f, layerIds: ["poi-layer"], filterJson: """["all",["==",["get","open"],true],["has","tags"]]""");
        Assert.Single(openPois);
        Assert.Contains("Wawel", openPois[0].PropertiesJson, StringComparison.Ordinal);

        // 7-arg box filtered
        IReadOnlyList<MapRenderedFeature> boxFiltered = await ctrl.QueryRenderedFeaturesInBoxAsync(
            0f, 0f, 200f, 200f, layerIds: null, filterJson: """["==",["geometry-type"],"LineString"]""");
        Assert.Single(boxFiltered);
        Assert.Equal("road-layer", boxFiltered[0].LayerId);

        // QuerySourceFeaturesAsync with sourceLayerIds and filterJson
        mock.AddMockSourceFeature(new MapSourceFeature(
            "openmaptiles", "poi",
            """{"type":"Feature","id":101,"properties":{"name":"Wawel","rank":1},"geometry":{"type":"Point","coordinates":[19.935,50.054]}}""",
            """{"name":"Wawel","rank":1}"""));
        mock.AddMockSourceFeature(new MapSourceFeature(
            "openmaptiles", "poi",
            """{"type":"Feature","id":102,"properties":{"name":"Cafe","rank":5},"geometry":{"type":"Point","coordinates":[19.936,50.061]}}""",
            """{"name":"Cafe","rank":5}"""));
        mock.AddMockSourceFeature(new MapSourceFeature(
            "openmaptiles", "transportation",
            """{"type":"Feature","id":201,"properties":{"class":"primary","rank":2},"geometry":{"type":"LineString","coordinates":[[19.93,50.05],[19.94,50.06]]}}""",
            """{"class":"primary","rank":2}"""));

        IReadOnlyList<MapSourceFeature> srcAll = await ctrl.QuerySourceFeaturesAsync("openmaptiles");
        Assert.Equal(3, srcAll.Count);

        IReadOnlyList<MapSourceFeature> srcPoi = await ctrl.QuerySourceFeaturesAsync(
            "openmaptiles", sourceLayerIds: ["poi"], filterJson: """["!=",["get","name"],"Cafe"]""");
        Assert.Single(srcPoi);
        Assert.Equal("poi", srcPoi[0].SourceLayer);

        // Direct MapLibreFilterEvaluator coverage: expression & legacy operators
        string feat = """{"type":"Feature","id":42,"properties":{"a":10,"b":"hello","flag":true,"empty":null},"geometry":{"type":"Point","coordinates":[0,0]}}""";
        Assert.True(MapLibreFilterEvaluator.Matches(string.Empty, feat));
        Assert.True(MapLibreFilterEvaluator.Matches(" ", feat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["==",["get","a"],10]""", feat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["!=",["get","b"],"world"]""", feat));
        Assert.True(MapLibreFilterEvaluator.Matches("""[">",["get","a"],5]""", feat));
        Assert.True(MapLibreFilterEvaluator.Matches("""[">=",["get","a"],10]""", feat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["<",["get","a"],20]""", feat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["<=",["get","a"],10]""", feat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["any",["==",["get","a"],99],["==",["get","b"],"hello"]]""", feat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["!",["==",["get","a"],99]]""", feat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["!has","missing"]""", feat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["in",["get","b"],["literal",["hello","world"]]]""", feat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["!in","b","x","y"]""", feat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["in","b","hello","world"]""", feat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["==",["id"],42]""", feat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["==","$type","Point"]""", feat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["==","$id",42]""", feat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["==","a",10]""", feat));
        Assert.True(MapLibreFilterEvaluator.Matches("""["has","a"]""", feat));
        Assert.False(MapLibreFilterEvaluator.Matches("""["!has","a"]""", feat));
        Assert.ThrowsAny<JsonException>(() => MapLibreFilterEvaluator.Matches("{bad json", feat));
        Assert.Throws<ArgumentException>(() => MapLibreFilterEvaluator.Matches("123", feat));
    }

    // Additional coverage: MockMapLibreEngine HTTP/URL transform glob/escape/first-match-wins simulation,
    // MapLibreTier2Validation checks, and UnavailableMapLibreEngine Tier 2 stubs.
    [Fact]
    public async Task M5c3b_MockTransforms_Validation_And_UnavailableEngine_Tier2()
    {
        var opts = new MapLibreOptions
        {
            HttpHeaderRules =
            [
                new MapHttpHeaderRule(
                    UrlPattern: "https://tiles.example.com/*/v1\\?k=?&token=*",
                    Headers: [new MapHttpHeader("X-First", "1")],
                    MatchMode: MapUrlMatchMode.Glob,
                    Kinds: MapResourceKindFlags.Tile),
                new MapHttpHeaderRule(
                    UrlPattern: "https://tiles.example.com/**",
                    Headers: [new MapHttpHeader("X-Fallback", "2")]),
            ],
            UrlQueryRules =
            [
                new MapUrlQueryRule(
                    UrlPattern: "https://tiles.example.com/**",
                    Parameters: [new MapUrlQueryParameter("token", "abc 123")]),
            ],
        };

        using var mock = new MockMapLibreEngine(options: opts);
        using var ctrl = new MapLibreController(options: opts, engineFactory: _ => mock);

        // First-match-wins + escaped '?' + '*' single-segment + '?' single-char
        IReadOnlyList<MapHttpHeader> h1 = mock.SimulateHttpHeaders(MapResourceKind.Tile, "https://tiles.example.com/eu/v1?k=7");
        Assert.Single(h1);
        Assert.Equal("X-First", h1[0].Name);

        // Non-Tile kind skips rule 1 and matches rule 2 (Kinds == All)
        IReadOnlyList<MapHttpHeader> h2 = mock.SimulateHttpHeaders(MapResourceKind.Style, "https://tiles.example.com/eu/v1?k=7");
        Assert.Single(h2);
        Assert.Equal("X-Fallback", h2[0].Name);

        // URL query parameter encoding + appending to existing query string
        string u1 = mock.SimulateUrlTransform(MapResourceKind.Tile, "https://tiles.example.com/1/2/3.pbf");
        Assert.Equal("https://tiles.example.com/1/2/3.pbf?token=abc%20123", u1);
        string u2 = mock.SimulateUrlTransform(MapResourceKind.Tile, "https://tiles.example.com/1/2/3.pbf?existing=1");
        Assert.Equal("https://tiles.example.com/1/2/3.pbf?existing=1&token=abc%20123", u2);

        // Runtime switch to dynamic callbacks + null/empty URL preserves original
        await ctrl.SetHttpHeaderTransformAsync(static (_, _) => [new MapHttpHeader("Authorization", "Bearer tok")]);
        Assert.Equal("Authorization", mock.SimulateHttpHeaders(MapResourceKind.Tile, "https://any.test/x")[0].Name);
        await ctrl.ClearHttpHeaderTransformAsync();
        Assert.Empty(mock.SimulateHttpHeaders(MapResourceKind.Tile, "https://any.test/x"));

        await ctrl.SetUrlTransformAsync(static (_, url) => url.Contains("keep", StringComparison.Ordinal) ? null : url + "#rewritten");
        Assert.Equal("https://any.test/keep", mock.SimulateUrlTransform(MapResourceKind.Style, "https://any.test/keep"));
        Assert.Equal("https://any.test/go#rewritten", mock.SimulateUrlTransform(MapResourceKind.Style, "https://any.test/go"));
        await ctrl.SetUrlQueryRulesAsync([]);
        Assert.Equal("https://any.test/go", mock.SimulateUrlTransform(MapResourceKind.Style, "https://any.test/go"));
        await ctrl.ClearUrlTransformAsync();

        // Validation: mutual exclusion, 14 forbidden headers, CRLF, empty query name, invalid structs
        Assert.Throws<ArgumentException>(() => new MapLibreController(
            options: new MapLibreOptions
            {
                HttpHeaderRules = [new MapHttpHeaderRule("https://a/**", [new MapHttpHeader("X-A", "1")])],
                HttpHeaderTransform = static (_, _) => null,
            },
            engineFactory: _ => mock));
        Assert.Throws<ArgumentException>(() => new MapLibreController(
            options: new MapLibreOptions
            {
                UrlQueryRules = [new MapUrlQueryRule("https://a/**", [new MapUrlQueryParameter("k", "v")])],
                UrlTransform = static (_, u) => u,
            },
            engineFactory: _ => mock));

        string[] forbidden =
        [
            "Accept-Encoding", "Connection", "Content-Length", "Host",
            "If-Modified-Since", "If-None-Match", "Keep-Alive", "Proxy-Authorization",
            "Proxy-Connection", "Range", "TE", "Trailer", "Transfer-Encoding", "Upgrade",
        ];
        foreach (string badHeader in forbidden)
        {
            await Assert.ThrowsAsync<ArgumentException>(() => ctrl.SetHttpHeaderRulesAsync(
                [new MapHttpHeaderRule("https://a/**", [new MapHttpHeader(badHeader, "x")])]));
        }

        await Assert.ThrowsAsync<ArgumentException>(() => ctrl.SetHttpHeaderRulesAsync(
            [new MapHttpHeaderRule("https://a/**", [new MapHttpHeader("X-Ok", "bad\r\nvalue")])]));
        await Assert.ThrowsAsync<ArgumentException>(() => ctrl.SetUrlQueryRulesAsync(
            [new MapUrlQueryRule("https://a/**", [new MapUrlQueryParameter("", "v")])]));

        Assert.Throws<ArgumentOutOfRangeException>(() => ctrl.SetPadding(new MapEdgeInsets(-1, 0, 0, 0)));
        await Assert.ThrowsAsync<ArgumentException>(() => ctrl.AddImageAsync("bad", new MapImageData(2, 2, new byte[4])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ctrl.AddImageAsync(
            "bad-opts", new MapImageData(1, 1, new byte[4]), new MapStyleImageOptions { PixelRatio = 0f }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ctrl.AddImageSourceAsync(
            "bad-quad",
            new MapImageQuad(new GeoPoint(double.NaN, 0), new GeoPoint(1, 1), new GeoPoint(0, 1), new GeoPoint(0, 0)),
            new MapImageData(1, 1, new byte[4])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ctrl.AddGeoJsonSourceAsync(
            "bad-geo", options: new MapGeoJsonSourceOptions { MinZoom = 10, MaxZoom = 5 }));

        // UnavailableMapLibreEngine Tier 2 stubs: throw DllNotFoundException & honor canceled CancellationToken
        using var unavailable = new UnavailableMapLibreEngine("missing lib");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        CancellationToken canceled = cts.Token;

        unavailable.SetPadding(new MapEdgeInsets(1, 2, 3, 4), durationMs: 0);
        Assert.Equal(new MapEdgeInsets(1, 2, 3, 4), unavailable.RenderedPadding);
        unavailable.FitBounds(new GeoBounds(0, 0, 1, 1), new MapEdgeInsets(1, 2, 3, 4), maxZoom: null, bearing: 0.0, pitch: 0.0, durationMs: 0);
        var dummyQuad = new MapImageQuad(new GeoPoint(1, 0), new GeoPoint(1, 1), new GeoPoint(0, 1), new GeoPoint(0, 0));
        var dummyImg = new MapImageData(1, 1, new byte[4]);

        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.CameraForBoundsAsync(new GeoBounds(0, 0, 1, 1), MapEdgeInsets.Zero));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.CameraForBoundsAsync(new GeoBounds(0, 0, 1, 1), MapEdgeInsets.Zero, ct: canceled));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.AddGeoJsonSourceAsync("s"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.AddGeoJsonSourceAsync("s", ct: canceled));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.SetGeoJsonSourceAsync("s", "{}", default(MapGeoJsonSourceOptions)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.SetGeoJsonSourceAsync("s", "{}", default(MapGeoJsonSourceOptions), ct: canceled));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.SetGeoJsonSourceUrlAsync("s", "https://a"));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.SetGeoJsonSourceSynchronousTilingAsync("s", true));
        Assert.Empty(await unavailable.QuerySourceFeaturesAsync("s"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.QuerySourceFeaturesAsync("s", ct: canceled));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.GetClusterChildrenAsync("s", 1));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.GetClusterLeavesAsync("s", 1));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.GetClusterExpansionZoomAsync("s", 1));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.AddImageAsync("i", dummyImg));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.RemoveImageAsync("i"));
        Assert.False(await unavailable.HasImageAsync("i"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.HasImageAsync("i", ct: canceled));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.AddImageSourceAsync("s", dummyQuad, dummyImg));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.AddImageSourceFromUrlAsync("s", dummyQuad, "https://a"));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.UpdateImageSourceImageAsync("s", dummyImg));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.SetImageSourceUrlAsync("s", "https://a"));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.SetImageSourceCoordinatesAsync("s", dummyQuad));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.GetImageSourceCoordinatesAsync("s"));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.SetHttpHeaderRulesAsync([]));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.SetHttpHeaderTransformAsync(static (_, _) => null));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.ClearHttpHeaderTransformAsync());
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.SetUrlQueryRulesAsync([]));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.SetUrlTransformAsync(static (_, u) => u));
        await Assert.ThrowsAsync<DllNotFoundException>(() => unavailable.ClearUrlTransformAsync());
        Assert.Empty(await unavailable.QueryRenderedFeaturesAsync(0, 0, null, "[\"has\",\"x\"]"));
        Assert.Empty(await unavailable.QueryRenderedFeaturesInBoxAsync(0, 0, 10, 10, null, "[\"has\",\"x\"]"));
    }

    [Fact]
    public async Task M5c3b_Mock_RecursiveClusterChildren_And_LinearGlobBacktrackingGuard()
    {
        // 1. Recursive cluster drill-down: parent -> child cluster -> leaves / children / expansionZoom
        //    verifies child cluster IDs are unique across levels, recorded in the lookup table, and idempotent.
        using var mock = new MockMapLibreEngine(autoLoadStyle: false);
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.06, 19.94),
            zoom: 6.0,
            engineFactory: _ => mock);
        mock.CompleteStyleLoad();
        mock.DrainEventsOnUiThread();

        // Two tight pairs separated enough to split into two child clusters at an intermediate zoom,
        // while still merging into one parent cluster at zoom 6.
        string nestedPoints = """
            {
              "type": "FeatureCollection",
              "features": [
                {"type":"Feature","id":1,"properties":{"group":"A"},"geometry":{"type":"Point","coordinates":[19.9000,50.0000]}},
                {"type":"Feature","id":2,"properties":{"group":"A"},"geometry":{"type":"Point","coordinates":[19.9005,50.0005]}},
                {"type":"Feature","id":3,"properties":{"group":"B"},"geometry":{"type":"Point","coordinates":[20.2000,50.2500]}},
                {"type":"Feature","id":4,"properties":{"group":"B"},"geometry":{"type":"Point","coordinates":[20.2005,50.2505]}}
              ]
            }
            """;

        await ctrl.AddGeoJsonSourceAsync(
            "nested",
            nestedPoints,
            new MapGeoJsonSourceOptions
            {
                Cluster = true,
                ClusterRadius = 64,
                ClusterMaxZoom = 14.0,
                ClusterMinPoints = 2,
            });

        IReadOnlyList<MapSourceFeature> top = await ctrl.QuerySourceFeaturesAsync("nested");
        MapSourceFeature parent = Assert.Single(top);
        uint parentId;
        using (var doc = JsonDocument.Parse(parent.PropertiesJson))
        {
            parentId = doc.RootElement.GetProperty("cluster_id").GetUInt32();
            Assert.Equal(4, doc.RootElement.GetProperty("point_count").GetInt32());
        }

        // Drill down level-by-level until the parent splits into child clusters, then query those child IDs.
        uint currentId = parentId;
        IReadOnlyList<MapSourceFeature> children = Array.Empty<MapSourceFeature>();
        for (int depth = 0; depth < 10; depth++)
        {
            children = await ctrl.GetClusterChildrenAsync("nested", currentId);
            // Calling GetClusterChildrenAsync twice on the same cluster ID must return identical child IDs.
            IReadOnlyList<MapSourceFeature> repeat = await ctrl.GetClusterChildrenAsync("nested", currentId);
            Assert.Equal(children.Count, repeat.Count);
            Assert.Equal(children[0].PropertiesJson, repeat[0].PropertiesJson);

            if (children.Count >= 2)
            {
                break;
            }

            using var cDoc = JsonDocument.Parse(children[0].PropertiesJson);
            uint nextId = cDoc.RootElement.GetProperty("cluster_id").GetUInt32();
            Assert.NotEqual(currentId, nextId);
            currentId = nextId;
        }

        Assert.Equal(2, children.Count);
        foreach (MapSourceFeature child in children)
        {
            using var childDoc = JsonDocument.Parse(child.PropertiesJson);
            uint childId = childDoc.RootElement.GetProperty("cluster_id").GetUInt32();
            Assert.NotEqual(parentId, childId);
            Assert.Equal(2, childDoc.RootElement.GetProperty("point_count").GetInt32());

            // Child cluster ID must resolve cleanly in GetClusterLeavesAsync, GetClusterExpansionZoomAsync, and GetClusterChildrenAsync!
            IReadOnlyList<MapSourceFeature> childLeaves = await ctrl.GetClusterLeavesAsync("nested", childId, limit: 10, offset: 0);
            Assert.Equal(2, childLeaves.Count);
            uint childZoom = await ctrl.GetClusterExpansionZoomAsync("nested", childId);
            Assert.True(childZoom > 6);
            IReadOnlyList<MapSourceFeature> grandChildren = await ctrl.GetClusterChildrenAsync("nested", childId);
            Assert.NotEmpty(grandChildren);
        }

        // Parent cluster ID remains queryable even after drilling into children.
        IReadOnlyList<MapSourceFeature> parentLeaves = await ctrl.GetClusterLeavesAsync("nested", parentId, limit: 10, offset: 0);
        Assert.Equal(4, parentLeaves.Count);

        // 2. Pathological multi-wildcard glob pattern completes instantaneously in O(P*T) time without exponential blowup,
        //    while preserving single-segment '*' vs cross-segment '**' semantics.
        var globOpts = new MapLibreOptions
        {
            HttpHeaderRules =
            [
                new MapHttpHeaderRule(
                    "**a**a**a**a**a**a**a**a**a**a**a**a**b",
                    [new MapHttpHeader("X-Pathological", "1")]),
                new MapHttpHeaderRule(
                    "https://tiles.example.com/*/tile.pbf",
                    [new MapHttpHeader("X-SingleSeg", "1")]),
            ],
        };
        using var globMock = new MockMapLibreEngine(options: globOpts);
        string adversarialUrl = "https://tiles.example.com/" + new string('a', 80) + "/c";
        var sw = System.Diagnostics.Stopwatch.StartNew();
        IReadOnlyList<MapHttpHeader> noMatch = globMock.SimulateHttpHeaders(MapResourceKind.Tile, adversarialUrl);
        sw.Stop();
        Assert.Empty(noMatch);
        Assert.True(sw.ElapsedMilliseconds < 250, $"Iterative DP glob should finish in <250 ms, took {sw.ElapsedMilliseconds} ms.");

        // '*' must not cross '/' while matching single segment
        Assert.Single(globMock.SimulateHttpHeaders(MapResourceKind.Tile, "https://tiles.example.com/v1/tile.pbf"));
        Assert.Empty(globMock.SimulateHttpHeaders(MapResourceKind.Tile, "https://tiles.example.com/v1/v2/tile.pbf"));
    }
}
