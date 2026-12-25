using System.Runtime.InteropServices;

namespace Ravia.Three.Interop;

/// <summary>
/// Constants of the <c>ravia_three</c> flush ABI (plan <c>m10a</c> F1b §6.1; <c>abi_version</c> 2 adds lights, fog and lit parameters, plan <c>m10b</c> §6;
/// <c>abi_version</c> 3 adds textures, material maps and <c>uv1</c>, plan <c>m10b</c> F2b §6), mirroring <c>native/ravia_three/src/abi.rs</c> bit for bit.
/// The texture and material-maps constants live in <c>ThreeAbi.Textures.cs</c>.
/// </summary>
internal static partial class ThreeAbi
{
    /// <summary>ABI version carried in <see cref="RaviaThreeFrameDesc.AbiVersion"/>.</summary>
    internal const uint AbiVersion = 5;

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

    /// <summary>Material kind: <see cref="MeshLambertMaterial"/>.</summary>
    internal const uint MaterialLambert = 3;

    /// <summary>Material kind: <see cref="MeshPhongMaterial"/>.</summary>
    internal const uint MaterialPhong = 4;

    /// <summary>Material kind: <see cref="MeshStandardMaterial"/>.</summary>
    internal const uint MaterialStandard = 5;

    /// <summary>Material kind: <see cref="MeshPhysicalMaterial"/>.</summary>
    internal const uint MaterialPhysical = 6;

    /// <summary>Material kind: <see cref="MeshToonMaterial"/>.</summary>
    internal const uint MaterialToon = 7;

    /// <summary>Material kind: <see cref="MeshMatcapMaterial"/>.</summary>
    internal const uint MaterialMatcap = 8;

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

    /// <summary>Material flag: <c>material.fog</c>.</summary>
    internal const uint MatFog = 1u << 7;

    /// <summary><c>map</c> is a distance page of 3D text.</summary>
    internal const uint MatSdf = 1u << 8;

    /// <summary><c>map</c> is a colour page of 3D text.</summary>
    internal const uint MatTextColor = 1u << 9;

    /// <summary>Light kind: <see cref="AmbientLight"/>.</summary>
    internal const uint LightAmbient = 0;

    /// <summary>Light kind: <see cref="HemisphereLight"/>.</summary>
    internal const uint LightHemisphere = 1;

    /// <summary>Light kind: <see cref="DirectionalLight"/>.</summary>
    internal const uint LightDirectional = 2;

    /// <summary>Light kind: <see cref="PointLight"/>.</summary>
    internal const uint LightPoint = 3;

    /// <summary>Light kind: <see cref="SpotLight"/>.</summary>
    internal const uint LightSpot = 4;

    /// <summary>Fog kind: none.</summary>
    internal const uint FogNone = 0;

    /// <summary>Fog kind: <see cref="Fog"/> (linear).</summary>
    internal const uint FogLinear = 1;

    /// <summary>Fog kind: <see cref="FogExp2"/>.</summary>
    internal const uint FogExp2 = 2;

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

    /// <summary>Upload attribute: <c>uv1</c>, the second UV channel (v3).</summary>
    internal const uint AttrUv1 = 5;

    /// <summary>Number of attribute ids (<see cref="AttrPosition"/> … <see cref="AttrUv1"/>).</summary>
    internal const int AttrCount = 6;

    /// <summary>Upload component: <c>f32</c>.</summary>
    internal const uint ComponentF32 = 0;

    /// <summary>Upload component: <c>u16</c>.</summary>
    internal const uint ComponentU16 = 1;

    /// <summary>Upload component: <c>u32</c>.</summary>
    internal const uint ComponentU32 = 2;

    /// <summary>Release kind: a geometry slot.</summary>
    internal const uint ReleaseGeometry = 0;

    /// <summary>Release kind: a material slot (also drops its material maps, v3).</summary>
    internal const uint ReleaseMaterial = 1;

    /// <summary>Release kind: a texture slot (v3).</summary>
    internal const uint ReleaseTexture = 2;

    /// <summary>Info flag: targets were degraded (MSAA fell back to 1×).</summary>
    internal const uint InfoDegraded = 1u << 0;

    /// <summary>Info flag: the target budget floor was hit (never set in F1b-1).</summary>
    internal const uint InfoOverBudget = 1u << 1;

    /// <summary>Info flag: no device is cached yet, so this submit's uploads were not consumed.</summary>
    internal const uint InfoUploadsDeferred = 1u << 2;

