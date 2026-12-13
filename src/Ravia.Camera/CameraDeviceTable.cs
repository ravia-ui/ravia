using System.Globalization;
using System.Text;

namespace Ravia.Camera;

/// <summary>
/// Parses the tab-separated UTF-8 device table produced by the Swift (<c>ravia_camera_apple_copy_devices</c>) and
/// Kotlin (<c>RaviaCameraDevices.listDevices</c>) enumerators into <see cref="CameraDeviceInfo"/> values.
/// </summary>
/// <remarks>
/// One device per line: <c>id \t name \t facing \t lens \t focal35 \t torch \t virtual</c>, where <c>facing</c> is
/// the <see cref="CameraFacing"/> value, <c>lens</c> the <see cref="CameraLensKind"/> value (<c>0</c> = classify from
/// <c>focal35</c>), <c>focal35</c> an invariant-culture float, and <c>torch</c>/<c>virtual</c> are <c>0</c>/<c>1</c>.
/// Malformed rows are skipped. Enumeration never requires camera permission.
/// </remarks>
public static class CameraDeviceTable
{
    /// <summary>Number of tab-separated columns per row.</summary>
    public const int ColumnCount = 7;

    /// <summary>Parses a UTF-8 table (as copied out of native memory).</summary>
    public static CameraDeviceInfo[] Parse(ReadOnlySpan<byte> utf8Table) =>
        utf8Table.IsEmpty ? [] : Parse(Encoding.UTF8.GetString(utf8Table));

    /// <summary>Parses a device table string; malformed rows are skipped.</summary>
    public static CameraDeviceInfo[] Parse(string? table)
    {
        if (string.IsNullOrEmpty(table))
        {
            return [];
        }

        var devices = new List<CameraDeviceInfo>(4);
        foreach (string rawLine in table.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r');
            if (line.Length > 0 && TryParseRow(line, out CameraDeviceInfo info))
            {
                devices.Add(info);
            }
        }

        return [.. devices];
    }

    /// <summary>Parses a single row; returns <c>false</c> for malformed input.</summary>
    public static bool TryParseRow(string row, out CameraDeviceInfo info)
    {
        info = default;
        string[] cols = row.Split('\t');
        if (cols.Length != ColumnCount || cols[0].Length == 0)
        {
            return false;
        }

        if (!int.TryParse(cols[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int facing) ||
            facing < 0 || facing > (int)CameraFacing.External ||
            !int.TryParse(cols[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int lens) ||
            lens < 0 || lens > (int)CameraLensKind.Virtual ||
            !float.TryParse(cols[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float focal35) ||
            !float.IsFinite(focal35) ||
            !TryParseBit(cols[5], out bool torch) ||
            !TryParseBit(cols[6], out bool isVirtual))
        {
            return false;
        }

        var facingValue = (CameraFacing)facing;
        CameraLensKind kind = (CameraLensKind)lens;
        if (kind == CameraLensKind.Unknown)
        {
            kind = facingValue == CameraFacing.External ? CameraLensKind.External : ClassifyLens(focal35);
        }

        string name = cols[1].Length > 0 ? cols[1] : cols[0];
        info = new CameraDeviceInfo(cols[0], name, facingValue, torch)
        {
            Lens = kind,
            Equivalent35mmFocalLength = focal35 > 0f ? focal35 : 0f,
            IsVirtual = isVirtual,
        };
        return true;
    }

    /// <summary>
    /// Classifies a 35 mm-equivalent focal length: <c>≤ 0</c> Unknown, <c>&lt; 20</c> UltraWide, <c>&lt; 40</c> Wide,
    /// otherwise Telephoto.
    /// </summary>
    public static CameraLensKind ClassifyLens(float equivalent35mmFocalLength) => equivalent35mmFocalLength switch
    {
        <= 0f => CameraLensKind.Unknown,
        < 20f => CameraLensKind.UltraWide,
        < 40f => CameraLensKind.Wide,
        _ => CameraLensKind.Telephoto,
    };

    /// <summary>
    /// 35 mm-equivalent focal length from a physical focal length and sensor size (Android:
    /// <c>f × 43.27 / diagonal</c>); <c>0</c> when inputs are unusable.
    /// </summary>
    public static float Equivalent35mm(float focalLengthMm, float sensorWidthMm, float sensorHeightMm)
    {
        float diagonal = MathF.Sqrt((sensorWidthMm * sensorWidthMm) + (sensorHeightMm * sensorHeightMm));
        return focalLengthMm > 0f && diagonal > 0f ? focalLengthMm * 43.27f / diagonal : 0f;
    }

    /// <summary>Formats one row in the native wire format (used by fakes and tests; tabs/newlines in names are replaced).</summary>
    public static string FormatRow(in CameraDeviceInfo info) =>
        string.Join(
            '\t',
            info.DeviceId,
            Sanitize(info.DisplayName),
            ((int)info.Facing).ToString(CultureInfo.InvariantCulture),
            ((int)info.Lens).ToString(CultureInfo.InvariantCulture),
            info.Equivalent35mmFocalLength.ToString("0.###", CultureInfo.InvariantCulture),
            info.HasTorch ? "1" : "0",
            info.IsVirtual ? "1" : "0");

    private static string Sanitize(string value) => value.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');

    private static bool TryParseBit(string value, out bool bit)
    {
        bit = value == "1";
        return value is "0" or "1";
    }
}
