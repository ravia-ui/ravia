using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Ravia.Gpu;
using Ravia.Testing;

namespace Ravia.Cli.Commands;

/// <summary>Icon / splash compositing geometry requested from <see cref="ISvgAssetRasterizer"/>.</summary>
internal enum AssetCompositionKind
{
    /// <summary>Full-bleed opaque backdrop encoded as 24-bit <c>RGB8</c> PNG (<c>IHDR colorType = 2</c>) for iOS AppIcon.</summary>
    OpaqueSquareRgb24 = 0,

    /// <summary>Transparent square canvas with centered aspect-preserved SVG artwork (iOS splash, Android foreground &amp; API 31 splash).</summary>
    TransparentCentered = 1,

    /// <summary>Transparent square canvas with a centered <c>44/48</c> opaque rounded-square plate (Android legacy <c>ic_launcher.png</c>).</summary>
    AndroidLegacySquare = 2,

    /// <summary>Transparent square canvas with a centered <c>44/48</c> opaque circular plate (Android legacy <c>ic_launcher_round.png</c>).</summary>
    AndroidLegacyCircle = 3,

    /// <summary>Transparent square canvas with an Apple HIG <c>824/1024</c> continuous rounded squircle plate (macOS <c>.icns</c> / <c>.iconset</c>).</summary>
    MacOsSquircle = 4,
}

/// <summary>Testable SVG-to-PNG rasterization seam backed by <see cref="RaviaOffscreenRenderer"/> (<c>resvg</c> + GPU SDF).</summary>
internal interface ISvgAssetRasterizer : IDisposable
{
    byte[] RenderPng(
        ReadOnlySpan<byte> svgUtf8Bytes,
        int canvasSizePx,
        int artworkBoxPx,
        AssetCompositionKind composition,
        byte bgR,
        byte bgG,
        byte bgB);
}

/// <summary>
/// Headless GPU rasterizer reusing <see cref="RaviaOffscreenRenderer"/> (<c>resvg</c> + SDF rounded-rect/circle shaders)
/// with explicit <see cref="RaviaOffscreenRenderer.ReleaseImage"/> hygiene after every output size.
/// </summary>
internal sealed class GpuOffscreenSvgAssetRasterizer : ISvgAssetRasterizer
{
    private RaviaOffscreenRenderer? _renderer;

    public byte[] RenderPng(
        ReadOnlySpan<byte> svgUtf8Bytes,
        int canvasSizePx,
        int artworkBoxPx,
        AssetCompositionKind composition,
        byte bgR,
        byte bgG,
        byte bgB)
    {
        if (canvasSizePx <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(canvasSizePx));
        }

        uint sizeU = (uint)canvasSizePx;
        if (_renderer is null)
        {
            _renderer = RaviaOffscreenRenderer.CreateStandalone(sizeU, sizeU);
        }
        else if (_renderer.PhysicalWidth != sizeU || _renderer.PhysicalHeight != sizeU)
        {
            _renderer.Resize(sizeU, sizeU, dpiScale: 1f);
        }

