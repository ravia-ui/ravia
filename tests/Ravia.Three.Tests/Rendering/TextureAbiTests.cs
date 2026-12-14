using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Three.Interop;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Must-fail #2, C# half (plan m10b F2b §6): the ABI v3 texture records match <c>abi.rs</c> (sizes, offsets, constants),
/// the native export reports the same sizes, v2 descriptors and non-zero <c>reserved3</c> are rejected, and invalid
/// texture / maps records are counted as errors without failing the submit.
/// </summary>
public sealed class TextureAbiTests
{
    [Fact]
    public void Sizes_MatchPlan()
    {
        Assert.Equal(3u, ThreeAbi.AbiVersion);
        Assert.Equal(64, Unsafe.SizeOf<RaviaThreeTexture>());
        Assert.Equal(32, Unsafe.SizeOf<RaviaThreeMapEntry>());
        Assert.Equal(704, Unsafe.SizeOf<RaviaThreeMaterialMaps>());
        Assert.Equal(72, Unsafe.SizeOf<RaviaThreeInfo>());
        Assert.Equal(344, Unsafe.SizeOf<RaviaThreeFrameDesc>());
        Assert.Equal(36, Unsafe.SizeOf<RaviaThreeAbiSizes>());
    }

    [Theory]
    [InlineData(nameof(RaviaThreeTexture.Slot), 0)]
    [InlineData(nameof(RaviaThreeTexture.Version), 4)]
    [InlineData(nameof(RaviaThreeTexture.Width), 8)]
    [InlineData(nameof(RaviaThreeTexture.Height), 12)]
    [InlineData(nameof(RaviaThreeTexture.Format), 16)]
    [InlineData(nameof(RaviaThreeTexture.ColorSpace), 20)]
    [InlineData(nameof(RaviaThreeTexture.Flags), 24)]
    [InlineData(nameof(RaviaThreeTexture.WrapS), 28)]
    [InlineData(nameof(RaviaThreeTexture.WrapT), 32)]
    [InlineData(nameof(RaviaThreeTexture.MagFilter), 36)]
    [InlineData(nameof(RaviaThreeTexture.MinFilter), 40)]
    [InlineData(nameof(RaviaThreeTexture.Anisotropy), 44)]
    [InlineData(nameof(RaviaThreeTexture.Data), 48)]
    [InlineData(nameof(RaviaThreeTexture.ByteLen), 56)]
    public void Texture_Offsets(string field, int offset) => Assert.Equal(offset, (int)Marshal.OffsetOf<RaviaThreeTexture>(field));

    [Theory]
    [InlineData(nameof(RaviaThreeMapEntry.Texture), 0)]
    [InlineData(nameof(RaviaThreeMapEntry.Channel), 4)]
    [InlineData(nameof(RaviaThreeMapEntry.UvMatrix), 8)]
    public void MapEntry_Offsets(string field, int offset) => Assert.Equal(offset, (int)Marshal.OffsetOf<RaviaThreeMapEntry>(field));

    [Theory]
    [InlineData(nameof(RaviaThreeMaterialMaps.Material), 0)]
    [InlineData(nameof(RaviaThreeMaterialMaps.Mask), 4)]
    [InlineData(nameof(RaviaThreeMaterialMaps.NormalScale), 8)]
    [InlineData(nameof(RaviaThreeMaterialMaps.ClearcoatNormalScale), 16)]
    [InlineData(nameof(RaviaThreeMaterialMaps.BumpScale), 24)]
    [InlineData(nameof(RaviaThreeMaterialMaps.DisplacementScale), 28)]
    [InlineData(nameof(RaviaThreeMaterialMaps.DisplacementBias), 32)]
    [InlineData(nameof(RaviaThreeMaterialMaps.AoMapIntensity), 36)]
    [InlineData(nameof(RaviaThreeMaterialMaps.LightMapIntensity), 40)]
    [InlineData(nameof(RaviaThreeMaterialMaps.ReservedF), 44)]
    [InlineData(nameof(RaviaThreeMaterialMaps.Reserved), 56)]
    [InlineData(nameof(RaviaThreeMaterialMaps.Maps), 64)]
    public void MaterialMaps_Offsets(string field, int offset) => Assert.Equal(offset, (int)Marshal.OffsetOf<RaviaThreeMaterialMaps>(field));

    [Fact]
    public void Constants_MatchAbiRs()
    {
        Assert.Equal(5u, ThreeAbi.AttrUv1);
        Assert.Equal(6, ThreeAbi.AttrCount);
        Assert.Equal(2u, ThreeAbi.ReleaseTexture);
        Assert.Equal(1u << 3, ThreeAbi.InfoTexturesOverBudget);
        Assert.Equal(
            [0u, 1u, 2u, 3u, 4u, 5u, 6u],
            new[] { ThreeAbi.TexRgba8, ThreeAbi.TexR8, ThreeAbi.TexRg8, ThreeAbi.TexRgba16F, ThreeAbi.TexRgba32F, ThreeAbi.TexR32F, ThreeAbi.TexR16F });
        Assert.Equal((0u, 1u), (ThreeAbi.TexColorSpaceLinear, ThreeAbi.TexColorSpaceSrgb));
        Assert.Equal((1u, 2u, 4u), (ThreeAbi.TexfFlipY, ThreeAbi.TexfGenerateMipmaps, ThreeAbi.TexfPremultiplyAlpha));
        Assert.Equal(
            Enumerable.Range(0, 20),
            new[]
            {
                ThreeAbi.MapMap, ThreeAbi.MapAlpha, ThreeAbi.MapAo, ThreeAbi.MapLight, ThreeAbi.MapEmissive, ThreeAbi.MapNormal,
                ThreeAbi.MapBump, ThreeAbi.MapDisplacement, ThreeAbi.MapRoughness, ThreeAbi.MapMetalness, ThreeAbi.MapSpecular,
                ThreeAbi.MapGradient, ThreeAbi.MapMatcap, ThreeAbi.MapClearcoat, ThreeAbi.MapClearcoatRoughness,
                ThreeAbi.MapClearcoatNormal, ThreeAbi.MapSheenColor, ThreeAbi.MapSheenRoughness, ThreeAbi.MapSpecularIntensity,
                ThreeAbi.MapSpecularColor,
            });
        Assert.Equal(20, ThreeAbi.MapCount);
        Assert.Equal(uint.MaxValue, ThreeAbi.MapNoTexture);
    }

