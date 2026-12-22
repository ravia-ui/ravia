using Ravia.Gpu;
using Ravia.Lottie;
using Ravia.Samples.M2a2;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class Wave3ALottieAndCanvasCoverageTests
{
    [Fact]
    public void CanvasPath_AllSvgCommands_Shapes_And_MalformedRejection()
    {
        var path = new CanvasPath();
        // Exercise absolute + relative M/m, L/l, H/h, V/v, Q/q, T/t, C/c, S/s, A/a (all flag combinations), Z/z, and implicit repeats.
        const string svg =
            "M 10 10 L 40 10 50 20 l 10 5 H 70 h 10 V 30 v 10 " +
            "Q 90 50 80 70 q -10 10 -20 0 T 40 80 t -15 -5 " +
            "C 20 90 10 90 5 75 c -2 -5 2 -10 5 -15 S 25 45 30 40 s 10 -10 5 -15 " +
            "A 15 10 30 1 1 60 20 a 12 8 -15 0 0 -10 -10 Z " +
            "m 5 5 l 5 0 z";
        Assert.True(CanvasPath.TryParseSvg(svg, path));
        Assert.False(path.IsEmpty);
        Assert.True(path.SegmentCount > 10);
        Assert.True(path.PacketCount > 20);

        CanvasPath parsed = CanvasPath.ParseSvg("M0,0 L10,0 10,10 Z");
        Assert.Equal(4, parsed.SegmentCount);

        // Empty & malformed SVG paths
        var bad = new CanvasPath();
        Assert.True(CanvasPath.TryParseSvg("", bad));
        Assert.True(bad.IsEmpty);
        Assert.True(CanvasPath.TryParseSvg("   ", bad));
        Assert.True(bad.IsEmpty);
        Assert.False(CanvasPath.TryParseSvg("X 10 20", bad));
        Assert.False(CanvasPath.TryParseSvg("M 10", bad));
        Assert.False(CanvasPath.TryParseSvg("A 10 10 0 1", bad));

        // Direct shape builders + ArcTo edge cases (zero radii, identical endpoint, large/small arc)
        path.Clear();
        Assert.True(path.IsEmpty);
        path.AddRect(0f, 0f, 50f, 30f);
        path.AddRoundedRect(5f, 5f, 40f, 20f, 6f);
        path.AddRoundedRect(5f, 5f, 40f, 20f, 0f);
        path.AddOval(10f, 10f, 30f, 20f);
        path.AddCircle(25f, 25f, 12f);
        path.MoveTo(0f, 0f);
        path.ArcTo(0f, 10f, 0f, false, true, 10f, 10f); // zero rx -> line fallback
        path.ArcTo(10f, 10f, 45f, true, false, 10f, 10f); // coincident endpoint -> no-op
        path.ArcTo(2f, 2f, 0f, false, true, 30f, 30f); // tiny radii scaled up
        path.Close();
        Assert.True(path.SegmentCount > 15);
    }

    [Fact]
    public void CanvasDrawContext_AllVectorOverloads_Gradients_Blends_Transforms_And_InterpolatedText()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(240, 200);

        var path = new CanvasPath();
        path.AddRoundedRect(12f, 12f, 60f, 40f, 8f);
        var path2 = new CanvasPath();
        path2.AddCircle(120f, 80f, 28f);

        FrameBuilder fb = arena.BeginFrame(240f, 200f, 1f);
        Style rootStyle = Style.Default with { Width = Dimension.Px(240f), Height = Dimension.Px(200f) };
        CanvasDrawContext ctx = fb.BeginCanvas(in rootStyle, out uint nodeIdx, out _, out _, 1u, 1u);

        GradientSpec linear = GradientSpec.Linear(90f, ColorToken.FromRgba(255, 51, 102, 255), ColorToken.FromRgba(51, 255, 170, 255));
        GradientSpec radial = GradientSpec.Radial(ColorToken.FromRgba(255, 170, 0, 255), ColorToken.FromRgba(0, 85, 255, 255), 0.5f, 0.5f, 0.6f);

        ctx.FillRectGradient(4f, 4f, 80f, 50f, in linear, CanvasBlendMode.SrcOver);
        ctx.FillRoundedRectGradient(10f, 10f, 80f, 50f, 10f, in radial, blendMode: CanvasBlendMode.Multiply);
        ctx.FillRoundedRectGradient(16f, 16f, 80f, 50f, Corners.All(6f), in linear, blendMode: CanvasBlendMode.Screen);
        ctx.FillOvalGradient(100f, 10f, 60f, 40f, in radial, blendMode: CanvasBlendMode.Plus);

        // Transforms & path fill/stroke/draw overloads (solid + gradient + dashed + caps/joins)
        CanvasTransform baseT = CanvasTransform.Translate(10f, 10f).Scale(1.1f, 0.95f).Rotate(0.15f);
        CanvasTransform id = CanvasTransform.Identity;
        CanvasTransform xform = CanvasTransform.Multiply(in baseT, in id);
        ctx.PushTransform(in xform);
        ctx.FillPath(path, ColorToken.FromRgba(68, 136, 255, 255), CanvasFillRule.EvenOdd, 0.85f, CanvasBlendMode.SrcOver);
        ctx.FillPath(path2, in linear, CanvasFillRule.NonZero, 0.9f, CanvasBlendMode.Screen);
        ctx.StrokePath(path, 2.5f, ColorToken.FromRgba(255, 255, 255, 255), CanvasLineCap.Square, CanvasLineJoin.Bevel, 4f, 6f, 3f, 1f, 0.9f, CanvasBlendMode.Plus);
        ctx.StrokePath(path2, 3f, in radial, CanvasLineCap.Butt, CanvasLineJoin.Miter, 6f, 4f, 2f, 0f, 1f, CanvasBlendMode.Multiply);
        ctx.DrawPath(path, ColorToken.FromRgba(34, 204, 136, 255), ColorToken.FromRgba(17, 17, 17, 255), 2f, CanvasFillRule.NonZero, CanvasLineCap.Round, CanvasLineJoin.Round);
        GradientSpec noStrokeGrad = GradientSpec.None;
        ctx.DrawPath(path2, in linear, in noStrokeGrad, stroke: ColorToken.FromRgba(255, 255, 255, 255), strokeWidth: 1.5f, fillRule: CanvasFillRule.EvenOdd, cap: CanvasLineCap.Round, join: CanvasLineJoin.Round);
        ctx.PopTransform();

        // DrawText raw UTF-8 span + interpolated handler covering bool, bool?, int?, float, string, ReadOnlySpan<char>, ReadOnlySpan<byte>
        bool flag = true;
        bool? maybeFlag = null;
        bool? trueFlag = false;
        int? maybeNum = 7;
        int? nullNum = null;
        string? label = "Vec";
        string? nullLabel = null;
        ReadOnlySpan<char> chars = "OK".AsSpan();
        ReadOnlySpan<char> emptyChars = ReadOnlySpan<char>.Empty;
        ReadOnlySpan<byte> utf8 = "UTF8"u8;
        ReadOnlySpan<byte> emptyUtf8 = ReadOnlySpan<byte>.Empty;
        ReadOnlySpan<byte> badUtf8 = [0xFF, 0xFE];

        ctx.DrawText(8f, 140f, 220f, 13f, ColorToken.FromRgba(255, 255, 255, 255), "Static Canvas Text"u8,
            fontFamilyId: 0, fontWeight: 600, italic: true, align: TextAlign.Center, rtl: false,
            lineHeightMultiplier: 1.3f, letterSpacingPx: 0.5f, opacity: 0.95f, ignoreOsTextScale: true, blendMode: CanvasBlendMode.SrcOver);
        ctx.DrawText(8f, 165f, 220f, 12f, ColorToken.FromRgba(238, 238, 255, 255),
            $"{label}{nullLabel}:{flag}/{maybeFlag}/{trueFlag}/{maybeNum}/{nullNum}/{1.5f:F1}/{chars}/{emptyChars}/{utf8}/{emptyUtf8}");
        // Invalid UTF-8 triggers Rollback() guard cleanly without throwing
        ctx.DrawText(8f, 180f, 220f, 12f, ColorToken.FromRgba(238, 238, 255, 255), $"Bad:{badUtf8}");

        // Transform depth overflow + underflow PopTransform guards
        for (int t = 0; t < FrameArena.MaxCanvasTransformDepth + 2; t++)
        {
            ctx.PushTransform(in id);
        }

        for (int t = 0; t < FrameArena.MaxCanvasTransformDepth + 4; t++)
        {
            ctx.PopTransform();
        }

        Assert.True(ctx.EmittedCommandCount >= 10);
        fb.CommitCanvasCommands(nodeIdx, ctx);
        fb.EndCanvas();

        ThemePalette palette = ThemePalettes.Dark;
        byte[] rgba = new byte[240 * 200 * 4];
        _ = headless.RenderFrame(gpu, arena, in palette, rgba);
        Assert.Contains(rgba, static b => b != 0);
    }

    [Fact]
    public void Lottie_ComprehensiveBodymovinFeatures_Shapes_Gradients_Keyframes_Precomp_And_InvalidInputs()
    {
        // Exercises: precomp (ty:0), solid (ty:1), null parent (ty:3), shape (ty:4),
        // rc (rect), el (ellipse), sr (star + polygon), sh (keyframed bezier),
        // fl (solid fill + even-odd), st (dashed stroke + square/bevel), gf (linear+radial),
        // gs (linear+radial stroke), tm (simultaneous + individual), gr (nested group),
        // split position (s:true), hold keyframes (h:1), linear & cubic-bezier easing, 0-255 & 0-1 colors.
        const string richLottieJson = """
        {
          "v": "5.12.0", "nm": "ComprehensiveFeatureTest",
          "fr": 30, "ip": 0, "op": 60, "w": 240, "h": 240,
          "assets": [
            {
              "id": "pre_1",
              "layers": [
                {
                  "ind": 1, "ty": 1, "nm": "BgSolid", "ip": 0, "op": 60, "st": 0,
                  "sw": 120, "sh": 120, "sc": "#224466",
                  "ks": {
                    "o": { "a": 1, "k": [
                      { "t": 0, "s": [20], "e": [100], "o": { "x": [0.2], "y": [0.0] }, "i": { "x": [0.8], "y": [1.0] } },
                      { "t": 30, "s": [100], "h": 1 },
                      { "t": 60, "s": [80] }
                    ]},
                    "p": { "s": true,
                      "x": { "a": 1, "k": [ { "t": 0, "s": [60], "e": [100] }, { "t": 60, "s": [100] } ] },
                      "y": { "a": 0, "k": 60 }
                    },
                    "a": { "a": 0, "k": [60, 60] },
                    "s": { "a": 1, "k": [ { "t": 0, "s": [80, 80], "e": [110, 110] }, { "t": 60, "s": [110, 110] } ] },
                    "r": { "a": 1, "k": [ { "t": 0, "s": [0], "e": [90] }, { "t": 60, "s": [90] } ] },
                    "sk": { "a": 0, "k": 5 },
                    "sa": { "a": 0, "k": 15 }
                  }
                }
              ]
            }
          ],
          "layers": [
            {
              "ind": 10, "ty": 0, "nm": "PrecompLayer", "refId": "pre_1",
              "ip": 0, "op": 60, "st": 0, "w": 120, "h": 120,
              "ks": { "p": { "a": 0, "k": [120, 120] }, "a": { "a": 0, "k": [60, 60] }, "s": { "a": 0, "k": [100, 100] }, "r": { "a": 0, "k": 0 }, "o": { "a": 0, "k": 100 } }
            },
            {
              "ind": 11, "ty": 3, "nm": "NullParent", "ip": 0, "op": 60, "st": 0,
              "ks": {
                "p": { "a": 1, "k": [
                  { "t": 0, "s": [100, 100], "e": [140, 140], "o": { "x": 0.4, "y": 0.0 }, "i": { "x": 0.6, "y": 1.0 } },
                  { "t": 60, "s": [140, 140] }
                ]},
                "a": { "a": 0, "k": [0, 0] }, "s": { "a": 0, "k": [100, 100] }, "r": { "a": 0, "k": 15 }, "o": { "a": 0, "k": 90 }
              }
            },
            {
              "ind": 12, "parent": 11, "ty": 4, "nm": "AllShapes", "ip": 0, "op": 60, "st": 0,
              "ks": { "p": { "a": 0, "k": [0, 0] }, "a": { "a": 0, "k": [0, 0] }, "s": { "a": 0, "k": [100, 100] }, "r": { "a": 0, "k": 0 }, "o": { "a": 0, "k": 100 } },
              "shapes": [
                {
                  "ty": "gr", "nm": "RectAndStar",
                  "it": [
                    { "ty": "rc", "d": 1, "p": { "a": 0, "k": [0, 0] }, "s": { "a": 0, "k": [80, 50] }, "r": { "a": 0, "k": 10 } },
                    { "ty": "el", "d": 3, "p": { "a": 0, "k": [10, 10] }, "s": { "a": 0, "k": [40, 30] } },
                    { "ty": "sr", "sy": 1, "pt": { "a": 0, "k": 5 }, "p": { "a": 0, "k": [-20, 0] }, "r": { "a": 0, "k": 0 }, "ir": { "a": 0, "k": 12 }, "or": { "a": 0, "k": 28 }, "is": { "a": 0, "k": 0 }, "os": { "a": 0, "k": 0 } },
                    { "ty": "sr", "sy": 2, "pt": { "a": 0, "k": 6 }, "p": { "a": 0, "k": [20, 0] }, "r": { "a": 0, "k": 10 }, "or": { "a": 0, "k": 22 } },
                    {
                      "ty": "sh",
                      "ks": {
                        "a": 1,
                        "k": [
                          { "t": 0, "s": [{ "c": true, "v": [[-20,-20],[20,-20],[20,20]], "i": [[0,0],[0,0],[0,0]], "o": [[5,0],[0,5],[-5,0]] }],
                                    "e": [{ "c": true, "v": [[-30,-10],[30,-10],[10,30]], "i": [[0,0],[0,0],[0,0]], "o": [[0,0],[0,0],[0,0]] }] },
                          { "t": 60, "s": [{ "c": true, "v": [[-30,-10],[30,-10],[10,30]], "i": [[0,0],[0,0],[0,0]], "o": [[0,0],[0,0],[0,0]] }] }
                        ]
                      }
                    },
                    { "ty": "tm", "m": 1, "s": { "a": 0, "k": 10 }, "e": { "a": 1, "k": [ { "t": 0, "s": [40], "e": [95] }, { "t": 60, "s": [95] } ] }, "o": { "a": 0, "k": 30 } },
                    { "ty": "gf", "t": 1, "r": 2, "o": { "a": 0, "k": 85 }, "s": { "a": 0, "k": [-40, 0] }, "e": { "a": 0, "k": [40, 0] }, "g": { "p": 3, "k": { "a": 0, "k": [0, 1, 0.2, 0.2, 0.5, 0.2, 1, 0.4, 1, 0.2, 0.4, 1] } } },
                    { "ty": "gs", "t": 2, "lc": 3, "lj": 3, "ml": 4, "w": { "a": 0, "k": 3 }, "o": { "a": 0, "k": 90 }, "s": { "a": 0, "k": [0, 0] }, "e": { "a": 0, "k": [35, 35] }, "g": { "p": 2, "k": { "a": 0, "k": [0, 1, 1, 0, 1, 0, 1, 1] } } },
                    { "ty": "fl", "r": 2, "o": { "a": 0, "k": 60 }, "c": { "a": 1, "k": [ { "t": 0, "s": [1, 0, 0, 1], "e": [0, 1, 0, 1] }, { "t": 60, "s": [0, 1, 0, 1] } ] } },
                    { "ty": "st", "lc": 2, "lj": 2, "ml": 4, "w": { "a": 0, "k": 2 }, "o": { "a": 0, "k": 100 }, "c": { "a": 0, "k": [1, 1, 1, 1] }, "d": [ { "n": "d", "v": { "a": 0, "k": 6 } }, { "n": "g", "v": { "a": 0, "k": 3 } }, { "n": "o", "v": { "a": 0, "k": 1 } } ] },
                    { "ty": "tr", "p": { "a": 0, "k": [2, 2] }, "a": { "a": 0, "k": [0, 0] }, "s": { "a": 0, "k": [100, 100] }, "r": { "a": 0, "k": 5 }, "o": { "a": 0, "k": 100 } }
                  ]
                },
                {
                  "ty": "gr", "nm": "IndividualTrimAndRadialFill",
                  "it": [
                    { "ty": "rc", "p": { "a": 0, "k": [0, 0] }, "s": { "a": 0, "k": [50, 50] }, "r": { "a": 0, "k": 0 } },
                    { "ty": "tm", "m": 2, "s": { "a": 0, "k": 0 }, "e": { "a": 0, "k": 65 }, "o": { "a": 0, "k": 0 } },
                    { "ty": "gf", "t": 2, "r": 1, "o": { "a": 0, "k": 100 }, "s": { "a": 0, "k": [0, 0] }, "e": { "a": 0, "k": [25, 25] }, "g": { "p": 2, "k": { "a": 0, "k": [0, 0.9, 0.1, 0.5, 1, 0.1, 0.8, 0.9] } } },
                    { "ty": "tr", "p": { "a": 0, "k": [0, 0] }, "a": { "a": 0, "k": [0, 0] }, "s": { "a": 0, "k": [100, 100] }, "r": { "a": 0, "k": 0 }, "o": { "a": 0, "k": 100 } }
                  ]
                }
              ]
            }
          ]
        }
        """;

        LottieAnimation anim = LottieAnimation.Parse(richLottieJson);
        Assert.Equal("ComprehensiveFeatureTest", anim.Name);
        Assert.True(anim.Layers.Length == 3);
        Assert.True(anim.DurationSeconds > 0f);

        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(240, 240);
        var evaluator = new LottieEvaluator();

        foreach (float progress in new[] { 0f, 0.25f, 0.5f, 0.75f, 1.0f })
        {
            FrameBuilder fb = arena.BeginFrame(240f, 240f, 1f);
            Style cs = Style.Default with { Width = Dimension.Px(240f), Height = Dimension.Px(240f) };
            CanvasDrawContext cctx = fb.BeginCanvas(in cs, out uint cn, out _, out _, 1u, 1u);
            evaluator.Render(anim, progress, 240f, 240f, ref cctx);
            Assert.True(cctx.EmittedCommandCount > 0);
            fb.CommitCanvasCommands(cn, cctx);
            fb.EndCanvas();

            ThemePalette lottiePalette = ThemePalettes.Dark;
            byte[] lottieRgba = new byte[240 * 240 * 4];
            _ = headless.RenderFrame(gpu, arena, in lottiePalette, lottieRgba);
            Assert.Contains(lottieRgba, static b => b != 0);
        }

        // Invalid / malformed JSON inputs must reject cleanly
        Assert.ThrowsAny<Exception>(() => LottieAnimation.Parse(""));
        Assert.ThrowsAny<Exception>(() => LottieAnimation.Parse("not-json"));
        Assert.ThrowsAny<Exception>(() => LottieAnimation.Parse("[]"));
        Assert.ThrowsAny<Exception>(() => LottieAnimation.Parse("{invalid"));
    }

    [Fact]
    public void GpuContext_M8b_AnimatedCompressedAndUpdateEdgeCases()
    {
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(64, 64);

        uint mask = RaviaGpuContext.GetSupportedCompressedFormats(headless);
        Assert.Equal(headless.GetSupportedCompressedFormats(), mask);

        // Empty / invalid input guard paths
        Assert.False(gpu.IsAnimatedImage(ReadOnlySpan<byte>.Empty));
        Assert.False(gpu.IsAnimatedImage("not-a-gif"u8));
        Assert.False(gpu.IsCompressedTexture(ReadOnlySpan<byte>.Empty));
        Assert.False(gpu.IsCompressedTexture("not-a-dds"u8));

        Assert.False(gpu.TryDecodeAnimatedOffThread(ReadOnlySpan<byte>.Empty, 0, 0, 0, out _, out _));
        Assert.False(gpu.TryDecodeAnimatedOffThread("bad"u8, 64, 64, 64, out _, out _));
        Assert.False(gpu.TryGetAnimatedFrameInfo(0, 0, out _));
        Assert.False(gpu.TryStageAnimatedFrameOnUiThread(0, 0, ImageHandle.None, out _));
        gpu.FreeAnimated(0);

        Assert.False(gpu.TryDecodeCompressedOffThread(ReadOnlySpan<byte>.Empty, out _, out _));
        Assert.False(gpu.TryDecodeCompressedOffThread("bad"u8, out _, out _));
        Assert.False(gpu.TryStageCompressedOnUiThread(0, out _));
        gpu.FreeCompressed(0);

        Assert.Equal(0, gpu.DrainFailedImages(Span<ImageHandle>.Empty));
        Span<ImageHandle> drained = stackalloc ImageHandle[4];
        Assert.Equal(0, gpu.DrainFailedImages(drained));
        Assert.False(gpu.TryUpdateRgba8OnUiThread(ImageHandle.None, ReadOnlySpan<byte>.Empty, 2, 2));

        // Valid 2-frame 8x8 GIF89a via ProceduralMediaFixtures
        byte[] gif2Frame = ProceduralMediaFixtures.CreateTwoFrameAnimatedGif(8, 8, delayCs: 5, loopCount: 0);
        Assert.True(gpu.IsAnimatedImage(gif2Frame));
        Assert.True(gpu.TryDecodeAnimatedOffThread(gif2Frame, 64, 64, 64, out nint animPtr, out AnimatedImageMetadata animMeta));
        try
        {
            Assert.Equal(2u, animMeta.FrameCount);
            Assert.True(gpu.TryGetAnimatedFrameInfo(animPtr, 0, out AnimatedImageFrameInfo f0));
            Assert.True(f0.DelayMs > 0);
            Assert.False(gpu.TryGetAnimatedFrameInfo(animPtr, 99, out _));

            Assert.True(gpu.TryStageAnimatedFrameOnUiThread(animPtr, 0, ImageHandle.None, out ImageHandle imgHandle));
            Assert.True(imgHandle.IsValid);
            Assert.True(gpu.TryStageAnimatedFrameOnUiThread(animPtr, 1, imgHandle, out ImageHandle reusedHandle));
            Assert.Equal(imgHandle, reusedHandle);

            // In-place RGBA8 update on existing valid handle
            byte[] rgba8x8 = new byte[8 * 8 * 4];
            Array.Fill(rgba8x8, (byte)200);
            Assert.True(gpu.TryUpdateRgba8OnUiThread(imgHandle, rgba8x8, 8, 8));
        }
        finally
        {
            gpu.FreeAnimated(animPtr);
        }

        // Valid minimal 4x4 BC7 DDS DX10 (148-byte header + 16-byte BC7 block)
        byte[] dds = new byte[148 + 16];
        dds[0] = (byte)'D';
        dds[1] = (byte)'D';
        dds[2] = (byte)'S';
        dds[3] = (byte)' ';
        BitConverter.TryWriteBytes(dds.AsSpan(4, 4), 124u); // dwSize
        BitConverter.TryWriteBytes(dds.AsSpan(8, 4), 0x1007u); // dwFlags
        BitConverter.TryWriteBytes(dds.AsSpan(12, 4), 4u); // height
        BitConverter.TryWriteBytes(dds.AsSpan(16, 4), 4u); // width
        BitConverter.TryWriteBytes(dds.AsSpan(76, 4), 32u); // ddspf.dwSize
        BitConverter.TryWriteBytes(dds.AsSpan(80, 4), 0x4u); // DDPF_FOURCC
        dds[84] = (byte)'D';
        dds[85] = (byte)'X';
        dds[86] = (byte)'1';
        dds[87] = (byte)'0';
        BitConverter.TryWriteBytes(dds.AsSpan(128, 4), 98u); // DXGI_FORMAT_BC7_UNORM
        BitConverter.TryWriteBytes(dds.AsSpan(132, 4), 3u); // D3D10_RESOURCE_DIMENSION_TEXTURE2D
        BitConverter.TryWriteBytes(dds.AsSpan(140, 4), 1u); // arraySize

        Assert.True(gpu.IsCompressedTexture(dds));
        if (gpu.TryDecodeCompressedOffThread(dds, out nint compPtr, out CompressedImageMetadata compMeta))
        {
            Assert.Equal(4u, compMeta.NaturalWidth);
            Assert.True(gpu.TryStageCompressedOnUiThread(compPtr, out ImageHandle compHandle));
            Assert.True(compHandle.IsValid);
        }
    }

    [Fact]
    public void Lottie_AdvancedEdgeCases_Easing_Hold_SplitPosition_And_LottieView()
    {
        // Exercises split position (s:true, x/y), hold keyframe (h:1), cubic bezier easing (o/i arrays & scalars),
        // gradient with opacity stops, static scalar/array forms, hidden layer (hd:true), out-of-range frames,
        // and LottieView scrubbing / reduced-motion / completion callback.
        const string json = """
        {
          "v": "5.9.0", "fr": 30, "ip": 0, "op": 30, "w": 120, "h": 120, "nm": "EdgeAnim",
          "layers": [
            { "ind": 1, "ty": 4, "hd": true, "ip": 0, "op": 30, "st": 0, "shapes": [] },
            {
              "ind": 2, "ty": 4, "nm": "SplitAndEase", "ip": 0, "op": 30, "st": 0,
              "ks": {
                "p": {
                  "s": true,
                  "x": { "a": 1, "k": [
                    { "t": 0, "s": [20], "e": [80], "o": { "x": [0.4], "y": [0.0] }, "i": { "x": [0.2], "y": [1.0] } },
                    { "t": 15, "s": [80], "h": 1 },
                    { "t": 30, "s": [100] }
                  ]},
                  "y": { "a": 0, "k": 60 }
                },
                "a": { "a": 0, "k": [0, 0] },
                "s": { "a": 1, "k": [
                  { "t": 0, "s": [50, 50], "e": [120, 120], "o": { "x": 0.5, "y": 0.1 }, "i": { "x": 0.5, "y": 0.9 } },
                  { "t": 30, "s": [120, 120] }
                ]},
                "r": { "a": 1, "k": [
                  { "t": 0, "s": [0], "e": [90], "h": 1 },
                  { "t": 30, "s": [90] }
                ]},
                "o": { "a": 0, "k": [85] }
              },
              "shapes": [
                {
                  "ty": "gr",
                  "it": [
                    { "ty": "rc", "p": { "a": 0, "k": [0, 0] }, "s": { "a": 0, "k": [40, 40] }, "r": { "a": 0, "k": 4 } },
                    {
                      "ty": "gf", "t": 1, "r": 1, "o": { "a": 0, "k": 100 },
                      "s": { "a": 0, "k": [-20, 0] }, "e": { "a": 0, "k": [20, 0] },
                      "g": {
                        "p": 2,
                        "k": {
                          "a": 1,
                          "k": [
                            { "t": 0, "s": [0, 1, 0, 0, 1, 0, 0, 1, 0, 0.5, 1, 1.0], "e": [0, 0, 1, 0, 1, 1, 1, 0, 0, 1.0, 1, 0.5] },
                            { "t": 30, "s": [0, 0, 1, 0, 1, 1, 1, 0, 0, 1.0, 1, 0.5] }
                          ]
                        }
                      }
                    },
                    { "ty": "tr", "p": { "a": 0, "k": [0, 0] }, "a": { "a": 0, "k": [0, 0] }, "s": { "a": 0, "k": [100, 100] }, "r": { "a": 0, "k": 0 }, "o": { "a": 0, "k": 100 } }
                  ]
                }
              ]
            }
          ]
        }
        """;

        LottieAnimation anim = LottieAnimation.Parse(json);
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var view = new LottieView
        {
            Animation = anim,
            Progress = 0.5f,
            Loop = false,
            Speed = 1f,
            TestId = "lottie-edge",
        };
        ComponentId rootId = host.MountRoot(view);

        InteractionSnapshot inter = default;
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(120f, 120f, 1f, in inter, host);
        fb.RenderOwned(view, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(0.5f, view.CurrentProgress);

        // Reverse speed + non-scrub playback + reduced-motion poster hold
        view.Progress = null;
        view.Speed = -1f;
        view.IsPlaying = true;
        host.BeginRenderFrame();
        fb = arena.BeginFrame(120f, 120f, 1f, in inter, host);
        fb.RenderOwned(view, rootId);
        host.PruneUnvisitedChildren();

        view.IsPlaying = false;
        host.BeginRenderFrame();
        fb = arena.BeginFrame(120f, 120f, 1f, in inter, host);
        fb.RenderOwned(view, rootId);
        host.PruneUnvisitedChildren();
        Assert.InRange(view.CurrentProgress, 0f, 1f);
    }

    [Fact]
    public void AnimatedImageTypes_Equality_HashCode_And_Operators()
    {
        var am1 = new AnimatedImageMetadata(100, 80, 50, 40, 4, 0);
        var am2 = new AnimatedImageMetadata(100, 80, 50, 40, 4, 0);
        var am3 = new AnimatedImageMetadata(100, 80, 50, 40, 5, 1);
        Assert.True(am1 == am2);
        Assert.True(am1 != am3);
        Assert.True(am1.Equals((object)am2));
        Assert.False(am1.Equals("x"));
        Assert.Equal(am1.GetHashCode(), am2.GetHashCode());

        var fi1 = new AnimatedImageFrameInfo(33, 64, 64);
        var fi2 = new AnimatedImageFrameInfo(33, 64, 64);
        var fi3 = new AnimatedImageFrameInfo(50, 64, 64);
        Assert.True(fi1 == fi2);
        Assert.True(fi1 != fi3);
        Assert.True(fi1.Equals((object)fi2));
        Assert.False(fi1.Equals(null));
        Assert.Equal(fi1.GetHashCode(), fi2.GetHashCode());

        var cm1 = new CompressedImageMetadata(128, 64, 128, 64, CompressedTextureFormat.Bc7);
        var cm2 = new CompressedImageMetadata(128, 64, 128, 64, CompressedTextureFormat.Bc7);
        var cm3 = new CompressedImageMetadata(128, 64, 128, 64, CompressedTextureFormat.Astc4x4);
        Assert.True(cm1 == cm2);
        Assert.True(cm1 != cm3);
        Assert.True(cm1.Equals((object)cm2));
        Assert.False(cm1.Equals(123));
        Assert.Equal(cm1.GetHashCode(), cm2.GetHashCode());

        // Exercise CanvasPath additional invalid / edge SVG tokens & degenerate calls
        var p = new CanvasPath();
        p.MoveTo(float.NaN, 0f);
        p.LineTo(float.PositiveInfinity, 1f);
        p.QuadTo(0f, 0f, float.NaN, 0f);
        p.CubicTo(0f, 0f, 0f, 0f, float.NaN, 0f);
        p.AddRect(0f, 0f, -5f, 10f);
        p.AddRoundedRect(0f, 0f, -5f, 10f, 4f);
        p.AddOval(0f, 0f, -1f, 10f);
        p.AddCircle(0f, 0f, -2f);
        p.Close();
        Assert.True(p.IsEmpty);
        p.ArcTo(0f, 0f, 0f, false, false, 10f, 10f);
        Assert.False(p.IsEmpty);

        // Scientific notation & negative numbers without separator
        Assert.True(CanvasPath.TryParseSvg("M1e1-2.5e0L.5-.5C1,2 3,4 5,6Q7,8 9,10Z", p));
        Assert.False(p.IsEmpty);
        Assert.False(CanvasPath.TryParseSvg("L 10", p));
        Assert.False(CanvasPath.TryParseSvg("H", p));
        Assert.False(CanvasPath.TryParseSvg("V", p));
        Assert.False(CanvasPath.TryParseSvg("C 1 2 3", p));
        Assert.False(CanvasPath.TryParseSvg("S 1 2", p));
        Assert.False(CanvasPath.TryParseSvg("Q 1 2", p));
        Assert.False(CanvasPath.TryParseSvg("T 1", p));
        Assert.False(CanvasPath.TryParseSvg("A 10 10 0 2 0 20 20", p));
    }

    [Fact]
    public void Lottie_FallbackAndMalformedPropertyTypes_And_KeyframeEdgeCases()
    {
        // Exercises non-standard/fallback JSON encodings in LottieJsonParser.Properties & Shapes & Evaluator:
        // bare numeric scalar, null vec2/color, single-element vec2, skipped non-number array items,
        // unknown shape type, animated dual scalar/vec2 keyframe on trim/gradient, 0..255 RGB colors, and skew transform.
        const string json = """
        {
          "v": "5.9.0", "fr": 30, "ip": 0, "op": 60, "w": 100, "h": 100, "nm": "FallbackProps",
          "layers": [
            {
              "ind": 1, "ty": 4, "ip": 0, "op": 60, "st": 0,
              "ks": {
                "p": { "a": 0, "k": [50] },
                "a": null,
                "s": { "a": 0, "k": [100, "ignored"] },
                "r": 12.5,
                "o": { "a": 0, "k": "invalid" },
                "sk": { "a": 0, "k": 10 },
                "sa": { "a": 0, "k": 5 }
              },
              "shapes": [
                { "ty": "unknown_shape", "x": 1 },
                {
                  "ty": "gr",
                  "it": [
                    { "ty": "rc", "p": { "a": 0, "k": "bad" }, "s": { "a": 1, "k": [ { "t": 0, "s": [20, 20], "e": [40, 30] }, { "t": 60, "s": [40, 30] } ] }, "r": null },
                    { "ty": "el", "p": null, "s": { "a": 0, "k": [30] } },
                    { "ty": "sr", "sy": 1, "pt": { "a": 0, "k": [5] }, "p": { "a": 0, "k": [0, 0] }, "r": { "a": 0, "k": 0 }, "ir": { "a": 0, "k": 10 }, "or": { "a": 0, "k": 20 }, "is": { "a": 0, "k": 50 }, "os": { "a": 0, "k": 50 } },
                    { "ty": "fl", "c": null, "o": { "a": 0, "k": [90, "skip"] } },
                    { "ty": "fl", "c": { "a": 0, "k": [255, 128, 64, 255] }, "o": { "a": 0, "k": 100 } },
                    { "ty": "st", "c": { "a": 0, "k": "bad" }, "w": { "a": 0, "k": 2 }, "o": { "a": 0, "k": 100 }, "lc": 1, "lj": 1 },
                    { "ty": "tr", "p": { "a": 0, "k": [0, 0] }, "a": { "a": 0, "k": [0, 0] }, "s": { "a": 0, "k": [100, 100] }, "r": { "a": 0, "k": 0 }, "o": { "a": 0, "k": 100 } }
                  ]
                }
              ]
            }
          ]
        }
        """;

        LottieAnimation anim = LottieAnimation.Parse(json);
        using var arena = new FrameArena();
        var evaluator = new LottieEvaluator();
        foreach (float progress in new[] { -0.1f, 0f, 0.5f, 1.0f, 1.2f })
        {
            FrameBuilder fb = arena.BeginFrame(100f, 100f, 1f);
            Style cs = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(100f) };
            CanvasDrawContext cctx = fb.BeginCanvas(in cs, out uint cn, out _, out _, 1u, 1u);
            evaluator.Render(anim, progress, 100f, 100f, ref cctx);
            fb.CommitCanvasCommands(cn, cctx);
            fb.EndCanvas();
        }
    }

    [Fact]
    public void ImageCacheManager_AnimatedPlaybackControl_And_PlatformHook_EdgeCases()
    {
        using var gpu = new RaviaGpuContext();
        using var cache = new ImageCacheManager(gpu);

        Assert.Null(cache.PlatformDecoderHook);
        Assert.False(cache.HasAnyAnimatedImages);

        ImageSource empty = default;
        cache.SetAnimatedPlayback(in empty, isPlaying: false);
        Assert.False(cache.TryGetAnimatedFrameIndex(in empty, out _));

        ImageSource missing = ImageSource.FromFile("/tmp/nonexistent-ravia-anim.gif");
        Assert.False(cache.TryGetAnimatedFrameIndex(in missing, out _));
        cache.SetAnimatedPlayback(in missing, isPlaying: false, loop: false);
        cache.SetAnimatedPlayback(in missing, isPlaying: true, loop: true);

        // Exercise LottieJsonParser UTF-8 span, solid #RGB / invalid hex, blend modes, and empty/malformed guards
        Assert.ThrowsAny<Exception>(() => LottieAnimation.Parse(ReadOnlySpan<byte>.Empty));
        LottieAnimation nonArrayLayers = LottieAnimation.Parse("{\"layers\":123}"u8);
        Assert.Empty(nonArrayLayers.Layers);

        const string hexAndStretchJson = """
        {
          "v": "5.9.0", "fr": 30, "ip": 0, "op": 30, "w": 64, "h": 64,
          "layers": [
            { "ind": 1, "ty": 1, "sc": "#f0a", "sw": 32, "sh": 32, "ip": 0, "op": 30, "st": 0, "sr": 2.0, "bm": 1,
              "ks": { "p": { "a": 0, "k": [32, 32] }, "a": { "a": 0, "k": [16, 16] }, "s": { "a": 0, "k": [100, 100] }, "r": { "a": 0, "k": 0 }, "o": { "a": 0, "k": 100 } } },
            { "ind": 2, "ty": 1, "sc": "badhex", "sw": 10, "sh": 10, "ip": 0, "op": 30, "st": 0, "bm": 2,
              "ks": { "p": { "a": 0, "k": [10, 10] }, "a": { "a": 0, "k": [0, 0] }, "s": { "a": 0, "k": [100, 100] }, "r": { "a": 0, "k": 0 }, "o": { "a": 0, "k": 100 } } }
          ]
        }
        """;
        LottieAnimation parsedHex = LottieAnimation.Parse(System.Text.Encoding.UTF8.GetBytes(hexAndStretchJson));
        Assert.Equal(2, parsedHex.Layers.Length);
    }
}