        uint clampedArt = (uint)Math.Clamp(artworkBoxPx, 1, canvasSizePx);
        ImageHandle svgHandle = _renderer.RasterizeSvgSync(svgUtf8Bytes, clampedArt, clampedArt);
        try
        {
            ColorToken backdrop = ColorToken.FromRgba(bgR, bgG, bgB, 255);
            float canvasF = canvasSizePx;
            float artF = clampedArt;

            if (composition == AssetCompositionKind.OpaqueSquareRgb24)
            {
                byte[] rgba = new byte[_renderer.RequiredRgba8ByteLength];
                _ = _renderer.RenderToRgba8(
                    (ref FrameBuilder b) => BuildPlateFrame(ref b, canvasF, plateSize: canvasF, cornerRadius: 0f, backdrop, fillRoot: true, artF, svgHandle),
                    rgba);
                return IcnsWriter.EncodeOpaqueRgb24Png(new RgbaImage(canvasSizePx, canvasSizePx, rgba), bgR, bgG, bgB);
            }

            using RaviaEncodedImage encoded = _renderer.RenderToPng((ref FrameBuilder b) =>
            {
                switch (composition)
                {
                    case AssetCompositionKind.TransparentCentered:
                        BuildTransparentArtworkFrame(ref b, canvasF, artF, svgHandle);
                        break;

                    case AssetCompositionKind.AndroidLegacySquare:
                        {
                            float plate = MathF.Max(2f, MathF.Round(canvasF * (44f / 48f)));
                            float radius = MathF.Max(1f, plate * 0.18f);
                            BuildPlateFrame(ref b, canvasF, plate, radius, backdrop, fillRoot: false, MathF.Min(artF, plate), svgHandle);
                            break;
                        }

                    case AssetCompositionKind.AndroidLegacyCircle:
                        {
                            float diameter = MathF.Max(2f, MathF.Round(canvasF * (44f / 48f)));
                            BuildPlateFrame(ref b, canvasF, diameter, diameter * 0.5f, backdrop, fillRoot: false, MathF.Min(artF, diameter), svgHandle);
                            break;
                        }

                    case AssetCompositionKind.MacOsSquircle:
                        {
                            float plate = canvasSizePx <= 32
                                ? MathF.Max(2f, canvasF - 4f)
                                : MathF.Max(2f, MathF.Round(canvasF * (824f / 1024f)));
                            float radius = MathF.Max(1.5f, plate * 0.225f);
                            BuildPlateFrame(ref b, canvasF, plate, radius, backdrop, fillRoot: false, MathF.Min(artF, plate), svgHandle);
                            break;
                        }
                }
            });

            return encoded.ToArray();
        }
        finally
        {
            _renderer.ReleaseImage(svgHandle);
        }
    }

    public void Dispose()
    {
        _renderer?.Dispose();
        _renderer = null;
    }

    private static void BuildTransparentArtworkFrame(
        ref FrameBuilder b,
        float canvasSize,
        float artSize,
        ImageHandle handle)
    {
        Style rootStyle = Style.Default with
        {
            Width = Dimension.Px(canvasSize),
            Height = Dimension.Px(canvasSize),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            Background = ColorToken.Transparent,
        };
        Style imgStyle = Style.Default with
        {
            Width = Dimension.Px(artSize),
            Height = Dimension.Px(artSize),
            ImageFit = ImageFit.Contain,
        };

        _ = b.OpenBox(in rootStyle);
        _ = b.Image(in imgStyle, ImageSource.FromHandle(handle), ImageFit.Contain);
        b.CloseBox();
    }

    private static void BuildPlateFrame(
        ref FrameBuilder b,
        float canvasSize,
        float plateSize,
        float cornerRadius,
        ColorToken backdrop,
        bool fillRoot,
        float artSize,
        ImageHandle handle)
    {
        Style rootStyle = Style.Default with
        {
            Width = Dimension.Px(canvasSize),
            Height = Dimension.Px(canvasSize),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            Background = fillRoot ? backdrop : ColorToken.Transparent,
        };
        Style imgStyle = Style.Default with
        {
            Width = Dimension.Px(artSize),
            Height = Dimension.Px(artSize),
            ImageFit = ImageFit.Contain,
        };

        _ = b.OpenBox(in rootStyle);
        if (fillRoot)
        {
            _ = b.Image(in imgStyle, ImageSource.FromHandle(handle), ImageFit.Contain);
        }
        else
        {
            Style plateStyle = Style.Default with
            {
                Width = Dimension.Px(plateSize),
                Height = Dimension.Px(plateSize),
                BorderRadius = new Corners(cornerRadius, cornerRadius, cornerRadius, cornerRadius),
                Overflow = OverflowMode.Clip,
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                Background = backdrop,
            };
            _ = b.OpenBox(in plateStyle);
            _ = b.Image(in imgStyle, ImageSource.FromHandle(handle), ImageFit.Contain);
            b.CloseBox();
        }

        b.CloseBox();
    }
}

/// <summary>Resolved target directories and parameters for <see cref="AssetsGenerator"/>.</summary>
internal sealed record AssetsGenerationPlan(
    string DisplayRootPath,
    string LayoutName,
    string IconSvgPath,
    string SplashSvgPath,
    string IconBackgroundHex,
    byte IconBgR,
    byte IconBgG,
    byte IconBgB,
    string SplashBackgroundHex,
    byte SplashBgR,
    byte SplashBgG,
    byte SplashBgB,
    float IconPaddingRatio,
    float SplashScaleRatio,
    string? IosRootDir,
    string? AndroidRootDir,
    string? MacOsIcnsPath,
    bool EmitIconset);