    [Fact]
    public unsafe void NativeSizes_IncludeTextureRecords()
    {
        RaviaThreeAbiSizes sizes = default;
        Assert.Equal(ThreeNativeStatus.Ok, ThreeNative.AbiSizes(&sizes));
        Assert.Equal(64u, sizes.Texture);
        Assert.Equal(704u, sizes.MaterialMaps);
        Assert.Equal(72u, sizes.Info);
        Assert.Equal(344u, sizes.FrameDesc);
    }

    [Fact]
    public unsafe void Submit_RejectsV2AndReserved3()
    {
        Assert.True(ThreeRenderer.TryCreate(out ThreeRenderer? renderer));
        using (renderer)
        {
            RaviaThreeFrameDesc desc = default;
            desc.AbiVersion = ThreeAbi.AbiVersion;
            desc.StructSize = (uint)sizeof(RaviaThreeFrameDesc);
            desc.Exposure = 1;
            desc.PixelRatio = 1;
            Assert.Equal(ThreeNativeStatus.Ok, renderer.Submit(&desc));

            desc.AbiVersion = 2;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit(&desc));
            desc.StructSize = 304;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit(&desc));

            desc.AbiVersion = ThreeAbi.AbiVersion;
            desc.StructSize = (uint)sizeof(RaviaThreeFrameDesc);
            desc.Reserved3[2] = 1;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit(&desc));
            desc.Reserved3[2] = 0;

            // A count without an array is a malformed descriptor.
            desc.TextureCount = 1;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit(&desc));
            desc.TextureCount = 0;
            desc.MaterialMapCount = 1;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit(&desc));
            desc.MaterialMapCount = 0;
            Assert.Equal(ThreeNativeStatus.Ok, renderer.Submit(&desc));
        }
    }

    [Fact]
    public unsafe void PurgeTextures_OnLiveAndDisposedRenderer()
    {
        Assert.True(ThreeRenderer.TryCreate(out ThreeRenderer? renderer));
        Assert.Equal(ThreeNativeStatus.Ok, renderer!.PurgeTextures());
        renderer.Dispose();
        Assert.Equal(ThreeNativeStatus.NullPointer, renderer.PurgeTextures());
    }

    [Fact]
    public unsafe void InvalidRecords_CountErrors_AndValidUploadMatchesByteFormula()
    {
        using var rig = new ThreeTestRig(32, 32);
        var scene = new Scene();
        var texture = new DataTexture(new byte[8 * 4 * 4], 8, 4) { NeedsUpdate = true, GenerateMipmaps = true, MinFilter = ThreeConstants.LinearMipmapLinearFilter };
        var mesh = new Mesh(new PlaneGeometry(), new MeshBasicMaterial { Map = texture });
        scene.Add(mesh);
        var camera = new PerspectiveCamera(50, 1, 0.1f, 10);
        camera.Position.Set(0, 0, 2);
        rig.RenderWarm(scene, camera);
        Assert.Equal(0, rig.Renderer.Info.Render.Errors);
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);

        // 8×4 RGBA8 with mips: 8·4 + 4·2 + 2·1 + 1·1 texels × 4 B.
        Assert.Equal((32 + 8 + 2 + 1) * 4, rig.Renderer.Info.Memory.TextureBytes);
        Assert.Equal(rig.Renderer.Info.Memory.TextureBytes, rig.Renderer.Tracker.TextureBytes);

        rig.Renderer.TestBeforeSubmit = static writer =>
        {
            RaviaThreeTexture* bad = writer.AddTexture();
            bad->Slot = 900;
            bad->Width = 1;
            bad->Height = 1;
            bad->WrapS = ThreeConstants.ClampToEdgeWrapping;
            bad->WrapT = ThreeConstants.ClampToEdgeWrapping;
            bad->MagFilter = 999; // unknown filter
            bad->MinFilter = ThreeConstants.LinearFilter;
            bad->Anisotropy = 1;

            RaviaThreeMaterialMaps* maps = writer.AddMaterialMaps();
            maps->Material = 0;
            maps->Reserved[1] = 7; // reserved must be zero
        };
        long errorsBefore = rig.Renderer.Info.Render.Errors;
        rig.Renderer.Info.AutoReset = false;
        rig.Frame();
        Assert.Equal(errorsBefore + 2, rig.Renderer.Info.Render.Errors);
        rig.Renderer.TestBeforeSubmit = null;
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);
    }
}
