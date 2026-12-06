using System.Globalization;
using System.Xml;

namespace Ravia.Maps;

/// <summary>
/// NativeAOT-compatible streaming GPX 1.0/1.1 parser built over <see cref="XmlReader"/> (zero
/// reflection, zero <c>XmlSerializer</c>, <see cref="DtdProcessing.Prohibit"/> XXE protection).
/// </summary>
public static class GpxParser
{
    private static readonly XmlReaderSettings SafeReaderSettings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        IgnoreWhitespace = true,
    };

    /// <summary>Parses GPX 1.0/1.1 XML text into a <see cref="GpxDocument"/>.</summary>
    public static GpxDocument Parse(string gpxXml)
    {
        ArgumentNullException.ThrowIfNull(gpxXml);
        using var sr = new StringReader(gpxXml);
        using XmlReader reader = XmlReader.Create(sr, SafeReaderSettings);
        return Parse(reader);
    }

    /// <summary>Parses GPX 1.0/1.1 XML from <paramref name="stream"/> into a <see cref="GpxDocument"/>.</summary>
    public static GpxDocument Parse(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using XmlReader reader = XmlReader.Create(stream, SafeReaderSettings);
        return Parse(reader);
    }

    /// <summary>Parses GPX 1.0/1.1 XML from an existing <see cref="XmlReader"/>.</summary>
    public static GpxDocument Parse(XmlReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        string? docName = null;
        var tracks = new List<GpxTrack>();
        var routes = new List<GpxRoute>();
        var waypoints = new List<GpxWaypoint>();

        if (!reader.Read())
        {
            return new GpxDocument(null, tracks, routes, waypoints);
        }

        while (!reader.EOF)
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                if (!reader.Read())
                {
                    break;
                }

                continue;
            }

            string localName = reader.LocalName;
            if (string.Equals(localName, "metadata", StringComparison.OrdinalIgnoreCase))
            {
                docName ??= ReadMetadataName(reader);
            }
            else if (string.Equals(localName, "name", StringComparison.OrdinalIgnoreCase) && reader.Depth == 1)
            {
                string val = reader.ReadElementContentAsString().Trim();
                docName ??= val;
                continue;
            }
            else if (string.Equals(localName, "wpt", StringComparison.OrdinalIgnoreCase))
            {
                GpxWaypoint? wpt = ReadWaypoint(reader);
                if (wpt is not null)
                {
                    waypoints.Add(wpt);
                }
            }
            else if (string.Equals(localName, "trk", StringComparison.OrdinalIgnoreCase))
            {
                tracks.Add(ReadTrack(reader));
            }
            else if (string.Equals(localName, "rte", StringComparison.OrdinalIgnoreCase))
            {
                routes.Add(ReadRoute(reader));
            }

            if (!reader.Read())
            {
                break;
            }
        }

        return new GpxDocument(docName, tracks, routes, waypoints);
    }

    private static string? ReadMetadataName(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            return null;
        }

        int depth = reader.Depth;
        string? name = null;
        if (!reader.Read())
        {
            return null;
        }

        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
            {
                break;
            }

            if (reader.NodeType == XmlNodeType.Element &&
                reader.Depth == depth + 1 &&
                string.Equals(reader.LocalName, "name", StringComparison.OrdinalIgnoreCase))
            {
                name = reader.ReadElementContentAsString().Trim();
                continue;
            }

            if (!reader.Read())
            {
                break;
            }
        }

        return name;
    }

    private static GpxWaypoint? ReadWaypoint(XmlReader reader)
    {
        bool hasCoords = TryReadLatLonAttributes(reader, out double lat, out double lon);
        if (reader.IsEmptyElement)
        {
            return hasCoords ? new GpxWaypoint(lat, lon) : null;
        }

        int depth = reader.Depth;
        string? name = null;
        string? desc = null;
        double? ele = null;

        if (!reader.Read())
        {
            return hasCoords ? new GpxWaypoint(lat, lon) : null;
        }

        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
            {
                break;
            }

            if (reader.NodeType == XmlNodeType.Element && reader.Depth == depth + 1)
            {
                if (string.Equals(reader.LocalName, "name", StringComparison.OrdinalIgnoreCase))
                {
                    name = reader.ReadElementContentAsString().Trim();
                    continue;
                }

                if (string.Equals(reader.LocalName, "desc", StringComparison.OrdinalIgnoreCase))
                {
                    desc = reader.ReadElementContentAsString().Trim();
                    continue;
                }

                if (string.Equals(reader.LocalName, "ele", StringComparison.OrdinalIgnoreCase))
                {
                    string raw = reader.ReadElementContentAsString().Trim();
                    if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
                        double.IsFinite(parsed))
                    {
                        ele = parsed;
                    }

                    continue;
                }
            }

            if (!reader.Read())
            {
                break;
            }
        }

        return hasCoords ? new GpxWaypoint(lat, lon, name, desc, ele) : null;
    }

    private static GpxTrack ReadTrack(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            return new GpxTrack(null, Array.Empty<IReadOnlyList<GpxPoint>>());
        }

        int depth = reader.Depth;
        string? name = null;
        var segments = new List<IReadOnlyList<GpxPoint>>();

        if (!reader.Read())
        {
            return new GpxTrack(null, segments);
        }

        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
            {
                break;
            }

            if (reader.NodeType == XmlNodeType.Element)
            {
                if (string.Equals(reader.LocalName, "name", StringComparison.OrdinalIgnoreCase) && reader.Depth == depth + 1)
                {
                    name = reader.ReadElementContentAsString().Trim();
                    continue;
                }

                if (string.Equals(reader.LocalName, "trkseg", StringComparison.OrdinalIgnoreCase))
                {
                    GpxPoint[] seg = ReadPointSequence(reader, "trkpt");
                    if (seg.Length > 0)
                    {
                        segments.Add(seg);
                    }
                }
            }

            if (!reader.Read())
            {
                break;
            }
        }

        return new GpxTrack(name, segments);
    }

    private static GpxRoute ReadRoute(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            return new GpxRoute(null, Array.Empty<GpxPoint>());
        }

        int depth = reader.Depth;
        string? name = null;
        var points = new List<GpxPoint>();

        if (!reader.Read())
        {
            return new GpxRoute(null, points.ToArray());
        }

        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
            {
                break;
            }

            if (reader.NodeType == XmlNodeType.Element)
            {
                if (string.Equals(reader.LocalName, "name", StringComparison.OrdinalIgnoreCase) && reader.Depth == depth + 1)
                {
                    name = reader.ReadElementContentAsString().Trim();
                    continue;
                }

                if (string.Equals(reader.LocalName, "rtept", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryReadPointElement(reader, out GpxPoint pt))
                    {
                        points.Add(pt);
                    }
                }
            }

            if (!reader.Read())
            {
                break;
            }
        }

        return new GpxRoute(name, points.ToArray());
    }

    private static GpxPoint[] ReadPointSequence(XmlReader reader, string pointTagName)
    {
        if (reader.IsEmptyElement)
        {
            return Array.Empty<GpxPoint>();
        }

        int depth = reader.Depth;
        var points = new List<GpxPoint>();

        if (!reader.Read())
        {
            return Array.Empty<GpxPoint>();
        }

        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
            {
                break;
            }

            if (reader.NodeType == XmlNodeType.Element &&
                string.Equals(reader.LocalName, pointTagName, StringComparison.OrdinalIgnoreCase) &&
                TryReadPointElement(reader, out GpxPoint pt))
            {
                points.Add(pt);
            }

            if (!reader.Read())
            {
                break;
            }
        }

        return points.ToArray();
    }

    private static bool TryReadPointElement(XmlReader reader, out GpxPoint point)
    {
        bool hasCoords = TryReadLatLonAttributes(reader, out double lat, out double lon);
        if (reader.IsEmptyElement)
        {
            point = hasCoords ? new GpxPoint(lat, lon) : default;
            return hasCoords;
        }

        int depth = reader.Depth;
        double? ele = null;
        DateTimeOffset? time = null;

        if (!reader.Read())
        {
            point = hasCoords ? new GpxPoint(lat, lon) : default;
            return hasCoords;
        }

        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
            {
                break;
            }

            if (reader.NodeType == XmlNodeType.Element && reader.Depth == depth + 1)
            {
                if (string.Equals(reader.LocalName, "ele", StringComparison.OrdinalIgnoreCase))
                {
                    string raw = reader.ReadElementContentAsString().Trim();
                    if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
                        double.IsFinite(parsed))
                    {
                        ele = parsed;
                    }

                    continue;
                }

                if (string.Equals(reader.LocalName, "time", StringComparison.OrdinalIgnoreCase))
                {
                    string raw = reader.ReadElementContentAsString().Trim();
                    if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsed))
                    {
                        time = parsed.ToUniversalTime();
                    }

                    continue;
                }
            }

            if (!reader.Read())
            {
                break;
            }
        }

        point = hasCoords ? new GpxPoint(lat, lon, ele, time) : default;
        return hasCoords;
    }

    private static bool TryReadLatLonAttributes(XmlReader reader, out double lat, out double lon)
    {
        lat = 0.0;
        lon = 0.0;
        string? rawLat = reader.GetAttribute("lat");
        string? rawLon = reader.GetAttribute("lon");
        if (string.IsNullOrWhiteSpace(rawLat) || string.IsNullOrWhiteSpace(rawLon))
        {
            return false;
        }

        return double.TryParse(rawLat, NumberStyles.Float, CultureInfo.InvariantCulture, out lat) &&
            double.TryParse(rawLon, NumberStyles.Float, CultureInfo.InvariantCulture, out lon) &&
            double.IsFinite(lat) &&
            double.IsFinite(lon) &&
            lat >= -90.0 && lat <= 90.0 &&
            lon >= -180.0 && lon <= 180.0;
    }
}
