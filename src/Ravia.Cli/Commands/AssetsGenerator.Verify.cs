using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Ravia.Testing;

namespace Ravia.Cli.Commands;

internal static partial class AssetsGenerator
{
    /// <summary>
    /// CPU-only verification of all expected platform icon/splash files (<c>ravia assets --check</c>).
    /// Never initializes a GPU device or <see cref="ISvgAssetRasterizer"/>.
    /// </summary>
    public static (List<string> CheckedFiles, List<AssetCheckFailure> Failures) VerifyAssets(AssetsGenerationPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var checkedFiles = new List<string>(36);
        var failures = new List<AssetCheckFailure>();

        if (!File.Exists(plan.IconSvgPath))
        {
            failures.Add(new AssetCheckFailure("source", ToDisplayRel(plan.DisplayRootPath, plan.IconSvgPath), "Source icon SVG does not exist."));
        }

        if (!File.Exists(plan.SplashSvgPath))
        {
            failures.Add(new AssetCheckFailure("source", ToDisplayRel(plan.DisplayRootPath, plan.SplashSvgPath), "Source splash SVG does not exist."));
        }

        if (plan.IosRootDir is not null)
        {
            VerifyIosAssets(plan, checkedFiles, failures);
        }

        if (plan.AndroidRootDir is not null)
        {
            VerifyAndroidAssets(plan, checkedFiles, failures);
        }

        if (plan.MacOsIcnsPath is not null)
        {
            VerifyMacOsAssets(plan, checkedFiles, failures);
        }

        if (failures.Count > 0 && IsZeroPlatformsMissingAssets(plan))
        {
            failures.Insert(0, new AssetCheckFailure(
                "assets",
                "Platforms/",
                "Platform assets have not been generated yet; run 'ravia assets generate' to materialize Platforms/ icon and splash assets."));
        }

        return (checkedFiles, failures);
    }

    private static bool IsZeroPlatformsMissingAssets(AssetsGenerationPlan plan)
    {
        string baseDir = Directory.Exists(plan.DisplayRootPath)
            ? plan.DisplayRootPath
            : Path.GetDirectoryName(plan.DisplayRootPath) ?? Environment.CurrentDirectory;
        string platformsDir = Path.Combine(baseDir, "Platforms");
        if (Directory.Exists(platformsDir))
        {
            return false;
        }

        string platformsPrefix = platformsDir + Path.DirectorySeparatorChar;
        return (plan.IosRootDir is not null && plan.IosRootDir.StartsWith(platformsPrefix, StringComparison.OrdinalIgnoreCase)) ||
            (plan.AndroidRootDir is not null && plan.AndroidRootDir.StartsWith(platformsPrefix, StringComparison.OrdinalIgnoreCase)) ||
            (plan.MacOsIcnsPath is not null && plan.MacOsIcnsPath.StartsWith(platformsPrefix, StringComparison.OrdinalIgnoreCase));
    }

