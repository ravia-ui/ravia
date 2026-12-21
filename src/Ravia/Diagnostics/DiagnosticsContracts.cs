using System.Collections;
using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Reserved component and key sentinels used by <c>Ravia.Diagnostics</c> in-engine overlays.
/// </summary>
public static class DiagnosticsOverlayIds
{
    /// <summary>
    /// Sentinel <see cref="ElementNode.ComponentId"/> (<see cref="uint.MaxValue"/>, unreachable by
    /// 16-bit <see cref="ComponentHost"/> slots) tagging transient diagnostics overlay portals so
    /// accessibility, visual linting, tree snapshots, and hit-testing skip them unconditionally.
    /// </summary>
    public const uint SentinelComponentId = uint.MaxValue;

    /// <summary>
    /// Bit flag ORed onto parent <c>callSiteId</c> entries in <see cref="RaviaComponent.TryResolveSourceLocation"/>
    /// so C#-authored child components (such as <c>Ravia.Controls</c>) resolve their <c>.ravia</c> instantiation site.
    /// </summary>
    public const uint ChildCallSiteKeyMask = 0x8000_0000u;
}

/// <summary>
/// Compile-time source location and raw markup metadata emitted by <c>Ravia.Compiler</c> under
/// <c>DEBUG || RAVIA_DIAGNOSTICS</c> (0 B GC).
/// </summary>
/// <param name="FilePath">Source <c>.ravia</c> or <c>.razor</c> file path.</param>
/// <param name="Line">1-based source line number.</param>
/// <param name="Column">1-based source column number.</param>
/// <param name="TagName">Markup tag name (e.g., <c>"Button"</c>, <c>"Select"</c>).</param>
/// <param name="RawClass">Raw <c>Class="..."</c> attribute text when present, or <c>null</c>.</param>
public readonly record struct RaviaSourceLocation(
    string FilePath,
    int Line,
    int Column,
    string TagName,
    string? RawClass);

/// <summary>
/// Classification of an inspected component member reported to <see cref="IDiagnosticsStateSink"/>.
/// </summary>
public enum DiagnosticsMemberKind : byte
{
    /// <summary>Property annotated with <see cref="ParameterAttribute"/>.</summary>
    Parameter = 0,

    /// <summary>Property annotated with <see cref="CascadingParameterAttribute"/>.</summary>
    CascadingParameter = 1,

    /// <summary>Readable instance property declared in <c>@code</c> or code-behind.</summary>
    Property = 2,

    /// <summary>Instance field declared in <c>@code</c> or code-behind.</summary>
    Field = 3,
}

/// <summary>
/// Reflection-free sink receiving strongly-typed member snapshots from generated
/// <see cref="RaviaComponent.InspectState"/> methods.
/// </summary>
public interface IDiagnosticsStateSink
{
    /// <summary>Records a boolean member value.</summary>
    void AddBool(string name, DiagnosticsMemberKind kind, string typeName, bool value);

    /// <summary>Records a 64-bit signed integer member value.</summary>
    void AddInt64(string name, DiagnosticsMemberKind kind, string typeName, long value);

    /// <summary>Records a double-precision floating-point member value.</summary>
    void AddDouble(string name, DiagnosticsMemberKind kind, string typeName, double value);

    /// <summary>Records a string member value (or masked placeholder when <paramref name="isMasked"/> is <c>true</c>).</summary>
    void AddString(string name, DiagnosticsMemberKind kind, string typeName, string? value, bool isMasked = false);

    /// <summary>Records a collection member with its current item <paramref name="count"/>.</summary>
    void AddCollection(string name, DiagnosticsMemberKind kind, string typeName, int count);

    /// <summary>Records a formatted summary display value (or <c>null</c>).</summary>
    void AddSummary(string name, DiagnosticsMemberKind kind, string typeName, string? displayValue);
}

/// <summary>
/// Compile-time overloaded helper invoked by <c>Ravia.Compiler</c> generated <c>InspectState</c> methods
/// so arbitrary <c>@code</c> and code-behind members serialize with zero reflection and zero trim warnings.
/// </summary>
public static class DiagnosticsStateWriter
{
    /// <summary>Writes a pre-masked secret placeholder without evaluating the underlying member.</summary>
    public static void WriteMasked(IDiagnosticsStateSink sink, string name, DiagnosticsMemberKind kind, string typeName)
    {
        ArgumentNullException.ThrowIfNull(sink);
        sink.AddString(name, kind, typeName, "\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022", isMasked: true);
    }

    /// <summary>Writes a <see cref="bool"/> value.</summary>
    [OverloadResolutionPriority(1)]
    public static void Write(IDiagnosticsStateSink sink, string name, DiagnosticsMemberKind kind, string typeName, bool value) =>
        sink.AddBool(name, kind, typeName, value);

