using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Gpu;
using Xunit;
using Xunit.Sdk;

namespace Ravia.Engine.Tests;

/// <summary>
/// Compares each C# struct, enum and capacity that crosses the FFI boundary with its Rust declaration. Struct fields are
/// compared by name, offset and primitive type. A swap of two fields of equal size on one side changes no size and fails
/// only here.
/// </summary>
public sealed class RustDeclarationParityTests
{
    private const string Geometry = "native/ravia_geometry/src/lib.rs";
    private const string Abi = "native/ravia_frame/src/abi.rs";
    private const string AbiOffsets = "native/ravia_frame/src/abi_memory_layout.rs";
    private const string Visual = "native/ravia_frame/src/abi_visual.rs";
    private const string M4b = "native/ravia_frame/src/abi_m4b.rs";
    private const string M5a = "native/ravia_frame/src/abi_m5a.rs";
    private const string M5a2 = "native/ravia_frame/src/abi_m5a2.rs";
    private const string M5b1 = "native/ravia_frame/src/abi_m5b1.rs";
    private const string M6c = "native/ravia_frame/src/abi_m6c.rs";
    private const string M7a = "native/ravia_frame/src/abi_m7a.rs";
    private const string M13 = "native/ravia_frame/src/abi_m13.rs";
    private const string M14 = "native/ravia_frame/src/abi_m14.rs";
    private const string Surface = "native/ravia_frame/src/abi_surface.rs";
    private const string Video = "native/ravia_frame/src/abi_video.rs";
    private const string Viewport = "native/ravia_frame/src/abi_viewport.rs";
    private const string Fonts = "native/ravia_text/src/system_font_fallback.rs";
    private const string Decoder = "native/ravia_images/src/image_decode.rs";
    private const string Encoder = "native/ravia_images/src/image_encode.rs";

    /// <summary>C# names that differ from the Rust name in more than case and underscores.</summary>
    private static readonly Dictionary<string, string> s_renamed = new(StringComparer.Ordinal)
    {
        ["VideoFrameMeta.TransferFunction"] = "TRANSFERFN",
        ["VideoGpuStats.Supports16BitNormRaw"] = "SUPPORTS16BITNORM",
        ["GpuDrawCommand.UniformLength"] = "UNIFORMLEN",
        ["GpuDrawCommand.ScissorWidth"] = "SCISSORW",
        ["GpuDrawCommand.ScissorHeight"] = "SCISSORH",
        ["GpuComputeDispatchCommand.UniformLength"] = "UNIFORMLEN",
        ["GpuViewportDepthFormat.Depth24Plus"] = "24PLUS",
        ["GpuBlendMode.AlphaBlending"] = "ALPHA",
        ["CanvasFlags.RoundCapsAndJoins"] = "ROUNDCAPSJOINS",
        ["StyleFlags.OverlayDismissOnOutsideClick"] = "OVERLAYDISMISSOUTSIDE",
        ["NodeExtFlags.CursorStyleMask"] = "CURSORMASK",
        ["RichTextSpanFlags.ItalicValue"] = "ITALICVAL",
        ["RichTextSpanFlags.UnderlineValue"] = "UNDERLINEVAL",
        ["RichTextSpanFlags.StrikethroughValue"] = "STRIKETHROUGHVAL",
        ["RichTextSpanFlags.TabularNumsValue"] = "TABULARNUMSVAL",
        ["LightSceneFlags.AutoCollectChildOccluders"] = "AUTOCOLLECTOCCLUDERS",
    };