    private static void VerifyIosAssets(
        AssetsGenerationPlan plan,
        List<string> checkedFiles,
        List<AssetCheckFailure> failures)
    {
        string iosRoot = plan.IosRootDir!;
        string xcRootJson = Path.Combine(iosRoot, "Assets.xcassets", "Contents.json");
        VerifyJsonFile("ios", plan.DisplayRootPath, xcRootJson, requiredSubstrings: ["\"xcode\""], checkedFiles, failures);

        string appIconJson = Path.Combine(iosRoot, "Assets.xcassets", "AppIcon.appiconset", "Contents.json");
        VerifyJsonFile(
            "ios",
            plan.DisplayRootPath,
            appIconJson,
            requiredSubstrings: ["\"AppIcon-1024.png\"", "\"1024x1024\"", "\"ios\""],
            checkedFiles,
            failures);

        string appIconPng = Path.Combine(iosRoot, "Assets.xcassets", "AppIcon.appiconset", "AppIcon-1024.png");
        VerifyPngFile(
            "ios",
            plan.DisplayRootPath,
            appIconPng,
            expectedSizePx: 1024,
            requireOpaqueRgb24: true,
            checkedFiles,
            failures);

        string splashJson = Path.Combine(iosRoot, "Assets.xcassets", "Splash.imageset", "Contents.json");
        VerifyJsonFile(
            "ios",
            plan.DisplayRootPath,
            splashJson,
            requiredSubstrings: ["\"splash.png\"", "\"splash@2x.png\"", "\"splash@3x.png\""],
            checkedFiles,
            failures);

        for (int i = 0; i < IosSplashScales.Length; i++)
        {
            (string fileName, _, int sizePx) = IosSplashScales[i];
            VerifyPngFile(
                "ios",
                plan.DisplayRootPath,
                Path.Combine(iosRoot, "Assets.xcassets", "Splash.imageset", fileName),
                expectedSizePx: sizePx,
                requireOpaqueRgb24: false,
                checkedFiles,
                failures);
        }

        string storyboardPath = Path.Combine(iosRoot, "Resources", "LaunchScreen.storyboard");
        checkedFiles.Add(storyboardPath);
        if (!File.Exists(storyboardPath))
        {
            failures.Add(new AssetCheckFailure("ios", ToDisplayRel(plan.DisplayRootPath, storyboardPath), "Missing LaunchScreen.storyboard."));
        }
        else
        {
            try
            {
                XDocument doc = LoadXmlSafe(storyboardPath);
                bool hasSplashImage = doc.Descendants("imageView")
                    .Any(e => string.Equals((string?)e.Attribute("image"), "Splash", StringComparison.Ordinal));
                if (!hasSplashImage)
                {
                    failures.Add(new AssetCheckFailure("ios", ToDisplayRel(plan.DisplayRootPath, storyboardPath), "LaunchScreen.storyboard is missing imageView referencing image='Splash'."));
                }

                XElement? bgColor = doc.Descendants("color")
                    .FirstOrDefault(e => string.Equals((string?)e.Attribute("key"), "backgroundColor", StringComparison.Ordinal));
                if (bgColor is null || !MatchesStoryboardColor(bgColor, plan.SplashBgR, plan.SplashBgG, plan.SplashBgB))
                {
                    failures.Add(new AssetCheckFailure(
                        "ios",
                        ToDisplayRel(plan.DisplayRootPath, storyboardPath),
                        $"LaunchScreen.storyboard backgroundColor does not match expected {plan.SplashBackgroundHex}."));
                }
            }
            catch (Exception ex)
            {
                failures.Add(new AssetCheckFailure("ios", ToDisplayRel(plan.DisplayRootPath, storyboardPath), $"Invalid XML: {ex.Message}"));
            }
        }

        string infoPlist = Path.Combine(iosRoot, "Info.plist");
        if (File.Exists(infoPlist))
        {
            checkedFiles.Add(infoPlist);
            string relPlist = ToDisplayRel(plan.DisplayRootPath, infoPlist);
            try
            {
                XDocument plistDoc = LoadPlistXmlSafe(infoPlist);
                XElement? dict = plistDoc.Root is { Name.LocalName: "plist" } plistRoot
                    ? plistRoot.Element("dict")
                    : null;
                if (dict is null)
                {
                    failures.Add(new AssetCheckFailure("ios", relPlist, "Info.plist is missing root <plist><dict> element."));
                }
                else
                {
                    if (!TryGetPlistDictString(dict, "XSAppIconAssets", out string? iconCatalog) ||
                        !string.Equals(iconCatalog, "Assets.xcassets/AppIcon.appiconset", StringComparison.Ordinal))
                    {
                        failures.Add(new AssetCheckFailure("ios", relPlist, "Info.plist is missing XSAppIconAssets = Assets.xcassets/AppIcon.appiconset."));
                    }

                    if (!TryGetPlistDictString(dict, "UILaunchStoryboardName", out string? storyboardName) ||
                        !string.Equals(storyboardName, "LaunchScreen", StringComparison.Ordinal))
                    {
                        failures.Add(new AssetCheckFailure("ios", relPlist, "Info.plist is missing UILaunchStoryboardName = LaunchScreen."));
                    }
                }
            }
            catch (Exception ex)
            {
                failures.Add(new AssetCheckFailure("ios", relPlist, $"Malformed Info.plist XML: {ex.Message}"));
            }
        }
    }

