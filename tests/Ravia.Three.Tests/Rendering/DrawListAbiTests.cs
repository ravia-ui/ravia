using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Three.Interop;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>Must-fail #1 (plan F1b §6.1) / m10b row 3 (ABI v2, §6): the C# flush mirrors match the plan table and the native library.</summary>
public sealed class DrawListAbiTests
{
    [Fact]
    public void Sizes_MatchPlanTable()
    {
        Assert.Equal(112, Unsafe.SizeOf<RaviaThreeDrawItem>());
        Assert.Equal(192, Unsafe.SizeOf<RaviaThreeMaterialRecord>());
        Assert.Equal(96, Unsafe.SizeOf<RaviaThreeLight>());
        Assert.Equal(40, Unsafe.SizeOf<RaviaThreeUpload>());
        Assert.Equal(8, Unsafe.SizeOf<RaviaThreeRelease>());
        Assert.Equal(72, Unsafe.SizeOf<RaviaThreeInfo>());
        Assert.Equal(360, Unsafe.SizeOf<RaviaThreeFrameDesc>());
        Assert.Equal(36, Unsafe.SizeOf<RaviaThreeAbiSizes>());
        Assert.Equal(64, Unsafe.SizeOf<RaviaThreeTexture>());
        Assert.Equal(704, Unsafe.SizeOf<RaviaThreeMaterialMaps>());
    }

    [Theory]
    [InlineData(nameof(RaviaThreeDrawItem.World), 0)]
    [InlineData(nameof(RaviaThreeDrawItem.Sphere), 64)]
    [InlineData(nameof(RaviaThreeDrawItem.Geometry), 80)]
    [InlineData(nameof(RaviaThreeDrawItem.Material), 84)]
    [InlineData(nameof(RaviaThreeDrawItem.ObjectId), 88)]
    [InlineData(nameof(RaviaThreeDrawItem.RenderOrder), 92)]
    [InlineData(nameof(RaviaThreeDrawItem.GroupOrder), 96)]
    [InlineData(nameof(RaviaThreeDrawItem.Flags), 100)]
    [InlineData(nameof(RaviaThreeDrawItem.DrawStart), 104)]
    [InlineData(nameof(RaviaThreeDrawItem.DrawCount), 108)]
    public void DrawItem_Offsets(string field, int offset) => Assert.Equal(offset, (int)Marshal.OffsetOf<RaviaThreeDrawItem>(field));

    [Theory]
    [InlineData(nameof(RaviaThreeMaterialRecord.Slot), 0)]
    [InlineData(nameof(RaviaThreeMaterialRecord.Kind), 4)]
    [InlineData(nameof(RaviaThreeMaterialRecord.Side), 8)]
    [InlineData(nameof(RaviaThreeMaterialRecord.Flags), 12)]
    [InlineData(nameof(RaviaThreeMaterialRecord.Color), 16)]
    [InlineData(nameof(RaviaThreeMaterialRecord.AlphaTest), 32)]
    [InlineData(nameof(RaviaThreeMaterialRecord.DepthPacking), 36)]
    [InlineData(nameof(RaviaThreeMaterialRecord.Version), 40)]
    [InlineData(nameof(RaviaThreeMaterialRecord.Reserved), 44)]
    [InlineData(nameof(RaviaThreeMaterialRecord.Params), 48)]
    public void MaterialRecord_Offsets(string field, int offset) => Assert.Equal(offset, (int)Marshal.OffsetOf<RaviaThreeMaterialRecord>(field));

    [Theory]
    [InlineData(nameof(RaviaThreeLight.Kind), 0)]
    [InlineData(nameof(RaviaThreeLight.Flags), 4)]
    [InlineData(nameof(RaviaThreeLight.Shadow), 8)]
    [InlineData(nameof(RaviaThreeLight.Reserved), 12)]
    [InlineData(nameof(RaviaThreeLight.Color), 16)]
    [InlineData(nameof(RaviaThreeLight.Position), 32)]
    [InlineData(nameof(RaviaThreeLight.Direction), 48)]
    [InlineData(nameof(RaviaThreeLight.Cone), 64)]
    [InlineData(nameof(RaviaThreeLight.Ground), 80)]
    public void Light_Offsets(string field, int offset) => Assert.Equal(offset, (int)Marshal.OffsetOf<RaviaThreeLight>(field));