    /// <summary>
    /// C# names without a Rust constant of the same name, with the Rust expression for their value. The accessibility roles
    /// have none, so their bits must be free in Rust.
    /// </summary>
    private static readonly Dictionary<Type, Dictionary<string, string?>> s_managedOnly = new()
    {
        [typeof(StyleFlags)] = new(StringComparer.Ordinal)
        {
            ["None"] = "0",
            ["ImageFitCover"] = "IMAGE_FIT_COVER << STYLE_FLAG_IMAGE_FIT_SHIFT",
            ["ImageFitContain"] = "IMAGE_FIT_CONTAIN << STYLE_FLAG_IMAGE_FIT_SHIFT",
            ["ImageFitNone"] = "IMAGE_FIT_NONE << STYLE_FLAG_IMAGE_FIT_SHIFT",
            ["AspectRatioSquare"] = "ASPECT_RATIO_SQUARE << STYLE_FLAG_ASPECT_RATIO_SHIFT",
            ["AspectRatioVideo"] = "ASPECT_RATIO_VIDEO << STYLE_FLAG_ASPECT_RATIO_SHIFT",
            ["AspectRatioPhoto"] = "ASPECT_RATIO_PHOTO << STYLE_FLAG_ASPECT_RATIO_SHIFT",
            ["AspectRatioPortrait"] = "ASPECT_RATIO_PORTRAIT << STYLE_FLAG_ASPECT_RATIO_SHIFT",
            ["RoleButton"] = null,
            ["RoleTextInput"] = null,
            ["RoleScrollArea"] = null,
        },
        [typeof(NodeExtFlags)] = new(StringComparer.Ordinal)
        {
            ["None"] = "0",
            ["TextAlignCenter"] = "TEXT_ALIGN_CENTER << NODE_EXT_FLAG_TEXT_ALIGN_SHIFT",
            ["TextAlignEnd"] = "TEXT_ALIGN_END << NODE_EXT_FLAG_TEXT_ALIGN_SHIFT",
            ["TextOverflowEllipsis"] = "TEXT_OVERFLOW_ELLIPSIS << NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT",
            ["TextOverflowFade"] = "TEXT_OVERFLOW_FADE << NODE_EXT_FLAG_TEXT_OVERFLOW_SHIFT",
        },
        [typeof(RichTextSpanFlags)] = new(StringComparer.Ordinal)
        {
            ["None"] = "0",
            ["Italic"] = "RICH_SPAN_FLAG_ITALIC_SET | RICH_SPAN_FLAG_ITALIC_VAL",
            ["NotItalic"] = "RICH_SPAN_FLAG_ITALIC_SET",
            ["Underline"] = "RICH_SPAN_FLAG_UNDERLINE_SET | RICH_SPAN_FLAG_UNDERLINE_VAL",
            ["NoUnderline"] = "RICH_SPAN_FLAG_UNDERLINE_SET",
            ["Strikethrough"] = "RICH_SPAN_FLAG_STRIKETHROUGH_SET | RICH_SPAN_FLAG_STRIKETHROUGH_VAL",
            ["NoStrikethrough"] = "RICH_SPAN_FLAG_STRIKETHROUGH_SET",
            ["TabularNums"] = "RICH_SPAN_FLAG_TABULAR_NUMS_SET | RICH_SPAN_FLAG_TABULAR_NUMS_VAL",
            ["NormalNums"] = "RICH_SPAN_FLAG_TABULAR_NUMS_SET",
        },
        [typeof(NodeLayoutFlags)] = new(StringComparer.Ordinal)
        {
            ["None"] = "0",
            ["ValidMask"] = "NODE_LAYOUT_VALID_FLAGS_MASK",
        },
    };

    private static readonly Dictionary<string, Type> s_primitives = new(StringComparer.Ordinal)
    {
        ["u8"] = typeof(byte),
        ["u16"] = typeof(ushort),
        ["u32"] = typeof(uint),
        ["u64"] = typeof(ulong),
        ["usize"] = typeof(nuint),
        ["i16"] = typeof(short),
        ["i32"] = typeof(int),
        ["f32"] = typeof(float),
    };

    /// <summary>The C# type of each Rust struct, from the cases of the struct test.</summary>
    private static readonly Lazy<Dictionary<string, Type>> s_structs = new(static () =>
        typeof(RustDeclarationParityTests).GetMethod(nameof(Struct_HasTheSizeAndFieldOffsetsOfItsRustDeclaration))!
            .GetCustomAttributesData().Where(static data => data.AttributeType == typeof(InlineDataAttribute))
            .Select(static data => (IReadOnlyList<CustomAttributeTypedArgument>)data.ConstructorArguments[0].Value!)
            .ToDictionary(static row => (string)row[1].Value!, static row => (Type)row[0].Value!, StringComparer.Ordinal));

