using System.Globalization;
using System.Text;
using System.Text.Json;
using Ravia.Maps;

namespace Ravia.MapLibre;

/// <summary>AOT-safe JSON and GeoJSON builders for MapLibre sources, layers, and GPX tracks (zero reflection).</summary>
public static class MapLibreJsonHelpers
{
    private const string MercatorProjectionJson = """{"type":"mercator"}""";
    private const string GlobeProjectionJson = """{"type":"globe"}""";

    /// <summary>Returns the canonical MapLibre root <c>projection</c> JSON value.</summary>
    public static string GetProjectionJson(MapProjectionKind projection) =>
        projection == MapProjectionKind.Globe ? GlobeProjectionJson : MercatorProjectionJson;

    /// <summary>Returns the canonical MapLibre layer type string for <paramref name="kind"/>.</summary>
    public static string GetLayerTypeString(MapLayerKind kind) => kind switch
    {
        MapLayerKind.Fill => "fill",
        MapLayerKind.Line => "line",
        MapLayerKind.Circle => "circle",
        MapLayerKind.Symbol => "symbol",
        MapLayerKind.Raster => "raster",
        MapLayerKind.FillExtrusion => "fill-extrusion",
        MapLayerKind.Background => "background",
        MapLayerKind.Heatmap => "heatmap",
        MapLayerKind.Hillshade => "hillshade",
        _ => "line",
    };