    /// <summary>
    /// Info flag: the C# texture budget skipped an upload (plan F2b D10). Native never sets it: C# ORs it into
    /// <see cref="RendererInfo.Flags"/> after reading the native info.
    /// </summary>
    internal const uint InfoTexturesOverBudget = 1u << 3;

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

/// <summary>A material's render state (<c>RaviaThreeMaterialRecord</c>, 192 B).</summary>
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

    /// <summary>Lit parameters (36 floats, layout per kind, plan m10b §6.2; floats 25–35 must be 0).</summary>
    public fixed float Params[36];
}

/// <summary>One light (<c>RaviaThreeLight</c>, 96 B, plan m10b §6.3).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RaviaThreeLight
{
    /// <summary><c>LIGHT_*</c>.</summary>
    public uint Kind;

    /// <summary>Depth and projected texture request bits.</summary>
    public uint Flags;

    /// <summary>Shadow index or −1 when absent.</summary>
    public int Shadow;

    /// <summary>Must be zero.</summary>
    public uint Reserved;

    /// <summary>Linear RGB × intensity.</summary>
    public fixed float Color[4];

    /// <summary>World position; w = distance.</summary>
    public fixed float Position[4];

    /// <summary>Normalised world direction towards the light; w = decay.</summary>
    public fixed float Direction[4];

    /// <summary>Spot cone: x = cos(angle), y = cos(angle·(1 − penumbra)).</summary>
    public fixed float Cone[4];

    /// <summary>Hemisphere ground colour × intensity.</summary>
    public fixed float Ground[4];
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

/// <summary>Per-submit statistics (<c>RaviaThreeInfo</c>, 72 B).</summary>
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

    /// <summary>Resident texture slots (v3).</summary>
    public uint Textures;

    /// <summary>Texture records rejected by validation in this submit (also counted in <see cref="Errors"/>) (v3).</summary>
    public uint TexturesRejected;

    /// <summary>Bytes of the resident textures: Σ levels <c>max(1, w &gt;&gt; l) · max(1, h &gt;&gt; l) · bpp</c> (v3).</summary>
    public ulong TextureBytes;
}

/// <summary>One <c>renderer.render(scene, camera)</c> flush (<c>RaviaThreeFrameDesc</c>, 360 B).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RaviaThreeFrameDesc
{
    /// <summary>Must be <see cref="ThreeAbi.AbiVersion"/>.</summary>
    public uint AbiVersion;

    /// <summary>Must be the size of this struct (360).</summary>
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

    /// <summary><c>*const RaviaThreeLight</c>.</summary>
    public ulong Lights;

    /// <summary>Number of light records.</summary>
    public uint LightCount;

    /// <summary><c>FOG_*</c>.</summary>
    public uint FogKind;

    /// <summary>Linear fog colour.</summary>
    public fixed float FogColor[4];

    /// <summary>Linear: near, far; exp2: density in z.</summary>
    public fixed float FogParams[4];

    /// <summary>Must be zero.</summary>
    public fixed uint Reserved2[4];

    /// <summary><c>*const RaviaThreeTexture</c> (v3).</summary>
    public ulong Textures;

    /// <summary>Number of texture records.</summary>
    public uint TextureCount;

    /// <summary>Number of material-maps records.</summary>
    public uint MaterialMapCount;

    /// <summary><c>*const RaviaThreeMaterialMaps</c> (v3).</summary>
    public ulong MaterialMaps;

    /// <summary>Pointer to the shadow records.</summary>
    public ulong Shadows;

    /// <summary>Number of shadow records.</summary>
    public uint ShadowCount;

    /// <summary>Disabled, Basic, PCF or VSM.</summary>
    public uint ShadowMode;
    /// <summary>Address of the v5 environment table.</summary>
    public ulong Environment;
    /// <summary>Number of environment records.</summary>
    public uint EnvironmentCount;
    /// <summary>Must be zero.</summary>
    public uint EnvironmentReserved;
}

/// <summary>Sizes of the flush structs reported by <c>ravia_three_abi_sizes</c> (36 B).</summary>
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

    /// <summary>Size of <see cref="RaviaThreeLight"/>.</summary>
    public uint Light;

    /// <summary>Size of <see cref="RaviaThreeTexture"/> (v3).</summary>
    public uint Texture;

    /// <summary>Size of <see cref="RaviaThreeMaterialMaps"/> (v3).</summary>
    public uint MaterialMaps;
}