    /// <summary>Writes an <see cref="sbyte"/> value.</summary>
    [OverloadResolutionPriority(1)]
    public static void Write(IDiagnosticsStateSink sink, string name, DiagnosticsMemberKind kind, string typeName, sbyte value) =>
        sink.AddInt64(name, kind, typeName, value);

    /// <summary>Writes a <see cref="byte"/> value.</summary>
    [OverloadResolutionPriority(1)]
    public static void Write(IDiagnosticsStateSink sink, string name, DiagnosticsMemberKind kind, string typeName, byte value) =>
        sink.AddInt64(name, kind, typeName, value);

    /// <summary>Writes a <see cref="short"/> value.</summary>
    [OverloadResolutionPriority(1)]
    public static void Write(IDiagnosticsStateSink sink, string name, DiagnosticsMemberKind kind, string typeName, short value) =>
        sink.AddInt64(name, kind, typeName, value);

    /// <summary>Writes a <see cref="ushort"/> value.</summary>
    [OverloadResolutionPriority(1)]
    public static void Write(IDiagnosticsStateSink sink, string name, DiagnosticsMemberKind kind, string typeName, ushort value) =>
        sink.AddInt64(name, kind, typeName, value);

    /// <summary>Writes an <see cref="int"/> value.</summary>
    [OverloadResolutionPriority(1)]
    public static void Write(IDiagnosticsStateSink sink, string name, DiagnosticsMemberKind kind, string typeName, int value) =>
        sink.AddInt64(name, kind, typeName, value);

    /// <summary>Writes a <see cref="uint"/> value.</summary>
    [OverloadResolutionPriority(1)]
    public static void Write(IDiagnosticsStateSink sink, string name, DiagnosticsMemberKind kind, string typeName, uint value) =>
        sink.AddInt64(name, kind, typeName, value);

    /// <summary>Writes a <see cref="long"/> value.</summary>
    [OverloadResolutionPriority(1)]
    public static void Write(IDiagnosticsStateSink sink, string name, DiagnosticsMemberKind kind, string typeName, long value) =>
        sink.AddInt64(name, kind, typeName, value);

