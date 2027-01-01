using Ravia.Maps;
using Xunit;

namespace Ravia.MapLibre.Tests;

public sealed class M5c2MapLibreComponentTests
{
    [Fact]
    public void MapLibreJsonHelpers_BuildsValidLayerVectorLineAndGpxGeoJson()
    {
        string layerJson = MapLibreJsonHelpers.BuildLayerJson(new MapLayerSpec(
            "route",
            MapLayerKind.Line,
            "route-src",
            PaintJson: """{"line-color":"#2563EB"}""",
            LayoutJson: """{"line-cap":"round"}""",
            SourceLayer: "roads",
            FilterJson: """["==","class","primary"]"""));
        Assert.Contains("\"id\":\"route\"", layerJson, StringComparison.Ordinal);
        Assert.Contains("\"type\":\"line\"", layerJson, StringComparison.Ordinal);
        Assert.Contains("\"source-layer\":\"roads\"", layerJson, StringComparison.Ordinal);

        string vecJson = MapLibreJsonHelpers.BuildVectorSourceJson(new MapVectorSourceSpec(
            "omt",
            Url: "https://maps.spotgide.com/data/v3.json",
            Tiles: ["https://maps.spotgide.com/data/v3/{z}/{x}/{y}.pbf"],
            MinZoom: 0,
            MaxZoom: 14));
        Assert.Contains("\"type\":\"vector\"", vecJson, StringComparison.Ordinal);
        Assert.Contains("\"maxzoom\":14", vecJson, StringComparison.Ordinal);

        const string gpxXml = """
            <gpx version="1.1">
              <wpt lat="50.054" lon="19.935"><name>Wawel</name></wpt>
              <trk><name>Walk</name><trkseg>
                <trkpt lat="50.061" lon="19.936"/>
                <trkpt lat="50.054" lon="19.935"/>
              </trkseg></trk>
            </gpx>
            """;
        GpxDocument gpx = GpxParser.Parse(gpxXml);
        string geoJson = MapLibreJsonHelpers.BuildGpxGeoJson(gpx);
        Assert.Contains("FeatureCollection", geoJson, StringComparison.Ordinal);
        Assert.Contains("LineString", geoJson, StringComparison.Ordinal);
        Assert.Contains("Wawel", geoJson, StringComparison.Ordinal);

        Assert.Equal("""{"type":"globe"}""", MapLibreJsonHelpers.GetProjectionJson(MapProjectionKind.Globe));
        Assert.Equal("""{"type":"mercator"}""", MapLibreJsonHelpers.GetProjectionJson(MapProjectionKind.Mercator));
    }
}