    private static void VerifyAndroidAssets(
        AssetsGenerationPlan plan,
        List<string> checkedFiles,
        List<AssetCheckFailure> failures)
    {
        string androidRoot = plan.AndroidRootDir!;
        string resDir = Path.Combine(androidRoot, "Resources");

        for (int i = 0; i < AndroidDensities.Length; i++)
        {
            (string density, int legacyPx, int fgPx, int splashPx) = AndroidDensities[i];
            string mipmapDir = Path.Combine(resDir, "mipmap-" + density);
            VerifyPngFile("android", plan.DisplayRootPath, Path.Combine(mipmapDir, "ic_launcher.png"), legacyPx, requireOpaqueRgb24: false, checkedFiles, failures);
            VerifyPngFile("android", plan.DisplayRootPath, Path.Combine(mipmapDir, "ic_launcher_round.png"), legacyPx, requireOpaqueRgb24: false, checkedFiles, failures);
            VerifyPngFile("android", plan.DisplayRootPath, Path.Combine(mipmapDir, "ic_launcher_foreground.png"), fgPx, requireOpaqueRgb24: false, checkedFiles, failures);
            VerifyPngFile("android", plan.DisplayRootPath, Path.Combine(resDir, "drawable-" + density, "ravia_splash_icon.png"), splashPx, requireOpaqueRgb24: false, checkedFiles, failures);
        }

        VerifyXmlFile("android", plan.DisplayRootPath, Path.Combine(resDir, "mipmap-anydpi-v26", "ic_launcher.xml"), ["@color/ic_launcher_background", "@mipmap/ic_launcher_foreground"], forbiddenSubstrings: [], checkedFiles, failures);
        VerifyXmlFile("android", plan.DisplayRootPath, Path.Combine(resDir, "mipmap-anydpi-v26", "ic_launcher_round.xml"), ["@color/ic_launcher_background", "@mipmap/ic_launcher_foreground"], forbiddenSubstrings: [], checkedFiles, failures);
        VerifyXmlFile("android", plan.DisplayRootPath, Path.Combine(resDir, "drawable", "ravia_splash_legacy.xml"), ["@color/ravia_splash_background", "@drawable/ravia_splash_icon"], forbiddenSubstrings: [], checkedFiles, failures);
        VerifyXmlFile(
            "android",
            plan.DisplayRootPath,
            Path.Combine(resDir, "values", "ic_launcher_background.xml"),
            [plan.IconBackgroundHex, plan.SplashBackgroundHex, "ic_launcher_background", "ravia_splash_background"],
            forbiddenSubstrings: [],
            checkedFiles,
            failures);
        VerifyXmlFile(
            "android",
            plan.DisplayRootPath,
            Path.Combine(resDir, "values", "styles.xml"),
            ["Theme.Ravia.Splash", "@android:style/Theme.DeviceDefault.NoActionBar", "@drawable/ravia_splash_legacy"],
            forbiddenSubstrings: ["AppCompat"],
            checkedFiles,
            failures);
        VerifyXmlFile(
            "android",
            plan.DisplayRootPath,
            Path.Combine(resDir, "values-v31", "styles.xml"),
            ["Theme.Ravia.Splash", "@android:style/Theme.DeviceDefault.NoActionBar", "@color/ravia_splash_background", "android:windowSplashScreenBackground", "android:windowSplashScreenAnimatedIcon"],
            forbiddenSubstrings: ["AppCompat", "@drawable/ravia_splash_legacy"],
            checkedFiles,
            failures);

        string manifestPath = Path.Combine(androidRoot, "AndroidManifest.xml");
        if (File.Exists(manifestPath))
        {
            VerifyXmlFile(
                "android",
                plan.DisplayRootPath,
                manifestPath,
                ["@mipmap/ic_launcher", "@mipmap/ic_launcher_round", "@style/Theme.Ravia.Splash"],
                forbiddenSubstrings: ["AppCompat"],
                checkedFiles,
                failures);
        }
    }

