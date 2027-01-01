using Ravia.Maps;
using Xunit;

namespace Ravia.MapLibre.Tests;

public sealed class M5c3aMapLibreTier1ComponentTests
{
    // Must-Fail #7: Runtime layer mutation, feature state (all 4 ID kinds + -0.0), pre-style FIFO queue, CancellationToken & style reload/failure.
    [Fact]
    public async Task M5c3a_RuntimeLayerMutation_FeatureState_PreStyleQueue_And_Cancellation()
    {
        // MapFeatureId structural equality & canonical keys
        Assert.Equal("7", MapFeatureId.FromInt64(7).ToCanonicalKey());
        Assert.Equal("7", MapFeatureId.FromUInt64(7UL).ToCanonicalKey());
        Assert.Equal("7", MapFeatureId.FromDouble(7.0).ToCanonicalKey());
        Assert.Equal("0", MapFeatureId.FromDouble(-0.0).ToCanonicalKey());
        Assert.Equal(MapFeatureId.FromDouble(0.0), MapFeatureId.FromDouble(-0.0));
        Assert.NotEqual(MapFeatureId.FromInt64(7), MapFeatureId.FromString("7"));
        Assert.Throws<ArgumentOutOfRangeException>(() => MapFeatureId.FromDouble(double.NaN));

        // Pre-style FIFO queuing + CancellationToken + flush on CompleteStyleLoad
        using var mock = new MockMapLibreEngine(autoLoadStyle: false);
        using var ctrl = new MapLibreController(new GeoPoint(50.0647, 19.9450), zoom: 12.0, engineFactory: _ => mock);
        ctrl.SetStyleUrl("https://example.com/style.json");

        using var cts = new CancellationTokenSource();
        Task addSrc = ctrl.SetGeoJsonSourceAsync("s1", """{"type":"FeatureCollection","features":[]}""");
        Task addA = ctrl.AddLayerAsync(new MapLayerSpec("layer-a", MapLayerKind.Line, "s1", PaintJson: """{"line-color":"#111111"}"""));
        Task addB = ctrl.AddLayerAsync(new MapLayerSpec("layer-b", MapLayerKind.Line, "s1"));
        Task cancelledOp = ctrl.SetPaintPropertyAsync("layer-a", "line-width", "8", cts.Token);
        cts.Cancel();
        Task setColor = ctrl.SetPaintPropertyAsync("layer-a", "line-color", "\"#EF4444\"");
        Task setVis = ctrl.SetLayerVisibilityAsync("layer-a", false);
        Task setFilter = ctrl.SetLayerFilterAsync("layer-a", """["==","$type","LineString"]""");
        Task moveB = ctrl.MoveLayerAsync("layer-b", "layer-a");
        Task setFs = ctrl.SetFeatureStateAsync(new MapFeatureTarget("s1", MapFeatureId.FromInt64(42)), """{"hover":true,"score":9}""");
        Task rmFsKey = ctrl.RemoveFeatureStateAsync(new MapFeatureTarget("s1", MapFeatureId.FromDouble(42.0)), "score");

        OperationCanceledException oce = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledOp);
        Assert.Equal(cts.Token, oce.CancellationToken);

        mock.CompleteStyleLoad();
        mock.DrainEventsOnUiThread();

        await Task.WhenAll(addSrc, addA, addB, setColor, setVis, setFilter, moveB, setFs, rmFsKey);

        Assert.Equal("\"#EF4444\"", await ctrl.GetLayerPropertyAsync("layer-a", "line-color"));
        Assert.Null(await ctrl.GetLayerPropertyAsync("layer-a", "line-width"));

        // Reset paint & filter via null
        await ctrl.SetPaintPropertyAsync("layer-a", "line-color", null);
        await ctrl.SetLayerFilterAsync("layer-a", null);
        Assert.Null(await ctrl.GetLayerPropertyAsync("layer-a", "line-color"));
        Assert.Null(await ctrl.GetLayerPropertyAsync("layer-a", "filter"));

        // Z-order and source listing
        IReadOnlyList<MapStyleLayerInfo> layers = await ctrl.ListLayersAsync();
        Assert.Equal(["layer-b", "layer-a"], layers.Select(l => l.Id).ToArray());
        Assert.False(layers[1].Visible);

        IReadOnlyList<MapStyleSourceInfo> sources = await ctrl.ListSourcesAsync();
        Assert.Single(sources);
        Assert.Equal(MapStyleSourceKind.GeoJson, sources[0].Kind);