    /// <summary>Builds an AOT-safe MapLibre style layer JSON object from <paramref name="spec"/>.</summary>
    public static string BuildLayerJson(in MapLayerSpec spec)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Id);
        using var stream = new MemoryStream(256);
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("id", spec.Id);
            writer.WriteString("type", GetLayerTypeString(spec.Kind));
            if (spec.Kind != MapLayerKind.Background && !string.IsNullOrWhiteSpace(spec.SourceId))
            {
                writer.WriteString("source", spec.SourceId);
            }

            if (!string.IsNullOrWhiteSpace(spec.SourceLayer))
            {
                writer.WriteString("source-layer", spec.SourceLayer);
            }

            if (!string.IsNullOrWhiteSpace(spec.PaintJson))
            {
                writer.WritePropertyName("paint");
                writer.WriteRawValue(spec.PaintJson);
            }

            if (!string.IsNullOrWhiteSpace(spec.LayoutJson))
            {
                writer.WritePropertyName("layout");
                writer.WriteRawValue(spec.LayoutJson);
            }

            if (!string.IsNullOrWhiteSpace(spec.FilterJson))
            {
                writer.WritePropertyName("filter");
                writer.WriteRawValue(spec.FilterJson);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Builds an AOT-safe MapLibre vector source JSON definition from <paramref name="spec"/>.</summary>
    public static string BuildVectorSourceJson(in MapVectorSourceSpec spec)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Id);
        using var stream = new MemoryStream(256);
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "vector");
            if (!string.IsNullOrWhiteSpace(spec.Url))
            {
                writer.WriteString("url", spec.Url);
            }

            if (spec.Tiles is { Length: > 0 })
            {
                writer.WriteStartArray("tiles");
                for (int i = 0; i < spec.Tiles.Length; i++)
                {
                    writer.WriteStringValue(spec.Tiles[i]);
                }

                writer.WriteEndArray();
            }

            writer.WriteNumber("minzoom", Math.Clamp(spec.MinZoom, 0.0, 22.0));
            writer.WriteNumber("maxzoom", Math.Clamp(spec.MaxZoom, 0.0, 22.0));
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Serializes a polyline of WGS-84 <paramref name="points"/> into a GeoJSON <c>LineString</c> feature.</summary>
    public static string BuildLineStringGeoJson(ReadOnlySpan<GeoPoint> points, string? name = null)
    {
        using var stream = new MemoryStream(Math.Max(128, points.Length * 24));
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "Feature");
            writer.WriteStartObject("properties");
            if (!string.IsNullOrEmpty(name))
            {
                writer.WriteString("name", name);
            }

            writer.WriteEndObject();
            writer.WriteStartObject("geometry");
            writer.WriteString("type", "LineString");
            writer.WriteStartArray("coordinates");
            for (int i = 0; i < points.Length; i++)
            {
                GeoPoint pt = points[i];
                if (!pt.IsFinite)
                {
                    continue;
                }

                writer.WriteStartArray();
                writer.WriteNumberValue(pt.Longitude);
                writer.WriteNumberValue(pt.Latitude);
                writer.WriteEndArray();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Converts a parsed <see cref="GpxDocument"/> into a GeoJSON <c>FeatureCollection</c> of track lines and waypoints.</summary>
    public static string BuildGpxGeoJson(GpxDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        using var stream = new MemoryStream(512);
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "FeatureCollection");
            writer.WriteStartArray("features");

            for (int t = 0; t < document.Tracks.Count; t++)
            {
                GpxTrack track = document.Tracks[t];
                for (int s = 0; s < track.Segments.Count; s++)
                {
                    IReadOnlyList<GpxPoint> pts = track.Segments[s];
                    if (pts.Count < 2)
                    {
                        continue;
                    }

                    writer.WriteStartObject();
                    writer.WriteString("type", "Feature");
                    writer.WriteStartObject("properties");
                    if (!string.IsNullOrEmpty(track.Name))
                    {
                        writer.WriteString("name", track.Name);
                    }

                    writer.WriteString("kind", "track");
                    writer.WriteEndObject();
                    writer.WriteStartObject("geometry");
                    writer.WriteString("type", "LineString");
                    writer.WriteStartArray("coordinates");
                    for (int p = 0; p < pts.Count; p++)
                    {
                        writer.WriteStartArray();
                        writer.WriteNumberValue(pts[p].Longitude);
                        writer.WriteNumberValue(pts[p].Latitude);
                        writer.WriteEndArray();
                    }

                    writer.WriteEndArray();
                    writer.WriteEndObject();
                    writer.WriteEndObject();
                }
            }

            for (int w = 0; w < document.Waypoints.Count; w++)
            {
                GpxWaypoint wp = document.Waypoints[w];
                writer.WriteStartObject();
                writer.WriteString("type", "Feature");
                writer.WriteStartObject("properties");
                if (!string.IsNullOrEmpty(wp.Name))
                {
                    writer.WriteString("name", wp.Name);
                }

                writer.WriteString("kind", "waypoint");
                writer.WriteEndObject();
                writer.WriteStartObject("geometry");
                writer.WriteString("type", "Point");
                writer.WriteStartArray("coordinates");
                writer.WriteNumberValue(wp.Longitude);
                writer.WriteNumberValue(wp.Latitude);
                writer.WriteEndArray();
                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Extracts the serialized <c>"properties"</c> object JSON from a GeoJSON feature string, or <c>"{}"</c>.</summary>
    internal static string ExtractFeaturePropertiesJson(string featureGeoJson)
    {
        if (string.IsNullOrWhiteSpace(featureGeoJson))
        {
            return "{}";
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(featureGeoJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("properties", out JsonElement props) &&
                props.ValueKind == JsonValueKind.Object)
            {
                return props.GetRawText();
            }
        }
        catch (JsonException)
        {
            // Keep resilient fallback on malformed external feature strings.
        }

        return "{}";
    }

    internal static string FormatDouble(double value) =>
        value.ToString("G17", CultureInfo.InvariantCulture);

    /// <summary>Returns the canonical MapLibre JSON string for layer visibility (<c>"\"visible\""</c> or <c>"\"none\""</c>).</summary>
    internal static string VisibilityJson(bool visible) => visible ? "\"visible\"" : "\"none\"";

    /// <summary>
    /// Merges top-level keys from <paramref name="patchJson"/> into <paramref name="existingJson"/>
    /// without runtime reflection (NativeAOT-safe).
    /// </summary>
    internal static string MergeFeatureStateJson(string? existingJson, string patchJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(patchJson);
        using JsonDocument patchDoc = JsonDocument.Parse(patchJson);
        if (patchDoc.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("Feature state JSON must be a JSON object.", nameof(patchJson));
        }

        var merged = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(existingJson))
        {
            using JsonDocument existingDoc = JsonDocument.Parse(existingJson);
            if (existingDoc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty prop in existingDoc.RootElement.EnumerateObject())
                {
                    merged[prop.Name] = prop.Value.GetRawText();
                }
            }
        }

        foreach (JsonProperty prop in patchDoc.RootElement.EnumerateObject())
        {
            merged[prop.Name] = prop.Value.GetRawText();
        }

        return WriteRawObjectDictionary(merged);
    }

    /// <summary>Removes <paramref name="stateKey"/> from a feature-state JSON object without runtime reflection.</summary>
    internal static string RemoveFeatureStateKeyJson(string? existingJson, string stateKey)
    {
        if (string.IsNullOrWhiteSpace(existingJson))
        {
            return "{}";
        }

        using JsonDocument existingDoc = JsonDocument.Parse(existingJson);
        if (existingDoc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return "{}";
        }

        var remaining = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonProperty prop in existingDoc.RootElement.EnumerateObject())
        {
            if (!string.Equals(prop.Name, stateKey, StringComparison.Ordinal))
            {
                remaining[prop.Name] = prop.Value.GetRawText();
            }
        }

        return WriteRawObjectDictionary(remaining);
    }

    private static string WriteRawObjectDictionary(Dictionary<string, string> entries)
    {
        if (entries.Count == 0)
        {
            return "{}";
        }

        using var stream = new MemoryStream(128);
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (KeyValuePair<string, string> kvp in entries)
            {
                writer.WritePropertyName(kvp.Key);
                writer.WriteRawValue(kvp.Value);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>
    /// Builds an AOT-safe MapLibre geo-referenced <c>"image"</c> source JSON definition with GeoJSON
    /// <c>[longitude, latitude]</c> corner coordinates ordered clockwise from top-left.
    /// </summary>
    public static string BuildImageSourceJson(in MapImageQuad coordinates, string url)
    {
        coordinates.ValidateOrThrow(nameof(coordinates));
        ArgumentException.ThrowIfNullOrWhiteSpace(url);

        using var stream = new MemoryStream(256);
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "image");
            writer.WriteString("url", url);
            writer.WriteStartArray("coordinates");
            WriteLonLatPair(writer, coordinates.TopLeft);
            WriteLonLatPair(writer, coordinates.TopRight);
            WriteLonLatPair(writer, coordinates.BottomRight);
            WriteLonLatPair(writer, coordinates.BottomLeft);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>
    /// Parses a GeoJSON <c>FeatureCollection</c> JSON document (such as from cluster children/leaves
    /// queries) into a list of <see cref="MapSourceFeature"/> items without runtime reflection.
    /// </summary>
    internal static IReadOnlyList<MapSourceFeature> ParseFeatureCollectionToSourceFeatures(string sourceId, string featureCollectionJson)
    {
        if (string.IsNullOrWhiteSpace(featureCollectionJson))
        {
            return Array.Empty<MapSourceFeature>();
        }

        using JsonDocument doc = JsonDocument.Parse(featureCollectionJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Object ||
            !doc.RootElement.TryGetProperty("features", out JsonElement featuresEl) ||
            featuresEl.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<MapSourceFeature>();
        }

        int count = featuresEl.GetArrayLength();
        if (count == 0)
        {
            return Array.Empty<MapSourceFeature>();
        }

        var list = new MapSourceFeature[count];
        int index = 0;
        foreach (JsonElement featureEl in featuresEl.EnumerateArray())
        {
            string raw = featureEl.GetRawText();
            string props = featureEl.ValueKind == JsonValueKind.Object &&
                           featureEl.TryGetProperty("properties", out JsonElement pEl) &&
                           pEl.ValueKind == JsonValueKind.Object
                ? pEl.GetRawText()
                : "{}";
            list[index++] = new MapSourceFeature(sourceId, null, raw, props);
        }

        return list;
    }

    private static void WriteLonLatPair(Utf8JsonWriter writer, GeoPoint pt)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(pt.Longitude);
        writer.WriteNumberValue(pt.Latitude);
        writer.WriteEndArray();
    }
}