    /// <summary>Writes a <see cref="ulong"/> value.</summary>
    [OverloadResolutionPriority(1)]
    public static void Write(IDiagnosticsStateSink sink, string name, DiagnosticsMemberKind kind, string typeName, ulong value)
    {
        if (value <= long.MaxValue)
        {
            sink.AddInt64(name, kind, typeName, (long)value);
        }
        else
        {
            sink.AddSummary(name, kind, typeName, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Writes a <see cref="float"/> value.</summary>
    [OverloadResolutionPriority(1)]
    public static void Write(IDiagnosticsStateSink sink, string name, DiagnosticsMemberKind kind, string typeName, float value) =>
        sink.AddDouble(name, kind, typeName, value);

    /// <summary>Writes a <see cref="double"/> value.</summary>
    [OverloadResolutionPriority(1)]
    public static void Write(IDiagnosticsStateSink sink, string name, DiagnosticsMemberKind kind, string typeName, double value) =>
        sink.AddDouble(name, kind, typeName, value);

    /// <summary>Writes a <see cref="decimal"/> value.</summary>
    [OverloadResolutionPriority(1)]
    public static void Write(IDiagnosticsStateSink sink, string name, DiagnosticsMemberKind kind, string typeName, decimal value) =>
        sink.AddDouble(name, kind, typeName, (double)value);

    /// <summary>Writes a <see cref="string"/> value.</summary>
    [OverloadResolutionPriority(1)]
    public static void Write(IDiagnosticsStateSink sink, string name, DiagnosticsMemberKind kind, string typeName, string? value) =>
        sink.AddString(name, kind, typeName, value, isMasked: false);

    /// <summary>Writes an explicit collection item count (or <c>null</c> when <paramref name="countOrNegativeIfNull"/> &lt; 0).</summary>
    public static void WriteCollectionCount(
        IDiagnosticsStateSink sink,
        string name,
        DiagnosticsMemberKind kind,
        string typeName,
        int countOrNegativeIfNull)
    {
        if (countOrNegativeIfNull < 0)
        {
            sink.AddSummary(name, kind, typeName, null);
        }
        else
        {
            sink.AddCollection(name, kind, typeName, countOrNegativeIfNull);
        }
    }

    /// <summary>Fallback generic writer formatting collections via <see cref="ICollection.Count"/> or <see cref="object.ToString"/> (AOT-safe).</summary>
    [OverloadResolutionPriority(0)]
    public static void Write<T>(IDiagnosticsStateSink sink, string name, DiagnosticsMemberKind kind, string typeName, T value)
    {
        if (value is null)
        {
            sink.AddSummary(name, kind, typeName, null);
            return;
        }

        if (value is ICollection collection)
        {
            sink.AddCollection(name, kind, typeName, collection.Count);
            return;
        }

        sink.AddSummary(name, kind, typeName, value.ToString());
    }
}

/// <summary>
/// Exact pre-overlay <see cref="FrameArena"/> state snapshot captured before appending a transient
/// post-layout diagnostics <see cref="StyleFlags.OverlayPortal"/> and restored immediately after
/// <c>RenderFrame</c> so ping-pong subtree memoization, hit-testing, accessibility, and tree projection
/// observe a 100% untouched scene graph (0 B GC).
/// </summary>
public readonly struct ArenaOverlayCheckpoint
{
    internal readonly uint NodeCount;
    internal readonly uint Utf8ByteCount;
    internal readonly uint VisualEffectCount;
    internal readonly uint RippleCount;
    internal readonly uint NodeExtCount;
    internal readonly uint RichTextSpanCount;
    internal readonly uint SelectionHighlightCount;
    internal readonly uint ImageCropCount;
    internal readonly uint GradientCount;
    internal readonly uint CanvasCommandCount;
    internal readonly uint CanvasPointCount;
    internal readonly uint NodeEffectCount;
    internal readonly uint ExtraShadowCount;
    internal readonly uint RootNodeIndex;
    internal readonly bool HasOverlays;
    internal readonly uint MutatedParentIndex;
    internal readonly uint PrevParentFirstChild;
    internal readonly uint PrevParentChildCount;
    internal readonly uint MutatedLastChildIndex;
    internal readonly uint PrevLastChildNextSibling;
    internal readonly uint MutatedLeafRootIndex;
    internal readonly uint PrevLeafRootNextSibling;
    internal readonly uint FxDescriptorCount;
    internal readonly uint InnerShadowCount;
    internal readonly uint LightSceneCount;
    internal readonly uint LightSourceCount;
    internal readonly uint LightOccluderCount;
    internal readonly uint ActiveCanvasScopeSeq;
    internal readonly uint ActiveCanvasScopeRevision;

    internal ArenaOverlayCheckpoint(
        uint nodeCount,
        uint utf8ByteCount,
        uint visualEffectCount,
        uint rippleCount,
        uint nodeExtCount,
        uint richTextSpanCount,
        uint selectionHighlightCount,
        uint imageCropCount,
        uint gradientCount,
        uint canvasCommandCount,
        uint canvasPointCount,
        uint nodeEffectCount,
        uint extraShadowCount,
        uint rootNodeIndex,
        bool hasOverlays,
        uint mutatedParentIndex,
        uint prevParentFirstChild,
        uint prevParentChildCount,
        uint mutatedLastChildIndex,
        uint prevLastChildNextSibling,
        uint mutatedLeafRootIndex,
        uint prevLeafRootNextSibling,
        uint fxDescriptorCount = 0,
        uint innerShadowCount = 0,
        uint lightSceneCount = 0,
        uint lightSourceCount = 0,
        uint lightOccluderCount = 0,
        uint activeCanvasScopeSeq = 0,
        uint activeCanvasScopeRevision = 0)
    {
        NodeCount = nodeCount;
        Utf8ByteCount = utf8ByteCount;
        VisualEffectCount = visualEffectCount;
        RippleCount = rippleCount;
        NodeExtCount = nodeExtCount;
        RichTextSpanCount = richTextSpanCount;
        SelectionHighlightCount = selectionHighlightCount;
        ImageCropCount = imageCropCount;
        GradientCount = gradientCount;
        CanvasCommandCount = canvasCommandCount;
        CanvasPointCount = canvasPointCount;
        NodeEffectCount = nodeEffectCount;
        ExtraShadowCount = extraShadowCount;
        RootNodeIndex = rootNodeIndex;
        HasOverlays = hasOverlays;
        MutatedParentIndex = mutatedParentIndex;
        PrevParentFirstChild = prevParentFirstChild;
        PrevParentChildCount = prevParentChildCount;
        MutatedLastChildIndex = mutatedLastChildIndex;
        PrevLastChildNextSibling = prevLastChildNextSibling;
        MutatedLeafRootIndex = mutatedLeafRootIndex;
        PrevLeafRootNextSibling = prevLeafRootNextSibling;
        FxDescriptorCount = fxDescriptorCount;
        InnerShadowCount = innerShadowCount;
        LightSceneCount = lightSceneCount;
        LightSourceCount = lightSourceCount;
        LightOccluderCount = lightOccluderCount;
        ActiveCanvasScopeSeq = activeCanvasScopeSeq;
        ActiveCanvasScopeRevision = activeCanvasScopeRevision;
    }
}
