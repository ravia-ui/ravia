using System.Runtime.InteropServices;

namespace Ravia.Three.Interop;

/// <summary>
/// Constants of the <c>ravia_three</c> flush ABI (plan <c>m10a</c> F1b §6.1, <c>abi_version</c> 1), mirroring
/// <c>native/ravia_three/src/abi.rs</c> bit for bit.
/// </summary>
internal static class ThreeAbi
{
    /// <summary>ABI version carried in <see cref="RaviaThreeFrameDesc.AbiVersion"/>.</summary>
    internal const uint AbiVersion = 1;

    /// <summary>Draw item flag: the object is frustum culled.</summary>
    internal const uint ItemFrustumCulled = 1u << 0;

    /// <summary>Draw item flag: <c>matrixWorld</c> has a negative determinant.</summary>
    internal const uint ItemNegativeDeterminant = 1u << 1;

    /// <summary><see cref="RaviaThreeDrawItem.DrawCount"/> meaning "the whole geometry".</summary>
    internal const uint DrawCountAll = uint.MaxValue;

    /// <summary>Material kind: <c>MeshBasicMaterial</c>.</summary>
    internal const uint MaterialBasic = 0;

    /// <summary>Material kind: <c>MeshNormalMaterial</c>.</summary>
    internal const uint MaterialNormal = 1;

    /// <summary>Material kind: <c>MeshDepthMaterial</c> (accepted, not rendered in F1b-1).</summary>
    internal const uint MaterialDepth = 2;

    /// <summary>Material flag: <c>transparent</c>.</summary>
    internal const uint MatTransparent = 1u << 0;

    /// <summary>Material flag: <c>depthTest</c>.</summary>
    internal const uint MatDepthTest = 1u << 1;

    /// <summary>Material flag: <c>depthWrite</c>.</summary>
    internal const uint MatDepthWrite = 1u << 2;

    /// <summary>Material flag: <c>wireframe</c>.</summary>
    internal const uint MatWireframe = 1u << 3;

    /// <summary>Material flag: <c>vertexColors</c>.</summary>
    internal const uint MatVertexColors = 1u << 4;

    /// <summary>Material flag: <c>flatShading</c>.</summary>
    internal const uint MatFlatShading = 1u << 5;

    /// <summary>Material flag: <c>visible</c>.</summary>
    internal const uint MatVisible = 1u << 6;

    /// <summary>Upload attribute: <c>position</c>.</summary>
    internal const uint AttrPosition = 0;

    /// <summary>Upload attribute: <c>normal</c>.</summary>
    internal const uint AttrNormal = 1;

    /// <summary>Upload attribute: <c>uv</c>.</summary>
    internal const uint AttrUv = 2;

    /// <summary>Upload attribute: <c>color</c>.</summary>
    internal const uint AttrColor = 3;

    /// <summary>Upload attribute: the index.</summary>
    internal const uint AttrIndex = 4;

    /// <summary>Upload component: <c>f32</c>.</summary>
    internal const uint ComponentF32 = 0;

    /// <summary>Upload component: <c>u16</c>.</summary>
    internal const uint ComponentU16 = 1;

    /// <summary>Upload component: <c>u32</c>.</summary>
    internal const uint ComponentU32 = 2;

    /// <summary>Release kind: a geometry slot.</summary>
    internal const uint ReleaseGeometry = 0;

    /// <summary>Release kind: a material slot.</summary>
    internal const uint ReleaseMaterial = 1;

    /// <summary>Info flag: targets were degraded (MSAA fell back to 1×).</summary>
    internal const uint InfoDegraded = 1u << 0;

    /// <summary>Info flag: the target budget floor was hit (never set in F1b-1).</summary>
    internal const uint InfoOverBudget = 1u << 1;

    /// <summary>Info flag: no device is cached yet, so this submit's uploads were not consumed.</summary>
    internal const uint InfoUploadsDeferred = 1u << 2;

    /// <summary>Frame flag: <c>renderer.autoClear</c>.</summary>
    internal const uint FrameAutoClear = 1u << 0;