    [Theory]
    [InlineData(typeof(LayoutBox), "LayoutBox", Geometry)]
    [InlineData(typeof(Dimension), "Dimension", Abi, AbiOffsets)]
    [InlineData(typeof(Edges), "Edges", Abi, AbiOffsets)]
    [InlineData(typeof(Corners), "Corners", Abi, AbiOffsets)]
    [InlineData(typeof(ColorToken), "ColorToken", Abi, AbiOffsets)]
    [InlineData(typeof(ThemePalette), "ThemePalette", Abi, AbiOffsets)]
    [InlineData(typeof(Style), "Style", Abi, AbiOffsets)]
    [InlineData(typeof(ElementNode), "ElementNode", Abi, AbiOffsets)]
    [InlineData(typeof(FramePacket), "FramePacket", Abi, AbiOffsets, M13)]
    [InlineData(typeof(ImageHandle), "RaviaImageHandle", Abi, AbiOffsets)]
    [InlineData(typeof(RaviaDecodedImageInfo), "RaviaDecodedImageInfo", Abi, AbiOffsets)]
    [InlineData(typeof(RaviaImageCacheStats), "RaviaImageCacheStats", Abi, AbiOffsets)]
    [InlineData(typeof(RaviaRenderStats), "RaviaRenderStats", Abi, AbiOffsets)]
    [InlineData(typeof(RaviaSurfaceDesc), "RaviaSurfaceDesc", Abi, AbiOffsets, Surface)]
    [InlineData(typeof(VisualEffect), "VisualEffect", Visual)]
    [InlineData(typeof(RippleEffect), "RippleEffect", M4b)]
    [InlineData(typeof(MultilineCaretMetrics), "MultilineCaretMetrics", M4b)]
    [InlineData(typeof(SelectionRect), "SelectionRect", M4b)]
    [InlineData(typeof(NodeExt), "NodeExt", M5a)]
    [InlineData(typeof(RichTextSpan), "RichTextSpan", M5a)]
    [InlineData(typeof(SelectionHighlight), "SelectionHighlight", M5a)]
    [InlineData(typeof(ImageCrop), "ImageCrop", M5a2)]
    [InlineData(typeof(GradientSpec), "GradientSpec", M5a2)]
    [InlineData(typeof(CanvasPoint), "CanvasPoint", M5b1)]
    [InlineData(typeof(CanvasCommand), "CanvasCommand", M5b1)]
    [InlineData(typeof(AnimatedImageMetadata), "RaviaAnimatedImageInfo", M5b1)]
    [InlineData(typeof(AnimatedImageFrameInfo), "RaviaAnimatedFrameInfo", M5b1)]
    [InlineData(typeof(CompressedImageMetadata), "RaviaCompressedImageInfo", M5b1)]
    [InlineData(typeof(NodeEffectExt), "NodeEffectExt", M6c)]
    [InlineData(typeof(ExtraShadow), "ExtraShadow", M6c)]
    [InlineData(typeof(NodeLayoutExt), "NodeLayoutExt", M7a)]
    [InlineData(typeof(GpuFxDescriptor), "GpuFxDescriptor", M13)]
    [InlineData(typeof(InnerShadow), "InnerShadow", M13)]
    [InlineData(typeof(LightSceneDesc), "LightSceneDesc", M13)]
    [InlineData(typeof(LightSource), "LightSource", M13)]
    [InlineData(typeof(LightOccluder), "LightOccluder", M13)]
    [InlineData(typeof(RaviaNativeRendererCapabilities), "RaviaNativeRendererCapabilities", M14)]
    [InlineData(typeof(RaviaSoftwareRendererOptions), "RaviaSoftwareRendererOptions", M14)]
    [InlineData(typeof(RaviaCpuPixelBufferView), "RaviaCpuPixelBufferView", M14)]
    [InlineData(typeof(RaviaAdapterAttemptInfo), "RaviaAdapterAttemptInfo", M14)]
    [InlineData(typeof(RaviaGpuSelectionReport), "RaviaGpuSelectionReport", M14)]
    [InlineData(typeof(VideoHandle), "RaviaVideoHandle", Video)]
    [InlineData(typeof(VideoFrameMeta), "RaviaVideoFrameMeta", Video)]
    [InlineData(typeof(RaviaVideoYuvPlanesDescNative), "RaviaVideoYuvPlanesDesc", Video)]
    [InlineData(typeof(VideoGpuStats), "RaviaVideoStats", Video)]
    [InlineData(typeof(GpuViewportHandle), "RaviaViewportHandle", Viewport)]
    [InlineData(typeof(GpuPipelineHandle), "RaviaGpuPipelineHandle", Viewport)]
    [InlineData(typeof(GpuBufferHandle), "RaviaGpuBufferHandle", Viewport)]
    [InlineData(typeof(GpuViewportOptions), "RaviaViewportOptions", Viewport)]
    [InlineData(typeof(GpuViewportStats), "RaviaViewportStats", Viewport)]
    [InlineData(typeof(GpuVertexAttribute), "RaviaVertexAttrDesc", Viewport)]
    [InlineData(typeof(GpuDrawCommand), "RaviaGpuDrawCmd", Viewport)]
    [InlineData(typeof(GpuNativeProducerArgs), "RaviaNativeProducerArgs", Viewport)]
    [InlineData(typeof(GpuComputePipelineHandle), "RaviaGpuComputePipelineHandle", Viewport)]
    [InlineData(typeof(GpuComputeDispatchCommand), "RaviaGpuComputeDispatchCmd", Viewport)]
    [InlineData(typeof(RaviaGpuPipelineDescNative), "RaviaGpuPipelineDesc", Viewport)]
    [InlineData(typeof(RaviaGpuComputePipelineDescNative), "RaviaGpuComputePipelineDesc", Viewport)]
    [InlineData(typeof(RaviaViewportPassDescNative), "RaviaViewportPassDesc", Viewport)]
    [InlineData(typeof(RaviaFontFallbackStats), "RaviaFontFallbackStats", Fonts)]
    [InlineData(typeof(RaviaEncodedBytes), "RaviaEncodedBytes", Encoder)]
    public void Struct_HasTheSizeAndFieldOffsetsOfItsRustDeclaration(Type managed, string rust, params string[] sources)
    {
        RustDeclarations declarations = RustDeclarations.Read(sources);
        Assert.Equal(declarations.SizeOf(rust), Marshal.SizeOf(managed));

        List<RustDeclarations.Field> expected = declarations.FieldsOf(rust);
        var actual = managed.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(field => (Info: field, Offset: (int)Marshal.OffsetOf(managed, field.Name)))
            .OrderBy(static field => field.Offset).ToList();

        int next = 0;
        foreach (RustDeclarations.Field field in expected)
        {
            FieldInfo first = Next(field.Offset);
            if (field.Count is not { } count)
            {
                Assert.Equal(Normalize(field.Name), NameInRust(managed, first.Name));
                AssertType(first, first.FieldType, field.Type);
            }
            else if (first.GetCustomAttribute<FixedBufferAttribute>() is { } buffer)
            {
                Assert.Equal(Normalize(field.Name), NameInRust(managed, first.Name));
                AssertType(first, buffer.ElementType, field.Type);
                Assert.Equal(count, buffer.Length);
            }
            else
            {
                // One C# field for each element, in the order of a number or of the color channels at the end of the name.
                for (int i = 0; i < count; i++)
                {
                    FieldInfo element = i == 0 ? first : Next(field.Offset + (i * Marshal.SizeOf(s_primitives[field.Type])));
                    AssertType(element, element.FieldType, field.Type);
                    Assert.True(
                        element.Name.EndsWith(i.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) || (count == 4 && element.Name[^1] == "RGBA"[i]),
                        $"{managed.Name}.{element.Name} is at the place of {rust}.{field.Name}[{i}]");
                }
            }
        }

        Assert.True(next == actual.Count, $"{managed.Name} has more fields than {rust}");

        FieldInfo Next(int expectedOffset)
        {
            Assert.True(next < actual.Count, $"{managed.Name} has no field for offset {expectedOffset} of {rust}");
            (FieldInfo info, int offset) = actual[next++];
            Assert.True(expectedOffset == offset, $"{managed.Name}.{info.Name} is at {offset}, but the field of {rust} is at {expectedOffset}");
            return info;
        }
    }