    [Theory]
    [InlineData(nameof(RaviaThreeUpload.Geometry), 0)]
    [InlineData(nameof(RaviaThreeUpload.Attribute), 4)]
    [InlineData(nameof(RaviaThreeUpload.Component), 8)]
    [InlineData(nameof(RaviaThreeUpload.ItemSize), 12)]
    [InlineData(nameof(RaviaThreeUpload.Count), 16)]
    [InlineData(nameof(RaviaThreeUpload.Version), 20)]
    [InlineData(nameof(RaviaThreeUpload.Data), 24)]
    [InlineData(nameof(RaviaThreeUpload.ByteLen), 32)]
    public void Upload_Offsets(string field, int offset) => Assert.Equal(offset, (int)Marshal.OffsetOf<RaviaThreeUpload>(field));

    [Theory]
    [InlineData(nameof(RaviaThreeRelease.Kind), 0)]
    [InlineData(nameof(RaviaThreeRelease.Slot), 4)]
    public void Release_Offsets(string field, int offset) => Assert.Equal(offset, (int)Marshal.OffsetOf<RaviaThreeRelease>(field));

    [Theory]
    [InlineData(nameof(RaviaThreeInfo.Calls), 0)]
    [InlineData(nameof(RaviaThreeInfo.DrawCalls), 4)]
    [InlineData(nameof(RaviaThreeInfo.Triangles), 8)]
    [InlineData(nameof(RaviaThreeInfo.Lines), 12)]
    [InlineData(nameof(RaviaThreeInfo.Culled), 16)]
    [InlineData(nameof(RaviaThreeInfo.Errors), 20)]
    [InlineData(nameof(RaviaThreeInfo.Geometries), 24)]
    [InlineData(nameof(RaviaThreeInfo.Materials), 28)]
    [InlineData(nameof(RaviaThreeInfo.SampleCount), 32)]
    [InlineData(nameof(RaviaThreeInfo.PixelRatio), 36)]
    [InlineData(nameof(RaviaThreeInfo.Flags), 40)]
    [InlineData(nameof(RaviaThreeInfo.ResyncEpoch), 44)]
    [InlineData(nameof(RaviaThreeInfo.TargetBytes), 48)]
    [InlineData(nameof(RaviaThreeInfo.Textures), 56)]
    [InlineData(nameof(RaviaThreeInfo.TexturesRejected), 60)]
    [InlineData(nameof(RaviaThreeInfo.TextureBytes), 64)]
    public void Info_Offsets(string field, int offset) => Assert.Equal(offset, (int)Marshal.OffsetOf<RaviaThreeInfo>(field));

    [Theory]
    [InlineData(nameof(RaviaThreeFrameDesc.Environment), 344)]
    [InlineData(nameof(RaviaThreeFrameDesc.EnvironmentCount), 352)]
    [InlineData(nameof(RaviaThreeFrameDesc.EnvironmentReserved), 356)]
    [InlineData(nameof(RaviaThreeFrameDesc.AbiVersion), 0)]
    [InlineData(nameof(RaviaThreeFrameDesc.StructSize), 4)]
    [InlineData(nameof(RaviaThreeFrameDesc.View), 8)]
    [InlineData(nameof(RaviaThreeFrameDesc.Projection), 72)]
    [InlineData(nameof(RaviaThreeFrameDesc.Clear), 136)]
    [InlineData(nameof(RaviaThreeFrameDesc.Flags), 152)]
    [InlineData(nameof(RaviaThreeFrameDesc.ToneMapping), 156)]
    [InlineData(nameof(RaviaThreeFrameDesc.Exposure), 160)]
    [InlineData(nameof(RaviaThreeFrameDesc.OutputColorSpace), 164)]
    [InlineData(nameof(RaviaThreeFrameDesc.PixelRatio), 168)]
    [InlineData(nameof(RaviaThreeFrameDesc.Width), 172)]
    [InlineData(nameof(RaviaThreeFrameDesc.Height), 176)]
    [InlineData(nameof(RaviaThreeFrameDesc.Reserved), 180)]
    [InlineData(nameof(RaviaThreeFrameDesc.Items), 184)]
    [InlineData(nameof(RaviaThreeFrameDesc.ItemCount), 192)]
    [InlineData(nameof(RaviaThreeFrameDesc.MaterialCount), 196)]
    [InlineData(nameof(RaviaThreeFrameDesc.Materials), 200)]
    [InlineData(nameof(RaviaThreeFrameDesc.Uploads), 208)]
    [InlineData(nameof(RaviaThreeFrameDesc.UploadCount), 216)]
    [InlineData(nameof(RaviaThreeFrameDesc.ReleaseCount), 220)]
    [InlineData(nameof(RaviaThreeFrameDesc.Releases), 224)]
    [InlineData(nameof(RaviaThreeFrameDesc.InfoOut), 232)]
    [InlineData(nameof(RaviaThreeFrameDesc.Lights), 240)]
    [InlineData(nameof(RaviaThreeFrameDesc.LightCount), 248)]
    [InlineData(nameof(RaviaThreeFrameDesc.FogKind), 252)]
    [InlineData(nameof(RaviaThreeFrameDesc.FogColor), 256)]
    [InlineData(nameof(RaviaThreeFrameDesc.FogParams), 272)]
    [InlineData(nameof(RaviaThreeFrameDesc.Reserved2), 288)]
    [InlineData(nameof(RaviaThreeFrameDesc.Textures), 304)]
    [InlineData(nameof(RaviaThreeFrameDesc.TextureCount), 312)]
    [InlineData(nameof(RaviaThreeFrameDesc.MaterialMapCount), 316)]
    [InlineData(nameof(RaviaThreeFrameDesc.MaterialMaps), 320)]
    [InlineData(nameof(RaviaThreeFrameDesc.Shadows), 328)]
    [InlineData(nameof(RaviaThreeFrameDesc.ShadowCount), 336)]
    [InlineData(nameof(RaviaThreeFrameDesc.ShadowMode), 340)]
    public void FrameDesc_Offsets(string field, int offset) => Assert.Equal(offset, (int)Marshal.OffsetOf<RaviaThreeFrameDesc>(field));