        // Feature state canonical match (42 == 42.0 == "42") & key removal + whole source reset
        string fs = await ctrl.GetFeatureStateAsync(new MapFeatureTarget("s1", MapFeatureId.FromString("42")));
        Assert.Contains("\"hover\":true", fs, StringComparison.Ordinal);
        Assert.DoesNotContain("score", fs, StringComparison.Ordinal);

        await ctrl.SetFeatureStateAsync(new MapFeatureTarget("s1", MapFeatureId.FromUInt64(99UL)), """{"active":1}""");
        await ctrl.RemoveFeatureStateAsync(new MapFeatureTarget("s1"));
        Assert.Equal("{}", await ctrl.GetFeatureStateAsync(new MapFeatureTarget("s1", MapFeatureId.FromUInt64(99UL))));

        // Validation errors on FeatureState
        await Assert.ThrowsAsync<ArgumentException>(() => ctrl.SetFeatureStateAsync(new MapFeatureTarget("s1"), "{}"));
        await Assert.ThrowsAsync<ArgumentException>(() => ctrl.RemoveFeatureStateAsync(new MapFeatureTarget("s1"), stateKey: "hover"));

        // Superseded style load faults stale queued ops cleanly
        ctrl.SetStyleUrl("https://example.com/style-2.json");
        Task staleOp = ctrl.SetLayerVisibilityAsync("layer-a", true);
        ctrl.SetStyleUrl("https://example.com/style-3.json");
        await Assert.ThrowsAsync<InvalidOperationException>(() => staleOp);
    }

    [Fact]
    public async Task M5c3a_UnavailableEngine_Tier1_Methods_FailCleanly()
    {
        var unavailable = new UnavailableMapLibreEngine("test-unavailable");
        using var ctrl = new MapLibreController(engineFactory: _ => unavailable);

        ctrl.SetBounds(new MapCameraBoundsOptions { MinZoom = 3.0 });
        await Assert.ThrowsAsync<DllNotFoundException>(() => ctrl.GetBoundsAsync());
        await Assert.ThrowsAsync<DllNotFoundException>(() => ctrl.CameraForBoundsAsync(new GeoBounds(50.0, 19.0, 51.0, 20.0)));
        Assert.Empty(await ctrl.ListLayersAsync());
        Assert.Empty(await ctrl.ListSourcesAsync());
        Assert.Equal("{}", await ctrl.GetFeatureStateAsync(new MapFeatureTarget("s", MapFeatureId.FromInt64(1))));
        await Assert.ThrowsAsync<DllNotFoundException>(() => ctrl.GetLayerPropertyAsync("l", "line-color"));

        // Pre-cancelled CancellationToken must return canceled tasks instead of DllNotFoundException or empty success.
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        CancellationToken canceled = cts.Token;

        Assert.Equal(canceled, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.GetBoundsAsync(canceled))).CancellationToken);
        Assert.Equal(canceled, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.CameraForBoundsAsync(new GeoBounds(50.0, 19.0, 51.0, 20.0), ct: canceled))).CancellationToken);
        Assert.Equal(canceled, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.SetLayerPropertyAsync("l", "line-color", "\"#fff\"", canceled))).CancellationToken);
        Assert.Equal(canceled, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.ListLayersAsync(canceled))).CancellationToken);
        Assert.Equal(canceled, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.ListSourcesAsync(canceled))).CancellationToken);
        Assert.Equal(canceled, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.GetFeatureStateAsync(new MapFeatureTarget("s", MapFeatureId.FromInt64(1)), canceled))).CancellationToken);
        Assert.Equal(canceled, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.QueryRenderedFeaturesAsync(10f, 10f, ct: canceled))).CancellationToken);
        Assert.Equal(canceled, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unavailable.QueryRenderedFeaturesInBoxAsync(0f, 0f, 20f, 20f, ct: canceled))).CancellationToken);
    }

    [Fact]
    public void M5c3a_MockEngine_StyleFailAndReload_DoesNotWedgeHasPendingWork()
    {
        using var mock = new MockMapLibreEngine(autoLoadStyle: false);
        mock.SetStyleUrl("https://example.com/a.json");
        mock.CompleteStyleLoad();
        Assert.True(mock.HasPendingWork);

        mock.SimulateStyleLoadFailure("network down");
        mock.DemandFrameOnUiThread();
        _ = mock.AcquireAndStashFrameOnUiThread();
        mock.DrainEventsOnUiThread();
        Assert.False(mock.HasPendingWork);

        mock.CompleteStyleLoad();
        mock.SetStyleJson("""{"version":8,"sources":{},"layers":[]}""");
        mock.DemandFrameOnUiThread();
        _ = mock.AcquireAndStashFrameOnUiThread();
        mock.DrainEventsOnUiThread();
        Assert.False(mock.HasPendingWork);
    }
}