/// <summary>
/// Multi-platform single-SVG app icon, adaptive icon, native launch splash, and macOS <c>.icns</c>
/// generator plus CPU-only <c>--check</c> verifier.
/// </summary>
internal static partial class AssetsGenerator
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly (string Density, int LegacyIconPx, int AdaptiveForegroundPx, int SplashCanvasPx)[] AndroidDensities =
    [
        ("mdpi", 48, 108, 288),
        ("hdpi", 72, 162, 432),
        ("xhdpi", 96, 216, 576),
        ("xxhdpi", 144, 324, 864),
        ("xxxhdpi", 192, 432, 1152),
    ];

    private static readonly (string FileName, string ScaleLabel, int SizePx)[] IosSplashScales =
    [
        ("splash.png", "1x", 200),
        ("splash@2x.png", "2x", 400),
        ("splash@3x.png", "3x", 600),
    ];

    /// <summary>Parses a <c>#RRGGBB</c>, <c>#RGB</c>, or opaque <c>#RRGGBBAA</c> (<c>AA=FF</c>) color literal.</summary>
    public static bool TryParseOpaqueHexColor(
        string? rawHex,
        out byte r,
        out byte g,
        out byte b,
        out string normalizedHex,
        out string? error)
    {
        r = 0x0A;
        g = 0x0D;
        b = 0x12;
        normalizedHex = "#0A0D12";
        error = null;

        if (string.IsNullOrWhiteSpace(rawHex))
        {
            return true;
        }

        ReadOnlySpan<char> s = rawHex.AsSpan().Trim();
        if (s.StartsWith("#", StringComparison.Ordinal))
        {
            s = s[1..];
        }

        if (s.Length == 3)
        {
            if (!TryParseHexNibble(s[0], out int nr) ||
                !TryParseHexNibble(s[1], out int ng) ||
                !TryParseHexNibble(s[2], out int nb))
            {
                error = $"Invalid 3-digit hex color '{rawHex}'.";
                return false;
            }

            r = (byte)((nr << 4) | nr);
            g = (byte)((ng << 4) | ng);
            b = (byte)((nb << 4) | nb);
            normalizedHex = string.Create(CultureInfo.InvariantCulture, $"#{r:X2}{g:X2}{b:X2}");
            return true;
        }

        if (s.Length is 6 or 8)
        {
            if (!byte.TryParse(s[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r) ||
                !byte.TryParse(s[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g) ||
                !byte.TryParse(s[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
            {
                error = $"Invalid hex color '{rawHex}'.";
                return false;
            }

            if (s.Length == 8)
            {
                if (!byte.TryParse(s[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte a))
                {
                    error = $"Invalid 8-digit hex color '{rawHex}'.";
                    return false;
                }

                if (a != 255)
                {
                    error = $"Icon and splash background color '{rawHex}' must be opaque (alpha FF).";
                    return false;
                }
            }

            normalizedHex = string.Create(CultureInfo.InvariantCulture, $"#{r:X2}{g:X2}{b:X2}");
            return true;
        }

        error = $"Hex color '{rawHex}' must use #RGB, #RRGGBB, or opaque #RRGGBBFF format.";
        return false;
    }

    /// <summary>Executes full SVG rasterization and writes all configured platform icon and splash files.</summary>
    public static List<string> GenerateAll(AssetsGenerationPlan plan, ISvgAssetRasterizer rasterizer)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(rasterizer);

        byte[] iconSvgBytes = File.ReadAllBytes(plan.IconSvgPath);
        byte[] splashSvgBytes = string.Equals(plan.IconSvgPath, plan.SplashSvgPath, StringComparison.Ordinal)
            ? iconSvgBytes
            : File.ReadAllBytes(plan.SplashSvgPath);

        ValidateSvgNonEmpty(iconSvgBytes, plan.IconSvgPath);
        ValidateSvgNonEmpty(splashSvgBytes, plan.SplashSvgPath);

        var written = new List<string>(36);

        if (plan.IosRootDir is not null)
        {
            GenerateIosAssets(plan, iconSvgBytes, splashSvgBytes, rasterizer, written);
        }

        if (plan.AndroidRootDir is not null)
        {
            GenerateAndroidAssets(plan, iconSvgBytes, splashSvgBytes, rasterizer, written);
        }

        if (plan.MacOsIcnsPath is not null)
        {
            GenerateMacOsAssets(plan, iconSvgBytes, rasterizer, written);
        }

        return written;
    }

    private static void GenerateIosAssets(
        AssetsGenerationPlan plan,
        ReadOnlySpan<byte> iconSvgBytes,
        ReadOnlySpan<byte> splashSvgBytes,
        ISvgAssetRasterizer rasterizer,
        List<string> written)
    {
        string iosRoot = plan.IosRootDir!;
        string xcassetsDir = Path.Combine(iosRoot, "Assets.xcassets");
        string appIconDir = Path.Combine(xcassetsDir, "AppIcon.appiconset");
        string splashDir = Path.Combine(xcassetsDir, "Splash.imageset");
        string resourcesDir = Path.Combine(iosRoot, "Resources");

        Directory.CreateDirectory(appIconDir);
        Directory.CreateDirectory(splashDir);
        Directory.CreateDirectory(resourcesDir);

        WriteTextFile(Path.Combine(xcassetsDir, "Contents.json"), BuildXcodeCatalogRootJson(), written);
        WriteTextFile(Path.Combine(appIconDir, "Contents.json"), BuildIosAppIconContentsJson(), written);

        int iconArtPx = ComputePaddedBox(1024, plan.IconPaddingRatio);
        byte[] appIconRgb24 = rasterizer.RenderPng(
            iconSvgBytes,
            canvasSizePx: 1024,
            artworkBoxPx: iconArtPx,
            AssetCompositionKind.OpaqueSquareRgb24,
            plan.IconBgR,
            plan.IconBgG,
            plan.IconBgB);
        WriteBinaryFile(Path.Combine(appIconDir, "AppIcon-1024.png"), appIconRgb24, written);

        WriteTextFile(Path.Combine(splashDir, "Contents.json"), BuildIosSplashContentsJson(), written);
        for (int i = 0; i < IosSplashScales.Length; i++)
        {
            (string fileName, _, int sizePx) = IosSplashScales[i];
            int splashArtPx = Math.Max(1, (int)MathF.Round(sizePx * Math.Clamp(plan.SplashScaleRatio, 0.20f, 1.0f)));
            byte[] splashPng = rasterizer.RenderPng(
                splashSvgBytes,
                sizePx,
                splashArtPx,
                AssetCompositionKind.TransparentCentered,
                plan.SplashBgR,
                plan.SplashBgG,
                plan.SplashBgB);
            WriteBinaryFile(Path.Combine(splashDir, fileName), splashPng, written);
        }

        string storyboardXml = BuildIosLaunchScreenStoryboardXml(plan.SplashBgR, plan.SplashBgG, plan.SplashBgB);
        WriteTextFile(Path.Combine(resourcesDir, "LaunchScreen.storyboard"), storyboardXml, written);

        string infoPlistPath = Path.Combine(iosRoot, "Info.plist");
        if (File.Exists(infoPlistPath) && EnsureIosInfoPlistKeys(infoPlistPath))
        {
            written.Add(infoPlistPath);
        }
    }

    private static void GenerateAndroidAssets(
        AssetsGenerationPlan plan,
        ReadOnlySpan<byte> iconSvgBytes,
        ReadOnlySpan<byte> splashSvgBytes,
        ISvgAssetRasterizer rasterizer,
        List<string> written)
    {
        string androidRoot = plan.AndroidRootDir!;
        string resDir = Path.Combine(androidRoot, "Resources");

        for (int i = 0; i < AndroidDensities.Length; i++)
        {
            (string density, int legacyPx, int fgCanvasPx, int splashCanvasPx) = AndroidDensities[i];
            string mipmapDir = Path.Combine(resDir, "mipmap-" + density);
            string drawableDir = Path.Combine(resDir, "drawable-" + density);
            Directory.CreateDirectory(mipmapDir);
            Directory.CreateDirectory(drawableDir);

            int legacyPlatePx = Math.Max(2, (int)MathF.Round(legacyPx * (44f / 48f)));
            int legacySquareArtPx = ComputePaddedBox(legacyPlatePx, plan.IconPaddingRatio);
            byte[] legacySquare = rasterizer.RenderPng(
                iconSvgBytes,
                legacyPx,
                legacySquareArtPx,
                AssetCompositionKind.AndroidLegacySquare,
                plan.IconBgR,
                plan.IconBgG,
                plan.IconBgB);
            WriteBinaryFile(Path.Combine(mipmapDir, "ic_launcher.png"), legacySquare, written);

            int legacyRoundArtPx = Math.Max(1, (int)MathF.Round(legacyPlatePx * 0.72f * (1f - plan.IconPaddingRatio)));
            byte[] legacyRound = rasterizer.RenderPng(
                iconSvgBytes,
                legacyPx,
                legacyRoundArtPx,
                AssetCompositionKind.AndroidLegacyCircle,
                plan.IconBgR,
                plan.IconBgG,
                plan.IconBgB);
            WriteBinaryFile(Path.Combine(mipmapDir, "ic_launcher_round.png"), legacyRound, written);

            int safeZonePx = Math.Max(1, (int)MathF.Round(fgCanvasPx * (66f / 108f) * (1f - (2f * plan.IconPaddingRatio))));
            byte[] adaptiveFg = rasterizer.RenderPng(
                iconSvgBytes,
                fgCanvasPx,
                safeZonePx,
                AssetCompositionKind.TransparentCentered,
                plan.IconBgR,
                plan.IconBgG,
                plan.IconBgB);
            WriteBinaryFile(Path.Combine(mipmapDir, "ic_launcher_foreground.png"), adaptiveFg, written);

            float clampedSplashRatio = Math.Clamp(plan.SplashScaleRatio, 0.20f, 1.0f) * (192f / 288f);
            int splashArtPx = Math.Max(1, (int)MathF.Round(splashCanvasPx * clampedSplashRatio));
            byte[] splashPng = rasterizer.RenderPng(
                splashSvgBytes,
                splashCanvasPx,
                splashArtPx,
                AssetCompositionKind.TransparentCentered,
                plan.SplashBgR,
                plan.SplashBgG,
                plan.SplashBgB);
            WriteBinaryFile(Path.Combine(drawableDir, "ravia_splash_icon.png"), splashPng, written);
        }

        string anydpiDir = Path.Combine(resDir, "mipmap-anydpi-v26");
        string baseDrawableDir = Path.Combine(resDir, "drawable");
        string valuesDir = Path.Combine(resDir, "values");
        string valuesV31Dir = Path.Combine(resDir, "values-v31");
        Directory.CreateDirectory(anydpiDir);
        Directory.CreateDirectory(baseDrawableDir);
        Directory.CreateDirectory(valuesDir);
        Directory.CreateDirectory(valuesV31Dir);

        string adaptiveXml = BuildAndroidAdaptiveIconXml();
        WriteTextFile(Path.Combine(anydpiDir, "ic_launcher.xml"), adaptiveXml, written);
        WriteTextFile(Path.Combine(anydpiDir, "ic_launcher_round.xml"), adaptiveXml, written);
        WriteTextFile(Path.Combine(baseDrawableDir, "ravia_splash_legacy.xml"), BuildAndroidLegacySplashDrawableXml(), written);
        WriteTextFile(
            Path.Combine(valuesDir, "ic_launcher_background.xml"),
            BuildAndroidColorsXml(plan.IconBackgroundHex, plan.SplashBackgroundHex),
            written);
        WriteTextFile(Path.Combine(valuesDir, "styles.xml"), BuildAndroidBaseStylesXml(), written);
        WriteTextFile(Path.Combine(valuesV31Dir, "styles.xml"), BuildAndroidApi31StylesXml(), written);

        string manifestPath = Path.Combine(androidRoot, "AndroidManifest.xml");
        if (File.Exists(manifestPath))
        {
            PatchAndroidManifestIdempotent(manifestPath);
            written.Add(manifestPath);
        }
    }

    private static void GenerateMacOsAssets(
        AssetsGenerationPlan plan,
        ReadOnlySpan<byte> iconSvgBytes,
        ISvgAssetRasterizer rasterizer,
        List<string> written)
    {
        string icnsPath = plan.MacOsIcnsPath!;
        string parentDir = Path.GetDirectoryName(icnsPath) ?? Environment.CurrentDirectory;
        Directory.CreateDirectory(parentDir);

        var pngBySize = new Dictionary<int, byte[]>(7);
        foreach (int sizePx in IcnsWriter.UniquePixelSizes)
        {
            float platePx = sizePx <= 32
                ? MathF.Max(2f, sizePx - 4f)
                : MathF.Max(2f, MathF.Round(sizePx * (824f / 1024f)));
            int artPx = ComputePaddedBox((int)platePx, plan.IconPaddingRatio);
            pngBySize[sizePx] = rasterizer.RenderPng(
                iconSvgBytes,
                sizePx,
                artPx,
                AssetCompositionKind.MacOsSquircle,
                plan.IconBgR,
                plan.IconBgG,
                plan.IconBgB);
        }

        var chunks = new List<(string ChunkType, byte[] PngPayload)>(IcnsWriter.StandardChunks.Count);
        for (int i = 0; i < IcnsWriter.StandardChunks.Count; i++)
        {
            IcnsChunkSpec spec = IcnsWriter.StandardChunks[i];
            chunks.Add((spec.ChunkType, pngBySize[spec.PixelSize]));
        }

        byte[] icnsBytes = IcnsWriter.WriteIcns(chunks);
        WriteBinaryFile(icnsPath, icnsBytes, written);

        if (plan.EmitIconset)
        {
            string iconsetDir = Path.Combine(
                parentDir,
                Path.GetFileNameWithoutExtension(icnsPath) + ".iconset");
            Directory.CreateDirectory(iconsetDir);
            for (int i = 0; i < IcnsWriter.StandardChunks.Count; i++)
            {
                IcnsChunkSpec spec = IcnsWriter.StandardChunks[i];
                WriteBinaryFile(Path.Combine(iconsetDir, spec.IconsetFileName), pngBySize[spec.PixelSize], written);
            }
        }
    }

    internal static void PatchAndroidManifestIdempotent(string manifestPath)
    {
        XNamespace androidNs = "http://schemas.android.com/apk/res/android";
        XDocument doc = LoadXmlSafe(manifestPath);
        XElement root = doc.Root ?? throw new InvalidDataException($"'{manifestPath}' has no root <manifest> element.");
        if (root.Attribute(XNamespace.Xmlns + "android") is null)
        {
            root.SetAttributeValue(XNamespace.Xmlns + "android", androidNs.NamespaceName);
        }

        XElement? app = root.Element("application");
        if (app is null)
        {
            app = new XElement("application");
            root.Add(app);
        }

        app.SetAttributeValue(androidNs + "icon", "@mipmap/ic_launcher");
        app.SetAttributeValue(androidNs + "roundIcon", "@mipmap/ic_launcher_round");
        app.SetAttributeValue(androidNs + "theme", "@style/Theme.Ravia.Splash");

        var sb = new StringBuilder();
        using (var sw = new Utf8StringWriter(sb))
        {
            doc.Save(sw);
        }

        File.WriteAllText(manifestPath, sb.ToString() + Environment.NewLine, Utf8NoBom);
    }

    private static bool EnsureIosInfoPlistKeys(string infoPlistPath)
    {
        XDocument doc = LoadPlistXmlSafe(infoPlistPath);
        XElement? dict = doc.Root?.Element("dict");
        if (dict is null)
        {
            return false;
        }

        PlistUpsertOutcome launchOutcome = UpsertPlistStringKey(dict, "UILaunchStoryboardName", "LaunchScreen");
        PlistUpsertOutcome iconOutcome = UpsertPlistStringKey(dict, "XSAppIconAssets", "Assets.xcassets/AppIcon.appiconset");
        if (launchOutcome == PlistUpsertOutcome.Unchanged && iconOutcome == PlistUpsertOutcome.Unchanged)
        {
            return false;
        }

        bool anyModifiedExisting = launchOutcome == PlistUpsertOutcome.ModifiedExisting ||
            iconOutcome == PlistUpsertOutcome.ModifiedExisting;

        // Only use indentation-preserving text append when no existing key value was modified.
        if (!anyModifiedExisting)
        {
            string text = File.ReadAllText(infoPlistPath);
            int dictClose = text.LastIndexOf("</dict>", StringComparison.Ordinal);
            if (dictClose >= 0)
            {
                var insertions = new StringBuilder();
                if (launchOutcome == PlistUpsertOutcome.InsertedNew)
                {
                    insertions.Append("  <key>UILaunchStoryboardName</key>\n  <string>LaunchScreen</string>\n");
                }

                if (iconOutcome == PlistUpsertOutcome.InsertedNew)
                {
                    insertions.Append("  <key>XSAppIconAssets</key>\n  <string>Assets.xcassets/AppIcon.appiconset</string>\n");
                }

                if (insertions.Length > 0)
                {
                    string updated = text[..dictClose] + insertions + text[dictClose..];
                    File.WriteAllText(infoPlistPath, updated, Utf8NoBom);
                    return true;
                }
            }
        }

        var sb = new StringBuilder();
        using (var sw = new Utf8StringWriter(sb))
        {
            doc.Save(sw);
        }

        File.WriteAllText(infoPlistPath, sb + Environment.NewLine, Utf8NoBom);
        return true;
    }

    private enum PlistUpsertOutcome
    {
        Unchanged = 0,
        ModifiedExisting = 1,
        InsertedNew = 2,
    }

    private static PlistUpsertOutcome UpsertPlistStringKey(XElement dict, string keyName, string expectedValue)
    {
        List<XElement> children = dict.Elements().ToList();
        for (int i = 0; i < children.Count - 1; i++)
        {
            if (children[i].Name.LocalName == "key" &&
                string.Equals(children[i].Value, keyName, StringComparison.Ordinal))
            {
                if (string.Equals(children[i + 1].Name.LocalName, "string", StringComparison.Ordinal) &&
                    string.Equals(children[i + 1].Value, expectedValue, StringComparison.Ordinal))
                {
                    return PlistUpsertOutcome.Unchanged;
                }

                children[i + 1].Name = "string";
                children[i + 1].Value = expectedValue;
                return PlistUpsertOutcome.ModifiedExisting;
            }
        }

        dict.Add(new XElement("key", keyName), new XElement("string", expectedValue));
        return PlistUpsertOutcome.InsertedNew;
    }

    private static int ComputePaddedBox(int containerPx, float paddingRatio)
    {
        float clamped = Math.Clamp(paddingRatio, 0f, 0.40f);
        return Math.Max(1, (int)MathF.Round(containerPx * (1f - (2f * clamped))));
    }

    private static void ValidateSvgNonEmpty(byte[] svgBytes, string path)
    {
        if (svgBytes.Length == 0)
        {
            throw new InvalidDataException($"SVG file '{path}' is empty.");
        }

        string text = Encoding.UTF8.GetString(svgBytes);
        if (!text.Contains("<svg", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"File '{path}' does not contain an <svg> root element.");
        }
    }

    private static void WriteTextFile(string path, string content, List<string> written)
    {
        File.WriteAllText(path, content, Utf8NoBom);
        written.Add(path);
    }

    private static void WriteBinaryFile(string path, byte[] bytes, List<string> written)
    {
        File.WriteAllBytes(path, bytes);
        written.Add(path);
    }

    private static bool TryParseHexNibble(char c, out int value)
    {
        if (c is >= '0' and <= '9')
        {
            value = c - '0';
            return true;
        }

        if (c is >= 'a' and <= 'f')
        {
            value = 10 + (c - 'a');
            return true;
        }

        if (c is >= 'A' and <= 'F')
        {
            value = 10 + (c - 'A');
            return true;
        }

        value = 0;
        return false;
    }

    private static string BuildXcodeCatalogRootJson() =>
        """
        {
          "info": {
            "author": "xcode",
            "version": 1
          }
        }
        """ + "\n";

    private static string BuildIosAppIconContentsJson() =>
        """
        {
          "images": [
            {
              "filename": "AppIcon-1024.png",
              "idiom": "universal",
              "platform": "ios",
              "size": "1024x1024"
            }
          ],
          "info": {
            "author": "xcode",
            "version": 1
          }
        }
        """ + "\n";

    private static string BuildIosSplashContentsJson() =>
        """
        {
          "images": [
            {
              "filename": "splash.png",
              "idiom": "universal",
              "scale": "1x"
            },
            {
              "filename": "splash@2x.png",
              "idiom": "universal",
              "scale": "2x"
            },
            {
              "filename": "splash@3x.png",
              "idiom": "universal",
              "scale": "3x"
            }
          ],
          "info": {
            "author": "xcode",
            "version": 1
          }
        }
        """ + "\n";

    private static string BuildIosLaunchScreenStoryboardXml(byte bgR, byte bgG, byte bgB)
    {
        string rStr = (bgR / 255.0).ToString("F6", CultureInfo.InvariantCulture);
        string gStr = (bgG / 255.0).ToString("F6", CultureInfo.InvariantCulture);
        string bStr = (bgB / 255.0).ToString("F6", CultureInfo.InvariantCulture);

        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <document type="com.apple.InterfaceBuilder3.CocoaTouch.Storyboard.XIB" version="3.0" toolsVersion="22505" targetRuntime="iOS.CocoaTouch" propertyAccessControl="none" useAutolayout="YES" launchScreen="YES" useTraitCollections="YES" useSafeAreas="YES" colorMatched="YES" initialViewController="01J-lp-oVM">
                <device id="retina6_12" orientation="portrait" appearance="light"/>
                <dependencies>
                    <deployment identifier="iOS"/>
                    <plugIn identifier="com.apple.InterfaceBuilder.IBCocoaTouchPlugin" version="22504"/>
                    <capability name="Safe area layout guides" minToolsVersion="9.0"/>
                    <capability name="documents saved in the Xcode 8 format" minToolsVersion="8.0"/>
                </dependencies>
                <scenes>
                    <scene sceneID="EHf-IW-A2E">
                        <objects>
                            <viewController id="01J-lp-oVM" sceneMemberID="viewController">
                                <view key="view" contentMode="scaleToFill" id="Ze5-6b-2t3">
                                    <rect key="frame" x="0.0" y="0.0" width="393" height="852"/>
                                    <autoresizingMask key="autoresizingMask" widthSizable="YES" heightSizable="YES"/>
                                    <subviews>
                                        <imageView clipsSubviews="YES" userInteractionEnabled="NO" contentMode="scaleAspectFit" horizontalHuggingPriority="251" verticalHuggingPriority="251" image="Splash" translatesAutoresizingMaskIntoConstraints="NO" id="Rva-Sp-Img">
                                            <rect key="frame" x="96.5" y="326" width="200" height="200"/>
                                            <constraints>
                                                <constraint firstAttribute="width" constant="200" id="Rva-Sp-W"/>
                                                <constraint firstAttribute="height" constant="200" id="Rva-Sp-H"/>
                                            </constraints>
                                        </imageView>
                                    </subviews>
                                    <viewLayoutGuide key="safeArea" id="Bcu-3y-fUS"/>
                                    <color key="backgroundColor" red="{rStr}" green="{gStr}" blue="{bStr}" alpha="1" colorSpace="custom" customColorSpace="sRGB"/>
                                    <constraints>
                                        <constraint firstItem="Rva-Sp-Img" firstAttribute="centerX" secondItem="Ze5-6b-2t3" secondAttribute="centerX" id="Rva-Sp-CX"/>
                                        <constraint firstItem="Rva-Sp-Img" firstAttribute="centerY" secondItem="Ze5-6b-2t3" secondAttribute="centerY" id="Rva-Sp-CY"/>
                                    </constraints>
                                </view>
                            </viewController>
                            <placeholder placeholderIdentifier="IBFirstResponder" id="iYj-Kq-Ea1" userLabel="First Responder" sceneMemberID="firstResponder"/>
                        </objects>
                        <point key="canvasLocation" x="53" y="375"/>
                    </scene>
                </scenes>
                <resources>
                    <image name="Splash" width="200" height="200"/>
                </resources>
            </document>
            """ + "\n";
    }

    private static string BuildAndroidAdaptiveIconXml() =>
        """
        <?xml version="1.0" encoding="utf-8"?>
        <adaptive-icon xmlns:android="http://schemas.android.com/apk/res/android">
          <background android:drawable="@color/ic_launcher_background" />
          <foreground android:drawable="@mipmap/ic_launcher_foreground" />
        </adaptive-icon>
        """ + "\n";

    private static string BuildAndroidLegacySplashDrawableXml() =>
        """
        <?xml version="1.0" encoding="utf-8"?>
        <layer-list xmlns:android="http://schemas.android.com/apk/res/android">
          <item android:drawable="@color/ravia_splash_background" />
          <item android:gravity="center">
            <bitmap android:gravity="center" android:src="@drawable/ravia_splash_icon" />
          </item>
        </layer-list>
        """ + "\n";

    private static string BuildAndroidColorsXml(string iconBgHex, string splashBgHex) =>
        $"""
        <?xml version="1.0" encoding="utf-8"?>
        <resources>
          <color name="ic_launcher_background">{iconBgHex}</color>
          <color name="ravia_splash_background">{splashBgHex}</color>
        </resources>
        """ + "\n";

    private static string BuildAndroidBaseStylesXml() =>
        """
        <?xml version="1.0" encoding="utf-8"?>
        <resources>
          <style name="Theme.Ravia.Splash" parent="@android:style/Theme.DeviceDefault.NoActionBar">
            <item name="android:windowBackground">@drawable/ravia_splash_legacy</item>
            <item name="android:statusBarColor">@color/ravia_splash_background</item>
            <item name="android:navigationBarColor">@color/ravia_splash_background</item>
          </style>
        </resources>
        """ + "\n";

    private static string BuildAndroidApi31StylesXml() =>
        """
        <?xml version="1.0" encoding="utf-8"?>
        <resources>
          <style name="Theme.Ravia.Splash" parent="@android:style/Theme.DeviceDefault.NoActionBar">
            <item name="android:windowBackground">@color/ravia_splash_background</item>
            <item name="android:windowSplashScreenBackground">@color/ravia_splash_background</item>
            <item name="android:windowSplashScreenAnimatedIcon">@drawable/ravia_splash_icon</item>
            <item name="android:statusBarColor">@color/ravia_splash_background</item>
            <item name="android:navigationBarColor">@color/ravia_splash_background</item>
          </style>
        </resources>
        """ + "\n";

    private sealed class Utf8StringWriter(StringBuilder sb) : StringWriter(sb, CultureInfo.InvariantCulture)
    {
        public override Encoding Encoding => Utf8NoBom;
    }
}