    [Fact]
    public unsafe void Sizes_MatchNativeExport()
    {
        RaviaThreeAbiSizes sizes = default;
        Assert.Equal(ThreeNativeStatus.Ok, ThreeNative.AbiSizes(&sizes));
        Assert.Equal((uint)Unsafe.SizeOf<RaviaThreeDrawItem>(), sizes.DrawItem);
        Assert.Equal((uint)Unsafe.SizeOf<RaviaThreeMaterialRecord>(), sizes.MaterialRecord);
        Assert.Equal((uint)Unsafe.SizeOf<RaviaThreeUpload>(), sizes.Upload);
        Assert.Equal((uint)Unsafe.SizeOf<RaviaThreeRelease>(), sizes.Release);
        Assert.Equal((uint)Unsafe.SizeOf<RaviaThreeInfo>(), sizes.Info);
        Assert.Equal((uint)Unsafe.SizeOf<RaviaThreeFrameDesc>(), sizes.FrameDesc);
        Assert.Equal((uint)Unsafe.SizeOf<RaviaThreeLight>(), sizes.Light);
        Assert.Equal((uint)Unsafe.SizeOf<RaviaThreeTexture>(), sizes.Texture);
        Assert.Equal((uint)Unsafe.SizeOf<RaviaThreeMaterialMaps>(), sizes.MaterialMaps);
        Assert.Equal(ThreeNativeStatus.NullPointer, ThreeNative.AbiSizes(null));
    }

    [Fact]
    public unsafe void Submit_RejectsBadHeaders()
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
            desc.AbiVersion = ThreeAbi.AbiVersion + 1;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit(&desc));
            desc.AbiVersion = 1;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit(&desc));
            desc.AbiVersion = ThreeAbi.AbiVersion;
            desc.StructSize = 240;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit(&desc));
            desc.StructSize = (uint)sizeof(RaviaThreeFrameDesc);
            desc.Reserved2[1] = 1;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit(&desc));
            desc.Reserved2[1] = 0;
            desc.FogKind = 3;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit(&desc));
            desc.FogKind = ThreeAbi.FogLinear;
            desc.FogParams[0] = float.NaN;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit(&desc));
            desc.FogKind = ThreeAbi.FogNone;
            desc.FogParams[0] = 0;
            desc.AbiVersion = ThreeAbi.AbiVersion;
            desc.StructSize = 8;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit(&desc));
            Assert.Equal(ThreeNativeStatus.NullPointer, renderer.Submit(null));
        }

        RaviaThreeFrameDesc after = default;
        Assert.Equal(ThreeNativeStatus.NullPointer, renderer.Submit(&after));
    }
}