    [Theory]
    [InlineData(typeof(ElementKind), "ELEMENT_KIND_", Abi, M4b, M5a, M5b1)]
    [InlineData(typeof(CanvasOp), "CANVAS_OP_", M5b1)]
    [InlineData(typeof(CanvasFlags), "CANVAS_FLAG_", M5b1)]
    [InlineData(typeof(CanvasPathVerb), "CANVAS_PATH_VERB_", M5b1)]
    [InlineData(typeof(CanvasBlendMode), "CANVAS_BLEND_", M5b1)]
    [InlineData(typeof(AspectRatioPreset), "ASPECT_RATIO_", Abi)]
    [InlineData(typeof(ImageFit), "IMAGE_FIT_", Abi)]
    [InlineData(typeof(TextAlign), "TEXT_ALIGN_", M5a)]
    [InlineData(typeof(TextOverflow), "TEXT_OVERFLOW_", M5a)]
    [InlineData(typeof(TextDirection), "TEXT_DIRECTION_", M7a)]
    [InlineData(typeof(ImageCropFlags), "IMAGE_CROP_FLAG_", M5a2)]
    [InlineData(typeof(NodeEffectFlags), "NODE_EFFECT_FLAG_", M6c)]
    [InlineData(typeof(FramePacketFlags), "FRAME_FLAG_", M6c, M7a, M13)]
    [InlineData(typeof(GradientKind), "GRADIENT_KIND_", M5a2)]
    [InlineData(typeof(GpuFxKind), "FX_KIND_", M13)]
    [InlineData(typeof(GpuFxLayerMode), "FX_LAYER_", M13)]
    [InlineData(typeof(GpuFxFlags), "FX_FLAG_", M13)]
    [InlineData(typeof(LightKind), "LIGHT_KIND_", M13)]
    [InlineData(typeof(LightSceneFlags), "LIGHT_SCENE_FLAG_", M13)]
    [InlineData(typeof(LightSourceFlags), "LIGHT_SOURCE_FLAG_", M13)]
    [InlineData(typeof(RenderCapabilities), "RENDER_CAP_", M13)]
    [InlineData(typeof(RaviaRendererBackendKind), "RENDERER_BACKEND_", M14)]
    [InlineData(typeof(RaviaRendererFailureStage), "FAILURE_STAGE_", M14)]
    [InlineData(typeof(RaviaCpuPixelFormat), "CPU_PIXEL_FORMAT_", M14)]
    [InlineData(typeof(RaviaCpuColorSpace), "CPU_COLOR_SPACE_", M14)]
    [InlineData(typeof(RaviaNativeRendererCapabilityFlags), "NATIVE_RENDERER_CAP_", M14)]
    [InlineData(typeof(RaviaAdapterAttemptFlags), "ADAPTER_ATTEMPT_FLAG_", M14)]
    [InlineData(typeof(RaviaImageDecoderMode), "DECODER_MODE_", Decoder)]
    [InlineData(typeof(RaviaSurfaceFlags), "SURFACE_FLAG_", Abi, M14)]
    [InlineData(typeof(RaviaSurfaceKind), "SURFACE_KIND_", Surface)]
    [InlineData(typeof(VideoPixelFormat), "VIDEO_PIXEL_FORMAT_", Video)]
    [InlineData(typeof(VideoColorSpace), "VIDEO_COLOR_SPACE_", Video)]
    [InlineData(typeof(VideoColorRange), "VIDEO_COLOR_RANGE_", Video)]
    [InlineData(typeof(VideoTransferFunction), "VIDEO_TRANSFER_", Video)]
    [InlineData(typeof(VideoFrameFlags), "VIDEO_FRAME_FLAG_", Video)]
    [InlineData(typeof(GpuViewportDepthFormat), "VIEWPORT_DEPTH_", Viewport)]
    [InlineData(typeof(GpuViewportFlags), "VIEWPORT_FLAG_", Viewport)]
    [InlineData(typeof(GpuVertexFormat), "VERTEX_FORMAT_", Viewport)]
    [InlineData(typeof(GpuPrimitiveTopology), "TOPOLOGY_", Viewport)]
    [InlineData(typeof(GpuCullMode), "CULL_MODE_", Viewport)]
    [InlineData(typeof(GpuBlendMode), "BLEND_MODE_", Viewport)]
    [InlineData(typeof(GpuDepthMode), "DEPTH_MODE_", Viewport)]
    [InlineData(typeof(GpuBufferUsage), "GPU_BUFFER_USAGE_", Viewport)]
    [InlineData(typeof(GpuIndexFormat), "INDEX_FORMAT_", Viewport)]
    [InlineData(typeof(GpuLoadOp), "LOAD_OP_", Viewport)]
    [InlineData(typeof(GpuDepthLoadOp), "DEPTH_LOAD_OP_", Viewport)]
    [InlineData(typeof(GpuNativeProducerKind), "PRODUCER_KIND_", Viewport)]
    public void Enum_HasTheValuesOfItsRustConstants(Type managed, string prefix, params string[] sources) =>
        AssertValues(managed, RustDeclarations.Read(sources).Constants(prefix));