    /// <summary>Frame flag: <c>renderer.sortObjects</c>.</summary>
    internal const uint FrameSortObjects = 1u << 1;

    /// <summary>Frame flag: <c>alpha</c> (transparent drawing buffer).</summary>
    internal const uint FrameAlpha = 1u << 2;

    /// <summary>Frame flag: multisampled (4×) targets (<c>antialias</c> or <c>samples &gt; 0</c>).</summary>
    internal const uint FrameMultisample = 1u << 3;
}

/// <summary>One mesh to draw (<c>RaviaThreeDrawItem</c>, 112 B).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RaviaThreeDrawItem
{
    /// <summary><c>object.matrixWorld</c>, column-major.</summary>
    public fixed float World[16];

    /// <summary>World-space bounding sphere: centre xyz, radius.</summary>
    public fixed float Sphere[4];

    /// <summary>Geometry slot.</summary>
    public uint Geometry;

    /// <summary>Material slot.</summary>
    public uint Material;

    /// <summary><c>object.id</c> (sort tie-break).</summary>
    public uint ObjectId;

    /// <summary><c>object.renderOrder</c>.</summary>
    public int RenderOrder;

    /// <summary>Group order inherited from the nearest <c>Group</c> ancestor.</summary>
    public int GroupOrder;

    /// <summary><c>ThreeAbi.Item*</c> bits.</summary>
    public uint Flags;

    /// <summary><c>geometry.drawRange.start</c>.</summary>
    public uint DrawStart;

    /// <summary><c>geometry.drawRange.count</c>; <see cref="ThreeAbi.DrawCountAll"/> = all.</summary>
    public uint DrawCount;
}

/// <summary>A material's render state (<c>RaviaThreeMaterialRecord</c>, 48 B).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RaviaThreeMaterialRecord
{
    /// <summary>Material slot.</summary>
    public uint Slot;

    /// <summary><c>ThreeAbi.Material*</c> kind.</summary>
    public uint Kind;

    /// <summary>Side (0 front, 1 back, 2 double).</summary>
    public uint Side;

    /// <summary><c>ThreeAbi.Mat*</c> bits.</summary>
    public uint Flags;

    /// <summary>Linear RGB colour and opacity.</summary>
    public fixed float Color[4];

    /// <summary><c>material.alphaTest</c>.</summary>
    public float AlphaTest;

    /// <summary><c>material.depthPacking</c> (depth material only).</summary>
    public uint DepthPacking;

    /// <summary><c>material.version</c>.</summary>
    public uint Version;

    /// <summary>Must be zero.</summary>
    public uint Reserved;
}

/// <summary>A whole-attribute upload (<c>RaviaThreeUpload</c>, 40 B).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RaviaThreeUpload
{
    /// <summary>Geometry slot.</summary>
    public uint Geometry;

    /// <summary><c>ThreeAbi.Attr*</c>.</summary>
    public uint Attribute;

    /// <summary><c>ThreeAbi.Component*</c>.</summary>
    public uint Component;

    /// <summary>Components per item.</summary>
    public uint ItemSize;

    /// <summary>Item count.</summary>
    public uint Count;

    /// <summary><c>attribute.version</c>.</summary>
    public uint Version;

    /// <summary>Pointer to the data (valid only during the submit call).</summary>
    public ulong Data;

    /// <summary>Byte length of <see cref="Data"/>.</summary>
    public ulong ByteLen;
}

/// <summary>A slot release (<c>RaviaThreeRelease</c>, 8 B).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RaviaThreeRelease
{
    /// <summary><c>ThreeAbi.Release*</c>.</summary>
    public uint Kind;

    /// <summary>Slot to release.</summary>
    public uint Slot;
}