    private static void VerifyMacOsAssets(
        AssetsGenerationPlan plan,
        List<string> checkedFiles,
        List<AssetCheckFailure> failures)
    {
        string icnsPath = plan.MacOsIcnsPath!;
        checkedFiles.Add(icnsPath);
        if (!File.Exists(icnsPath))
        {
            failures.Add(new AssetCheckFailure("macos", ToDisplayRel(plan.DisplayRootPath, icnsPath), "Missing AppIcon.icns."));
        }
        else
        {
            byte[] icnsBytes = File.ReadAllBytes(icnsPath);
            if (!IcnsWriter.ValidateStandardMacOsIcns(icnsBytes, out string? icnsErr))
            {
                failures.Add(new AssetCheckFailure("macos", ToDisplayRel(plan.DisplayRootPath, icnsPath), icnsErr ?? "Invalid .icns container."));
            }
        }

        if (plan.EmitIconset)
        {
            string parentDir = Path.GetDirectoryName(icnsPath) ?? Environment.CurrentDirectory;
            string iconsetDir = Path.Combine(parentDir, Path.GetFileNameWithoutExtension(icnsPath) + ".iconset");
            for (int i = 0; i < IcnsWriter.StandardChunks.Count; i++)
            {
                IcnsChunkSpec spec = IcnsWriter.StandardChunks[i];
                VerifyPngFile(
                    "macos",
                    plan.DisplayRootPath,
                    Path.Combine(iconsetDir, spec.IconsetFileName),
                    spec.PixelSize,
                    requireOpaqueRgb24: false,
                    checkedFiles,
                    failures);
            }
        }
    }

    private static void VerifyPngFile(
        string target,
        string displayRoot,
        string path,
        int expectedSizePx,
        bool requireOpaqueRgb24,
        List<string> checkedFiles,
        List<AssetCheckFailure> failures)
    {
        checkedFiles.Add(path);
        string rel = ToDisplayRel(displayRoot, path);
        if (!File.Exists(path))
        {
            failures.Add(new AssetCheckFailure(target, rel, $"Missing PNG asset (expected {expectedSizePx}x{expectedSizePx})."));
            return;
        }

        byte[] bytes = File.ReadAllBytes(path);
        if (!IcnsWriter.TryInspectPngHeader(bytes, out int w, out int h, out byte depth, out byte colorType, out bool hasTrns, out string? hdrErr))
        {
            failures.Add(new AssetCheckFailure(target, rel, hdrErr ?? "Invalid PNG header."));
            return;
        }

        if (w != expectedSizePx || h != expectedSizePx)
        {
            failures.Add(new AssetCheckFailure(target, rel, $"Expected {expectedSizePx}x{expectedSizePx} PNG, found {w}x{h}."));
            return;
        }

        if (requireOpaqueRgb24 && (colorType != 2 || depth != 8 || hasTrns))
        {
            failures.Add(new AssetCheckFailure(target, rel, $"iOS AppIcon must be 24-bit opaque RGB8 (colorType=2, no tRNS), found colorType={colorType}, bitDepth={depth}, hasTrns={hasTrns}."));
            return;
        }

        try
        {
            _ = PngCodec.Decode(bytes);
        }
        catch (Exception ex)
        {
            failures.Add(new AssetCheckFailure(target, rel, $"Corrupted PNG payload: {ex.Message}"));
        }
    }

    private static void VerifyJsonFile(
        string target,
        string displayRoot,
        string path,
        ReadOnlySpan<string> requiredSubstrings,
        List<string> checkedFiles,
        List<AssetCheckFailure> failures)
    {
        checkedFiles.Add(path);
        string rel = ToDisplayRel(displayRoot, path);
        if (!File.Exists(path))
        {
            failures.Add(new AssetCheckFailure(target, rel, "Missing Contents.json."));
            return;
        }

        string text = File.ReadAllText(path);
        try
        {
            using JsonDocument doc = JsonDocument.Parse(text);
            _ = doc.RootElement;
        }
        catch (Exception ex)
        {
            failures.Add(new AssetCheckFailure(target, rel, $"Invalid JSON: {ex.Message}"));
            return;
        }

        for (int i = 0; i < requiredSubstrings.Length; i++)
        {
            if (!text.Contains(requiredSubstrings[i], StringComparison.Ordinal))
            {
                failures.Add(new AssetCheckFailure(target, rel, $"Missing required token {requiredSubstrings[i]}."));
                return;
            }
        }
    }