    [Theory]
    [InlineData(typeof(RaviaStatus), "RaviaStatus", Abi)]
    [InlineData(typeof(DimensionUnit), "DimensionUnit", Abi)]
    [InlineData(typeof(CompressedTextureFormat), "RaviaCompressedTextureFormat", M5b1)]
    public void Enum_HasTheValuesOfItsRustEnum(Type managed, string rust, params string[] sources) =>
        AssertValues(managed, RustDeclarations.Read(sources).EnumValues(rust));

    /// <summary>These C# enums also have names without a Rust constant. Each of them is listed with its value.</summary>
    [Theory]
    [InlineData(typeof(StyleFlags), "STYLE_FLAG_", Abi, M4b, Visual)]
    [InlineData(typeof(NodeExtFlags), "NODE_EXT_FLAG_", M5a)]
    [InlineData(typeof(RichTextSpanFlags), "RICH_SPAN_FLAG_", M5a)]
    [InlineData(typeof(NodeLayoutFlags), "NODE_LAYOUT_FLAG_", M7a)]
    public void Flags_HaveEveryBitAndMaskOfTheirRustConstants(Type managed, string prefix, params string[] sources)
    {
        var values = Enum.GetNames(managed).ToDictionary(
            name => NameInRust(managed, name),
            name => Convert.ToUInt64(Enum.Parse(managed, name), CultureInfo.InvariantCulture));
        RustDeclarations declarations = RustDeclarations.Read(sources);
        Dictionary<string, ulong> native = declarations.Constants(prefix);
        Assert.NotEmpty(native);
        ulong used = 0;
        foreach ((string name, ulong expected) in native)
        {
            if (name.EndsWith("SHIFT", StringComparison.Ordinal))
            {
                // C# has no name for a shift. It must be the lowest bit of the mask, which is compared.
                Assert.Equal(expected, (ulong)BitOperations.TrailingZeroCount(native[name[..^5] + "MASK"]));
                continue;
            }

            Assert.True(values.TryGetValue(name, out ulong value), $"{managed.Name} has no {prefix}{name}");
            Assert.True(expected == value, $"{managed.Name} {name} is {value}, but Rust has {expected}");
            used |= expected;
        }

        foreach ((string name, string? expression) in s_managedOnly[managed])
        {
            ulong value = values[NameInRust(managed, name)];
            if (expression is null)
            {
                Assert.True(value != 0 && (value & used) == 0, $"{managed.Name}.{name} is {value}, but Rust uses this bit");
                used |= value;
                continue;
            }

            ulong expected = declarations.Value(expression, "u32");
            Assert.True(expected == value, $"{managed.Name}.{name} is {value}, but {expression} is {expected}");
        }

        Assert.Equal(
            s_managedOnly[managed].Keys.Order(StringComparer.Ordinal),
            Enum.GetNames(managed).Where(name => !native.ContainsKey(NameInRust(managed, name))).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FrameArena_HasTheCapacitiesThatTheNativeValidatorAccepts()
    {
        RustDeclarations declarations = RustDeclarations.Read(Abi, Visual, M4b, M5a, M5a2, M5b1, M6c, M13);
        Dictionary<string, ulong> capacities = declarations.Constants("MAX_");
        List<FieldInfo> managed = [.. typeof(FrameArena).GetFields(BindingFlags.Static | BindingFlags.Public)
            .Where(static field => field.IsLiteral && field.Name.StartsWith("Max", StringComparison.Ordinal))];
        Assert.NotEmpty(managed);
        foreach (FieldInfo field in managed)
        {
            Assert.True(capacities.TryGetValue(Normalize(field.Name[3..]), out ulong native), $"Rust has no capacity for {field.Name}");
            Assert.True(native == (ulong)(int)field.GetRawConstantValue()!, $"{field.Name} differs from Rust: {native}");
        }

        Assert.Equal((ulong)FrameArena.Utf8CapacityBytes, declarations.Constants("UTF8_CAPACITY_")["BYTES"]);
    }

    [Fact]
    public void NativeMethods_EveryImportIsAnExportOfTheLoadedEngine()
    {
        using var context = new RaviaGpuContext();
        List<string> imports = [.. typeof(NativeMethods).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(static method => method.GetCustomAttribute<LibraryImportAttribute>()?.EntryPoint
                ?? method.GetCustomAttribute<DllImportAttribute>()?.EntryPoint)
            .OfType<string>().Distinct(StringComparer.Ordinal)];
        Assert.NotEmpty(imports);
        List<string> missing = imports.FindAll(static name => !EngineProbeLibraryLoader.HasExport(name));
        Assert.Empty(missing);
    }

    /// <summary>Valid Rust in a form that the reader does not know. It must fail instead of comparing less.</summary>
    [Theory]
    [InlineData("#[repr(C)]\npub struct S {\n    pub a: u32,\n    pub b: u32\n}\nassert!(offset_of!(S, a) == 0);", "part of S")]
    [InlineData("#[repr(C)]\npub struct S {\n    pub a: u32,\n    pub b:\n        u32,\n}\nassert!(offset_of!(S, a) == 0);", "part of S")]
    [InlineData("#[repr(C)]\npub struct S {\n    pub a: u32,\n}\nassert!(offset_of!(S, a) == 0);\nassert!(offset_of!(S, a) == 4);", "2 values")]
    [InlineData("#[repr(u32)]\npub enum E {\n    A = 0,\n    B = 1\n}", "part of E")]
    [InlineData("pub const C_A: u32 = 1;\npub(crate) const C_B: u32 = 2;", "constant C_")]
    [InlineData("pub const C_A: u32 = 1;\n    pub const C_B: u32 = 2;", "constant C_")]
    public void RustDeclarations_FailOnWhatTheyCannotRead(string code, string message)
    {
        var declarations = new RustDeclarations(code);
        XunitException failure = Assert.ThrowsAny<XunitException>(() => _ = code[0] == 'p' ? declarations.Constants("C_").Count
            : code.Contains("enum", StringComparison.Ordinal) ? declarations.EnumValues("E").Count : declarations.FieldsOf("S").Count);
        Assert.Contains(message, failure.Message, StringComparison.Ordinal);
    }

    private static void AssertValues(Type managed, Dictionary<string, ulong> native)
    {
        Assert.NotEmpty(native);
        ulong all = 0;
        foreach (string name in Enum.GetNames(managed))
        {
            ulong value = Convert.ToUInt64(Enum.Parse(managed, name), CultureInfo.InvariantCulture);
            all |= value;
            bool found = native.Remove(NameInRust(managed, name), out ulong expected);
            Assert.True(found || (name == "None" && value == 0), $"Rust has no constant for {managed.Name}.{name}");
            Assert.True(!found || expected == value, $"{managed.Name}.{name} is {value}, but Rust has {expected}");
        }

        // A mask of all valid bits has no C# name.
        if (native.Remove("VALIDMASK", out ulong mask))
        {
            Assert.Equal(mask, all);
        }

        Assert.Empty(native.Keys);
    }

    /// <summary>
    /// A primitive must have the same size and kind, a pointer must be a pointer, and a nested struct must be the C# type
    /// that the struct cases list for the Rust name. The target of a pointer is not compared.
    /// </summary>
    private static void AssertType(FieldInfo field, Type managed, string rust)
    {
        bool same;
        if (rust.StartsWith('*'))
        {
            same = managed.IsPointer || managed == typeof(nint) || managed == typeof(nuint);
        }
        else if (char.IsUpper(rust[0]))
        {
            same = s_structs.Value.TryGetValue(rust, out Type? twin) && managed == twin;
        }
        else
        {
            same = s_primitives.TryGetValue(rust, out Type? expected) && (managed.IsEnum ? Enum.GetUnderlyingType(managed) : managed) == expected;
        }

        Assert.True(same, $"{field.DeclaringType!.Name}.{field.Name} is {managed.Name}, but Rust has {rust}");
    }

    private static string NameInRust(Type managed, string name) =>
        s_renamed.TryGetValue($"{managed.Name}.{name}", out string? renamed) ? renamed : Normalize(name);

    private static string Normalize(string name) => name.Replace("_", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
}