/// <summary>Per-submit statistics (<c>RaviaThreeInfo</c>, 56 B).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RaviaThreeInfo
{
    /// <summary>Total submits of this renderer.</summary>
    public uint Calls;

    /// <summary>Draws recorded for this submit.</summary>
    public uint DrawCalls;

    /// <summary>Triangles drawn (r186 count / 3, wireframe meshes included).</summary>
    public uint Triangles;

    /// <summary>Lines drawn.</summary>
    public uint Lines;

    /// <summary>Items rejected by frustum culling.</summary>
    public uint Culled;

    /// <summary>Invalid records skipped plus pipeline failures since the last submit.</summary>
    public uint Errors;

    /// <summary>Resident geometry slots.</summary>
    public uint Geometries;

    /// <summary>Known material slots.</summary>
    public uint Materials;

    /// <summary>Sample count of the scene targets.</summary>
    public uint SampleCount;

    /// <summary>Effective pixel ratio.</summary>
    public float PixelRatio;

    /// <summary><c>ThreeAbi.Info*</c> bits.</summary>
    public uint Flags;

    /// <summary>Bumped whenever GPU state was dropped; C# re-sends all uploads when it changes.</summary>
    public uint ResyncEpoch;

    /// <summary>Bytes of the renderer-owned scene targets.</summary>
    public ulong TargetBytes;
}

/// <summary>One <c>renderer.render(scene, camera)</c> flush (<c>RaviaThreeFrameDesc</c>, 240 B).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RaviaThreeFrameDesc
{
    /// <summary>Must be <see cref="ThreeAbi.AbiVersion"/>.</summary>
    public uint AbiVersion;

    /// <summary>Must be the size of this struct (240).</summary>
    public uint StructSize;

    /// <summary><c>camera.matrixWorldInverse</c>, column-major.</summary>
    public fixed float View[16];

    /// <summary><c>camera.projectionMatrix</c> (WebGPU clip space), column-major.</summary>
    public fixed float Projection[16];

    /// <summary>Clear colour, premultiplied linear RGBA.</summary>
    public fixed float Clear[4];

    /// <summary><c>ThreeAbi.Frame*</c> bits.</summary>
    public uint Flags;

    /// <summary>Tone mapping (0 none, 1 linear).</summary>
    public uint ToneMapping;

    /// <summary><c>renderer.toneMappingExposure</c>.</summary>
    public float Exposure;

    /// <summary>Output colour space (0 none, 1 sRGB, 2 linear sRGB).</summary>
    public uint OutputColorSpace;

    /// <summary><c>renderer.getPixelRatio()</c>.</summary>
    public float PixelRatio;

    /// <summary>Logical width; <c>&lt;= 0</c> → the output size.</summary>
    public float Width;

    /// <summary>Logical height; <c>&lt;= 0</c> → the output size.</summary>
    public float Height;

    /// <summary>Must be zero.</summary>
    public uint Reserved;

    /// <summary><c>*const RaviaThreeDrawItem</c>.</summary>
    public ulong Items;

    /// <summary>Number of items.</summary>
    public uint ItemCount;

    /// <summary>Number of material records.</summary>
    public uint MaterialCount;

    /// <summary><c>*const RaviaThreeMaterialRecord</c>.</summary>
    public ulong Materials;

    /// <summary><c>*const RaviaThreeUpload</c>.</summary>
    public ulong Uploads;

    /// <summary>Number of uploads.</summary>
    public uint UploadCount;

    /// <summary>Number of releases.</summary>
    public uint ReleaseCount;

    /// <summary><c>*const RaviaThreeRelease</c>.</summary>
    public ulong Releases;

    /// <summary><c>*mut RaviaThreeInfo</c> (may be null).</summary>
    public ulong InfoOut;
}

/// <summary>Sizes of the flush structs reported by <c>ravia_three_abi_sizes</c> (24 B).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RaviaThreeAbiSizes
{
    /// <summary>Size of <see cref="RaviaThreeDrawItem"/>.</summary>
    public uint DrawItem;

    /// <summary>Size of <see cref="RaviaThreeMaterialRecord"/>.</summary>
    public uint MaterialRecord;

    /// <summary>Size of <see cref="RaviaThreeUpload"/>.</summary>
    public uint Upload;

    /// <summary>Size of <see cref="RaviaThreeRelease"/>.</summary>
    public uint Release;

    /// <summary>Size of <see cref="RaviaThreeInfo"/>.</summary>
    public uint Info;

    /// <summary>Size of <see cref="RaviaThreeFrameDesc"/>.</summary>
    public uint FrameDesc;
}
