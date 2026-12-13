namespace Ravia.Learn.Snippets;

/// <summary>Compile-checked documentation snippets for Lane A4 (<c>M11d</c>): Zero-GC ThumbHash, BlurHash &amp; Image Cross-Fade Transitions.</summary>
public sealed class LaneAW4Snippets
{
    /// <summary>Canonical landscape ThumbHash placeholder (base64, 19 bytes).</summary>
    public const string SampleThumbHash = "4CcGbJaAh4dyiIh4eHeGgKcHiA==";

    /// <summary>Canonical Wolt BlurHash placeholder (4x3 base83).</summary>
    public const string SampleBlurHash = "LEHV6nWB2yk8pyo0adR*.7kCMdnj";

    /// <summary>Decodes a <c>ThumbHash</c> directly into a stack-allocated <c>RGBA8</c> buffer with 0 B GC.</summary>
    public static bool DecodeThumbHashZeroGc(out int width, out int height, out float aspectRatio)
    {
        Span<byte> rgba = stackalloc byte[ThumbHashDecoder.MaxRgbaBytes];
        if (ThumbHashDecoder.TryDecodeBase64(SampleThumbHash, rgba, out width, out height) &&
            ThumbHashDecoder.TryGetAspectRatioBase64(SampleThumbHash, out aspectRatio))
        {
            return true;
        }

        aspectRatio = 0f;
        return false;
    }

    /// <summary>Decodes a <c>BlurHash</c> directly into a stack-allocated <c>RGBA8</c> buffer with 0 B GC.</summary>
    public static bool DecodeBlurHashZeroGc()
    {
        Span<byte> rgba = stackalloc byte[BlurHashDecoder.DefaultRgbaBytes];
        return BlurHashDecoder.TryDecode(
            SampleBlurHash,
            BlurHashDecoder.DefaultWidth,
            BlurHashDecoder.DefaultHeight,
            rgba);
    }

    /// <summary>Emits a fluent <c>&lt;Image&gt;</c> node with <c>ThumbHash</c>, <c>BlurHash</c>, and a 180 ms GPU cross-fade.</summary>
    public static uint RenderPlaceholderImage(ref FrameBuilder b, ComponentId selfId, in ImageSource photoSource)
    {
        Style cardImageStyle = Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(192f),
            BorderRadius = Corners.All(12f),
        };

        return b.Image(
            in cardImageStyle,
            in photoSource,
            fitOverride: ImageFit.Cover,
            placeholderBackground: ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            componentId: selfId,
            stableKey: 401u,
            altText: "Alpine ridge at sunset",
            gapless: true,
            thumbHash: SampleThumbHash,
            blurHash: SampleBlurHash,
            transitionMs: 180);
    }
}