    private static void VerifyXmlFile(
        string target,
        string displayRoot,
        string path,
        ReadOnlySpan<string> requiredSubstrings,
        ReadOnlySpan<string> forbiddenSubstrings,
        List<string> checkedFiles,
        List<AssetCheckFailure> failures)
    {
        checkedFiles.Add(path);
        string rel = ToDisplayRel(displayRoot, path);
        if (!File.Exists(path))
        {
            failures.Add(new AssetCheckFailure(target, rel, "Missing XML resource file."));
            return;
        }

        string text = File.ReadAllText(path);
        try
        {
            _ = ParseXmlSafe(text);
        }
        catch (Exception ex)
        {
            failures.Add(new AssetCheckFailure(target, rel, $"Malformed XML: {ex.Message}"));
            return;
        }

        for (int i = 0; i < requiredSubstrings.Length; i++)
        {
            if (!text.Contains(requiredSubstrings[i], StringComparison.OrdinalIgnoreCase))
            {
                failures.Add(new AssetCheckFailure(target, rel, $"Missing expected XML attribute/value '{requiredSubstrings[i]}'."));
                return;
            }
        }

        for (int i = 0; i < forbiddenSubstrings.Length; i++)
        {
            if (text.Contains(forbiddenSubstrings[i], StringComparison.OrdinalIgnoreCase))
            {
                failures.Add(new AssetCheckFailure(target, rel, $"Contains forbidden reference '{forbiddenSubstrings[i]}'."));
                return;
            }
        }
    }

    private static bool MatchesStoryboardColor(XElement colorEl, byte expectedR, byte expectedG, byte expectedB)
    {
        if (!float.TryParse((string?)colorEl.Attribute("red"), NumberStyles.Float, CultureInfo.InvariantCulture, out float r) ||
            !float.TryParse((string?)colorEl.Attribute("green"), NumberStyles.Float, CultureInfo.InvariantCulture, out float g) ||
            !float.TryParse((string?)colorEl.Attribute("blue"), NumberStyles.Float, CultureInfo.InvariantCulture, out float b))
        {
            return false;
        }

        return MathF.Abs(r - (expectedR / 255f)) <= 0.005f &&
            MathF.Abs(g - (expectedG / 255f)) <= 0.005f &&
            MathF.Abs(b - (expectedB / 255f)) <= 0.005f;
    }

    private static string ToDisplayRel(string rootPath, string filePath)
    {
        string baseDir = Directory.Exists(rootPath)
            ? rootPath
            : Path.GetDirectoryName(rootPath) ?? Environment.CurrentDirectory;
        return Path.GetRelativePath(baseDir, filePath).Replace('\\', '/');
    }

    internal static XDocument LoadXmlSafe(string path)
    {
        using FileStream stream = File.OpenRead(path);
        using var reader = XmlReader.Create(stream, CreateSafeXmlReaderSettings());
        return XDocument.Load(reader);
    }

    internal static XDocument ParseXmlSafe(string xmlText)
    {
        using var sr = new StringReader(xmlText);
        using var reader = XmlReader.Create(sr, CreateSafeXmlReaderSettings());
        return XDocument.Load(reader);
    }

    internal static XDocument LoadPlistXmlSafe(string path)
    {
        using FileStream stream = File.OpenRead(path);
        using var reader = XmlReader.Create(
            stream,
            new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Parse,
                XmlResolver = null,
                MaxCharactersFromEntities = 1024,
            });
        return XDocument.Load(reader);
    }

    private static XmlReaderSettings CreateSafeXmlReaderSettings() =>
        new()
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        };

    private static bool TryGetPlistDictString(XElement dict, string keyName, out string? stringValue)
    {
        stringValue = null;
        List<XElement> children = dict.Elements().ToList();
        for (int i = 0; i < children.Count; i++)
        {
            XElement el = children[i];
            if (!string.Equals(el.Name.LocalName, "key", StringComparison.Ordinal))
            {
                continue;
            }

            if (i + 1 >= children.Count || string.Equals(children[i + 1].Name.LocalName, "key", StringComparison.Ordinal))
            {
                if (string.Equals(el.Value, keyName, StringComparison.Ordinal))
                {
                    return false;
                }

                continue;
            }

            XElement valEl = children[++i];
            if (string.Equals(el.Value, keyName, StringComparison.Ordinal))
            {
                if (!string.Equals(valEl.Name.LocalName, "string", StringComparison.Ordinal))
                {
                    return false;
                }

                stringValue = valEl.Value;
                return true;
            }
        }

        return false;
    }
}
