using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Zero-copy FFI descriptor pointing into the active half of a <see cref="FrameArena"/>
/// (<c>280</c> bytes, align <c>8</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct FramePacket
{
    /// <summary>Pointer to the active half-arena's <see cref="ElementNode"/> array (offset <c>0</c>).</summary>
    public ElementNode* Nodes;

    /// <summary>Pointer to the active half-arena's <see cref="LayoutBox"/> writeback array (offset <c>8</c>).</summary>
    public LayoutBox* LayoutBoxesOut;

    /// <summary>Pointer to the active half-arena's contiguous UTF-8 text slab (offset <c>16</c>).</summary>
    public byte* Utf8Bytes;

    /// <summary>Pointer to the active half-arena's <see cref="VisualEffect"/> side-table (offset <c>24</c>).</summary>
    public VisualEffect* VisualEffects;

    /// <summary>Number of populated nodes (<c>&lt;= 4096</c>, offset <c>32</c>).</summary>
    public uint NodeCount;

    /// <summary>Number of populated UTF-8 bytes (<c>&lt;= 318,464</c>, offset <c>36</c>).</summary>
    public uint Utf8ByteCount;

    /// <summary>Number of populated <see cref="VisualEffect"/> side-table entries (<c>&lt;= 4095</c>, offset <c>40</c>).</summary>
    public uint VisualEffectCount;

    /// <summary>Index of the root node (or <see cref="ElementNode.NoneIndex"/> when empty, offset <c>44</c>).</summary>
    public uint RootNodeIndex;

    /// <summary>Viewport logical width in points (offset <c>48</c>).</summary>
    public float LogicalWidth;

    /// <summary>Viewport logical height in points (offset <c>52</c>).</summary>
    public float LogicalHeight;

    /// <summary>Per-window DPI scale factor (e.g., <c>1.0</c>, <c>1.25</c>, <c>2.0</c>, offset <c>56</c>).</summary>
    public float DpiScale;

    /// <summary>Per-frame accessibility and rendering flags (<see cref="FramePacketFlags"/>, offset <c>60</c>).</summary>
    public FramePacketFlags FrameFlags;

    /// <summary>Pointer to the active half-arena's <see cref="RippleEffect"/> side-table (offset <c>64</c>).</summary>
    public RippleEffect* Ripples;

    /// <summary>Number of populated <see cref="RippleEffect"/> side-table entries (<c>&lt;= 64</c>, offset <c>72</c>).</summary>
    public uint RippleCount;

    /// <summary>Reserved alignment padding (offset <c>76</c>).</summary>
    public uint Reserved2;

    /// <summary>Pointer to 1-based <c>ushort[NodeCount]</c> <see cref="NodeExt"/> lookup indices (<c>0</c> = none, offset <c>80</c>).</summary>
    public ushort* NodeExtIndices;

    /// <summary>Pointer to the active half-arena's <see cref="NodeExt"/> side-table (offset <c>88</c>).</summary>
    public NodeExt* NodeExts;

    /// <summary>Pointer to the active half-arena's <see cref="RichTextSpan"/> side-table (offset <c>96</c>).</summary>
    public RichTextSpan* RichTextSpans;

    /// <summary>Pointer to the active half-arena's <see cref="SelectionHighlight"/> side-table (offset <c>104</c>).</summary>
    public SelectionHighlight* SelectionHighlights;

    /// <summary>Number of populated <see cref="NodeExt"/> side-table entries (<c>&lt;= 2048</c>, offset <c>112</c>).</summary>
    public uint NodeExtCount;

    /// <summary>Number of populated <see cref="RichTextSpan"/> side-table entries (<c>&lt;= 2048</c>, offset <c>116</c>).</summary>
    public uint RichTextSpanCount;

    /// <summary>Number of populated <see cref="SelectionHighlight"/> side-table entries (<c>&lt;= 64</c>, offset <c>120</c>).</summary>
    public uint SelectionHighlightCount;

    /// <summary>OS accessibility text scale multiplier (<c>0</c> treated as <c>1.0</c>, clamped <c>[0.5, 4.0]</c>, offset <c>124</c>).</summary>
    public float OsTextScale;

    /// <summary>Pointer to the active half-arena's <see cref="ImageCrop"/> side-table (offset <c>128</c>).</summary>
    public ImageCrop* ImageCrops;

    /// <summary>Pointer to the active half-arena's <see cref="GradientSpec"/> side-table (offset <c>136</c>).</summary>
    public GradientSpec* Gradients;

    /// <summary>Number of populated <see cref="ImageCrop"/> side-table entries (<c>&lt;= 512</c>, offset <c>144</c>).</summary>
    public uint ImageCropCount;

    /// <summary>Number of populated <see cref="GradientSpec"/> side-table entries (<c>&lt;= 512</c>, offset <c>148</c>).</summary>
    public uint GradientCount;

    /// <summary>Pointer to the active half-arena's <see cref="CanvasCommand"/> side-table (offset <c>152</c>).</summary>
    public CanvasCommand* CanvasCommands;

    /// <summary>Pointer to the active half-arena's <see cref="CanvasPoint"/> side-table (offset <c>160</c>).</summary>
    public CanvasPoint* CanvasPoints;

    /// <summary>Number of populated <see cref="CanvasCommand"/> side-table entries (<c>&lt;= 2048</c>, offset <c>168</c>).</summary>
    public uint CanvasCommandCount;

    /// <summary>Number of populated <see cref="CanvasPoint"/> side-table entries (<c>&lt;= 8192</c>, offset <c>172</c>).</summary>
    public uint CanvasPointCount;

    /// <summary>Pointer to 1-based <c>ushort[NodeCount]</c> <see cref="NodeEffectExt"/> lookup indices (<c>0</c> = none, offset <c>176</c>).</summary>
    public ushort* NodeEffectIndices;

    /// <summary>Pointer to the active half-arena's <see cref="NodeEffectExt"/> side-table (offset <c>184</c>).</summary>
    public NodeEffectExt* NodeEffects;

    /// <summary>Pointer to the active half-arena's <see cref="ExtraShadow"/> side-table (offset <c>192</c>).</summary>
    public ExtraShadow* ExtraShadows;

    /// <summary>Number of populated <see cref="NodeEffectExt"/> side-table entries (<c>&lt;= 512</c>, offset <c>200</c>).</summary>
    public uint NodeEffectCount;

    /// <summary>Number of populated <see cref="ExtraShadow"/> side-table entries (<c>&lt;= 512</c>, offset <c>204</c>).</summary>
    public uint ExtraShadowCount;

    /// <summary>Optional pointer to the active half-arena's flat <see cref="NodeLayoutExt"/> slab (<c>NodeCount</c> entries, offset <c>208</c>).</summary>
    public NodeLayoutExt* NodeLayoutExts;

    /// <summary>Pointer to the active half-arena's <see cref="GpuFxDescriptor"/> side-table (offset <c>216</c>).</summary>
    public GpuFxDescriptor* FxDescriptors;

    /// <summary>Pointer to the active half-arena's <see cref="InnerShadow"/> side-table (offset <c>224</c>).</summary>
    public InnerShadow* InnerShadows;

    /// <summary>Pointer to the active half-arena's <see cref="LightSceneDesc"/> side-table (offset <c>232</c>).</summary>
    public LightSceneDesc* LightScenes;

    /// <summary>Pointer to the active half-arena's <see cref="LightSource"/> side-table (offset <c>240</c>).</summary>
    public LightSource* LightSources;

    /// <summary>Pointer to the active half-arena's <see cref="LightOccluder"/> side-table (offset <c>248</c>).</summary>
    public LightOccluder* LightOccluders;

    /// <summary>Number of populated <see cref="GpuFxDescriptor"/> entries (<c>&lt;= 256</c>, offset <c>256</c>).</summary>
    public uint FxDescriptorCount;

    /// <summary>Number of populated <see cref="InnerShadow"/> entries (<c>&lt;= 256</c>, offset <c>260</c>).</summary>
    public uint InnerShadowCount;

    /// <summary>Number of populated <see cref="LightSceneDesc"/> entries (<c>&lt;= 16</c>, offset <c>264</c>).</summary>
    public uint LightSceneCount;

    /// <summary>Number of populated <see cref="LightSource"/> entries (<c>&lt;= 64</c>, offset <c>268</c>).</summary>
    public uint LightSourceCount;

    /// <summary>Number of populated <see cref="LightOccluder"/> entries (<c>&lt;= 256</c>, offset <c>272</c>).</summary>
    public uint LightOccluderCount;

    /// <summary>Active <see cref="RenderCapabilities"/> bitmask (effective when <see cref="FramePacketFlags.CapabilityMaskValid"/> is set, offset <c>276</c>).</summary>
    public RenderCapabilities CapabilityMask;
}
