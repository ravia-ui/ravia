using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Startup-allocated 4.00 MB unmanaged ping-pong arena (<c>2 × 2,097,152</c> bytes, 64-byte aligned)
/// shared zero-copy with <c>ravia_native</c>.
/// </summary>
/// <remarks>
/// Allocate one instance per window/renderer at startup and reuse across all frames for 0 bytes of
/// managed GC heap allocation per frame. Not thread-safe; call only on the owning UI/render thread.
/// </remarks>
public sealed unsafe partial class FrameArena : IDisposable
{
    /// <summary>Total unmanaged allocation size in bytes (4.00 MiB).</summary>
    public const int TotalBytes = 4 * 1024 * 1024;

    /// <summary>Size of each ping-pong half-arena in bytes (2.00 MiB).</summary>
    public const int HalfArenaBytes = 2 * 1024 * 1024;

    /// <summary>Memory alignment in bytes.</summary>
    public const int AlignmentBytes = 64;

    /// <summary>Maximum number of <see cref="ElementNode"/> entries per half-arena.</summary>
    public const int MaxNodes = 4096;

    /// <summary>Byte offset of <see cref="ElementNode"/> storage within a half-arena.</summary>
    public const int NodesSectionOffset = 0;

    /// <summary>Byte offset of <see cref="LayoutBox"/> writeback storage within a half-arena.</summary>
    public const int LayoutBoxesSectionOffset = MaxNodes * 256;

    /// <summary>Maximum number of <see cref="VisualEffect"/> side-table entries per half-arena (1-based 12-bit index <c>1..4095</c>).</summary>
    public const int MaxVisualEffects = 4095;

    /// <summary>Byte offset of <see cref="VisualEffect"/> side-table storage within a half-arena (<c>1,146,880</c>, 64-byte aligned).</summary>
    public const int VisualEffectsSectionOffset = LayoutBoxesSectionOffset + (MaxNodes * 24);

    /// <summary>Reserved byte span of the <see cref="VisualEffect"/> side-table section (<c>4096 × 32 B = 131,072 B</c>, 64-byte aligned).</summary>
    public const int VisualEffectsSectionBytes = 4096 * 32;

    /// <summary>Maximum number of <see cref="RippleEffect"/> side-table entries per half-arena (<c>64</c>).</summary>
    public const int MaxRipples = 64;

    /// <summary>Byte offset of <see cref="RippleEffect"/> side-table storage within a half-arena (<c>1,277,952</c>, 64-byte aligned).</summary>
    public const int RipplesSectionOffset = VisualEffectsSectionOffset + VisualEffectsSectionBytes;

    /// <summary>Reserved byte span of the <see cref="RippleEffect"/> side-table section (<c>64 × 32 B = 2,048 B</c>, 64-byte aligned).</summary>
    public const int RipplesSectionBytes = MaxRipples * 32;

    /// <summary>Byte offset of UTF-8 text slab storage within a half-arena (<c>1,778,688</c>, 64-byte aligned).</summary>
    public const int Utf8SectionOffset = LightOccludersSectionOffset + LightOccludersSectionBytes;

    /// <summary>Total byte capacity of the contiguous UTF-8 text slab per half-arena (<c>318,464</c> bytes).</summary>
    public const int Utf8CapacityBytes = HalfArenaBytes - Utf8SectionOffset;

    private byte* _basePtr;
    private int _activeHalf;
    private int _previousHalf;
    private uint _nodeCount;
    private uint _utf8ByteCount;
    private uint _visualEffectCount;
    private uint _rippleCount;
    private uint _rootNodeIndex = ElementNode.NoneIndex;
    private bool _hasOverlays;
    private uint _previousNodeCount;
    private uint _previousUtf8ByteCount;
    private uint _previousVisualEffectCount;
    private uint _previousRootNodeIndex = ElementNode.NoneIndex;
    private uint _previousGeneration;
    private float _logicalWidth;
    private float _logicalHeight;
    private float _dpiScale = 1f;
    private SafeAreaInsets _safeArea;
    private uint _safeAreaEpoch = 1;
    private uint _viewportEpoch = 1;
    private uint _breakpointMask;
    private uint _breakpointEpoch = 1;
    private InputModality _inputModality;
    private ViewportInfo _viewportInfo;
    private ThemePalette _activePalette = ThemePalettes.Dark;
    private const int PreserveFocusBitsetWords = (MaxNodes + 63) / 64;
    private readonly ulong[] _preserveFocusBits0;
    private readonly ulong[] _preserveFocusBits1;
    private uint _generation;
    private bool _disposed;

    /// <summary>Allocates the 4.00 MB 64-byte-aligned ping-pong arena (pages fault lazily on demand).</summary>
    public FrameArena()
    {
        _basePtr = (byte*)NativeMemory.AlignedAlloc((nuint)TotalBytes, (nuint)AlignmentBytes);
        _preserveFocusBits0 = new ulong[PreserveFocusBitsetWords];
        _preserveFocusBits1 = new ulong[PreserveFocusBitsetWords];
        _activeHalf = 1; // First BeginFrame flips to half 0.
        _previousHalf = 0;
    }

    /// <summary>Zero-based index (<c>0</c> or <c>1</c>) of the active half-arena.</summary>
    public int ActiveHalfIndex => _activeHalf;

    /// <summary>Monotonic non-zero generation counter of the active frame (<c>0</c> before the first frame).</summary>
    public uint ActiveGeneration => _generation;

    /// <summary>Monotonic generation counter of the previous half-arena (<c>0</c> if no prior frame exists).</summary>
    public uint PreviousGeneration => _previousGeneration;

    /// <summary>Number of nodes recorded in the active frame.</summary>
    public uint NodeCount => _nodeCount;

    /// <summary>Number of UTF-8 bytes recorded in the active frame.</summary>
    public uint Utf8ByteCount => _utf8ByteCount;

    /// <summary>Number of <see cref="VisualEffect"/> side-table entries recorded in the active frame.</summary>
    public uint VisualEffectCount => _visualEffectCount;

    /// <summary>Number of <see cref="RippleEffect"/> side-table entries recorded in the active frame.</summary>
    public uint RippleCount => _rippleCount;

    /// <summary>Number of <see cref="VisualEffect"/> side-table entries preserved in the previous half-arena.</summary>
    public uint PreviousVisualEffectCount => _previousVisualEffectCount;

    /// <summary>Active <see cref="ThemePalette"/> used to resolve semantic color transitions in C# (defaults to <see cref="ThemePalettes.Dark"/>).</summary>
    public ref readonly ThemePalette ActivePalette => ref _activePalette;

    /// <summary>Updates the active <see cref="ThemePalette"/> used to resolve semantic color transitions (0 B GC).</summary>
    public void SetActivePalette(in ThemePalette palette) => _activePalette = palette;

    /// <summary>Root node index of the active frame, or <see cref="ElementNode.NoneIndex"/> if empty.</summary>
    public uint RootNodeIndex => _rootNodeIndex;

    /// <summary>True when at least one <see cref="StyleFlags.OverlayPortal"/> node exists in the active frame.</summary>
    public bool HasOverlays => _hasOverlays;

    /// <summary>Number of nodes preserved in the previous half-arena for subtree memoization.</summary>
    public uint PreviousNodeCount => _previousNodeCount;

    /// <summary>Number of UTF-8 bytes preserved in the previous half-arena for subtree memoization.</summary>
    public uint PreviousUtf8ByteCount => _previousUtf8ByteCount;

    /// <summary>Root node index preserved in the previous half-arena, or <see cref="ElementNode.NoneIndex"/> if empty.</summary>
    public uint PreviousRootNodeIndex => _previousRootNodeIndex;

    /// <summary>True after <see cref="Dispose"/> has released this arena's unmanaged slab.</summary>
    internal bool IsDisposed => _disposed;

    /// <summary>Logical viewport width of the active frame in points.</summary>
    public float LogicalWidth => _logicalWidth;

    /// <summary>Logical viewport height of the active frame in points.</summary>
    public float LogicalHeight => _logicalHeight;

    /// <summary>Per-window DPI scale factor of the active frame.</summary>
    public float DpiScale => _dpiScale;

    /// <summary>Current logical safe-area and software keyboard insets of the active frame.</summary>
    public ref readonly SafeAreaInsets SafeAreaInsets => ref _safeArea;

    /// <summary>Monotonic non-zero epoch incremented whenever <see cref="SafeAreaInsets"/> changes between frames.</summary>
    public uint SafeAreaEpoch => _safeAreaEpoch;

    /// <summary>Monotonic non-zero epoch incremented whenever logical viewport dimensions change between frames.</summary>
    public uint ViewportEpoch => _viewportEpoch;

    /// <summary>Active Tailwind responsive breakpoint bitflags for the current frame.</summary>
    public ResponsiveBreakpoints ActiveBreakpoints => _viewportInfo.Breakpoints;

    /// <summary>Monotonic non-zero epoch incremented strictly when the viewport crosses one of the 6 responsive thresholds (<c>600, 640, 768, 840, 1024, 1280</c>) or flips orientation.</summary>
    public uint BreakpointEpoch => _breakpointEpoch;

    /// <summary>Most recently active input modality for this window.</summary>
    public InputModality InputModality => _inputModality;

    /// <summary>Zero-GC adaptive <see cref="Ravia.ViewportInfo"/> snapshot for the active frame.</summary>
    public ref readonly ViewportInfo ViewportInfo => ref _viewportInfo;

    /// <summary>Active half-arena <see cref="ElementNode"/> span.</summary>
    public ReadOnlySpan<ElementNode> ActiveNodes
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<ElementNode>(GetActiveNodesPointer(), (int)_nodeCount);
        }
    }

    /// <summary>Previous half-arena <see cref="ElementNode"/> span retained for subtree memoization.</summary>
    public ReadOnlySpan<ElementNode> PreviousNodes
    {
        get
        {
            ThrowIfDisposed();
            return _previousGeneration == 0
                ? ReadOnlySpan<ElementNode>.Empty
                : new ReadOnlySpan<ElementNode>(GetPreviousNodesPointer(), (int)_previousNodeCount);
        }
    }

    /// <summary>Active half-arena <see cref="LayoutBox"/> writeback span populated by <c>ravia_native</c>.</summary>
    public ReadOnlySpan<LayoutBox> ActiveLayoutBoxes
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<LayoutBox>(GetActiveLayoutBoxesPointer(), (int)_nodeCount);
        }
    }

    /// <summary>
    /// Reads a laid-out <see cref="LayoutBox"/> from the previous half-arena by <paramref name="nodeIndex"/>
    /// (zero GC; useful for custom interactive controls such as scrubbers or sliders).
    /// </summary>
    public bool TryGetPreviousLayoutBox(uint nodeIndex, out LayoutBox box)
    {
        ThrowIfDisposed();
        if (_previousGeneration == 0 || nodeIndex >= _previousNodeCount)
        {
            box = default;
            return false;
        }

        box = *((LayoutBox*)(_basePtr + (_previousHalf * HalfArenaBytes) + LayoutBoxesSectionOffset) + nodeIndex);
        return true;
    }

    /// <summary>Active half-arena UTF-8 text slab slice.</summary>
    public ReadOnlySpan<byte> ActiveUtf8Bytes
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<byte>(GetActiveUtf8Pointer(), (int)_utf8ByteCount);
        }
    }

    /// <summary>Active half-arena <see cref="VisualEffect"/> side-table slice (0-indexed; <see cref="Style.VisualEffectIndex"/> is 1-based).</summary>
    public ReadOnlySpan<VisualEffect> ActiveVisualEffects
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<VisualEffect>(GetActiveVisualEffectsPointer(), (int)_visualEffectCount);
        }
    }

    /// <summary>Active half-arena <see cref="RippleEffect"/> side-table slice.</summary>
    public ReadOnlySpan<RippleEffect> ActiveRipples
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<RippleEffect>(GetActiveRipplesPointer(), (int)_rippleCount);
        }
    }

    /// <summary>Previous half-arena <see cref="VisualEffect"/> side-table slice preserved for memoization.</summary>
    public ReadOnlySpan<VisualEffect> PreviousVisualEffects
    {
        get
        {
            ThrowIfDisposed();
            return _previousGeneration == 0
                ? ReadOnlySpan<VisualEffect>.Empty
                : new ReadOnlySpan<VisualEffect>(GetPreviousVisualEffectsPointer(), (int)_previousVisualEffectCount);
        }
    }

    /// <summary>
    /// Patches the packed <see cref="GpuViewportHandle"/> on an existing <see cref="ElementKind.GpuViewport"/>
    /// node in the active half-arena (zero GC; ensures memoized subtrees and Android resume carry live handles).
    /// </summary>
    internal void SetViewportHandle(uint nodeIndex, GpuViewportHandle handle)
    {
        ThrowIfDisposed();
        if (nodeIndex >= _nodeCount)
        {
            return;
        }

        ElementNode* node = GetActiveNodesPointer() + nodeIndex;
        if (node->Kind == ElementKind.GpuViewport)
        {
            node->ViewportHandle = handle;
        }
    }

    /// <summary>
    /// Patches the packed <see cref="VideoHandle"/> on an existing <see cref="ElementKind.Video"/>
    /// node in the active half-arena (zero GC; ensures memoized subtrees and Android resume carry live handles).
    /// </summary>
    internal void SetVideoHandle(uint nodeIndex, VideoHandle handle)
    {
        ThrowIfDisposed();
        if (nodeIndex >= _nodeCount)
        {
            return;
        }

        ElementNode* node = GetActiveNodesPointer() + nodeIndex;
        if (node->Kind == ElementKind.Video)
        {
            node->VideoHandle = handle;
        }
    }

    /// <summary>
    /// Flips to the opposite 2 MB half-arena and resets counters in O(1), returning a stack-only
    /// <see cref="FrameBuilder"/> for the new frame.
    /// </summary>
    /// <param name="logicalWidth">Viewport width in logical points.</param>
    /// <param name="logicalHeight">Viewport height in logical points.</param>
    /// <param name="dpiScale">Per-window DPI scale factor.</param>
    /// <returns>A zero-allocation <see cref="FrameBuilder"/> writing into the active half-arena.</returns>
    public FrameBuilder BeginFrame(float logicalWidth, float logicalHeight, float dpiScale)
    {
        InteractionSnapshot empty = default;
        SafeAreaInsets zero = SafeAreaInsets.Zero;
        return BeginFrame(logicalWidth, logicalHeight, dpiScale, in empty, null, in zero);
    }

    /// <summary>
    /// Flips to the opposite 2 MB half-arena and resets counters in O(1), recording <paramref name="safeArea"/>
    /// insets for the active frame with 0 B GC allocation.
    /// </summary>
    public FrameBuilder BeginFrame(
        float logicalWidth,
        float logicalHeight,
        float dpiScale,
        scoped in SafeAreaInsets safeArea,
        InputModality inputModality = InputModality.Pointer)
    {
        InteractionSnapshot empty = default;
        return BeginFrame(logicalWidth, logicalHeight, dpiScale, in empty, null, in safeArea, inputModality);
    }

    /// <summary>
    /// Flips to the opposite 2 MB half-arena and resets counters in O(1), returning a stack-only
    /// <see cref="FrameBuilder"/> bound to <paramref name="interaction"/> and <paramref name="componentHost"/>.
    /// </summary>
    /// <param name="logicalWidth">Viewport width in logical points.</param>
    /// <param name="logicalHeight">Viewport height in logical points.</param>
    /// <param name="dpiScale">Per-window DPI scale factor.</param>
    /// <param name="interaction">Immutable per-frame hover/press/focus state snapshot.</param>
    /// <param name="componentHost">Optional component host for zero-GC child reconciliation.</param>
    /// <param name="inputModality">Active window input modality.</param>
    /// <returns>A zero-allocation <see cref="FrameBuilder"/> writing into the active half-arena.</returns>
    public FrameBuilder BeginFrame(
        float logicalWidth,
        float logicalHeight,
        float dpiScale,
        scoped in InteractionSnapshot interaction,
        IComponentHost? componentHost = null,
        InputModality inputModality = InputModality.Pointer)
    {
        SafeAreaInsets zero = SafeAreaInsets.Zero;
        return BeginFrame(logicalWidth, logicalHeight, dpiScale, in interaction, componentHost, in zero, inputModality);
    }

    /// <summary>
    /// Flips to the opposite 2 MB half-arena and resets counters in O(1), returning a stack-only
    /// <see cref="FrameBuilder"/> bound to <paramref name="interaction"/>, <paramref name="componentHost"/>,
    /// and <paramref name="safeArea"/> insets.
    /// </summary>
    public FrameBuilder BeginFrame(
        float logicalWidth,
        float logicalHeight,
        float dpiScale,
        scoped in InteractionSnapshot interaction,
        IComponentHost? componentHost,
        scoped in SafeAreaInsets safeArea,
        InputModality inputModality = InputModality.Pointer)
    {
        ThrowIfDisposed();
        if (logicalWidth < 0f || !float.IsFinite(logicalWidth))
        {
            throw new ArgumentOutOfRangeException(nameof(logicalWidth));
        }

        if (logicalHeight < 0f || !float.IsFinite(logicalHeight))
        {
            throw new ArgumentOutOfRangeException(nameof(logicalHeight));
        }

        if (dpiScale <= 0f || !float.IsFinite(dpiScale))
        {
            throw new ArgumentOutOfRangeException(nameof(dpiScale));
        }

        SafeAreaInsets sanitized = SafeAreaInsets.Sanitize(
            safeArea.Top,
            safeArea.Right,
            safeArea.Bottom,
            safeArea.Left,
            safeArea.KeyboardBottom);
        if (_generation != 0 && !sanitized.ApproximatelyEquals(in _safeArea))
        {
            unchecked
            {
                _safeAreaEpoch++;
                if (_safeAreaEpoch == 0)
                {
                    _safeAreaEpoch = 1;
                }
            }
        }

        if (_generation != 0 &&
            (MathF.Abs(logicalWidth - _logicalWidth) > 0.01f ||
             MathF.Abs(logicalHeight - _logicalHeight) > 0.01f))
        {
            unchecked
            {
                _viewportEpoch++;
                if (_viewportEpoch == 0)
                {
                    _viewportEpoch = 1;
                }
            }
        }

        uint nextBreakpointMask = ViewportInfo.ComputeBreakpointEpochMask(logicalWidth, logicalHeight);
        if (_generation != 0 && nextBreakpointMask != _breakpointMask)
        {
            unchecked
            {
                _breakpointEpoch++;
                if (_breakpointEpoch == 0)
                {
                    _breakpointEpoch = 1;
                }
            }
        }

        _breakpointMask = nextBreakpointMask;
        _inputModality = inputModality;
        _safeArea = sanitized;
        _viewportInfo = ViewportInfo.Create(
            logicalWidth,
            logicalHeight,
            dpiScale,
            in sanitized,
            inputModality,
            _hasDisplayFeature,
            _displayFeature);

        if (_generation != 0)
        {
            _previousHalf = _activeHalf;
            _previousNodeCount = _nodeCount;
            _previousUtf8ByteCount = _utf8ByteCount;
            _previousVisualEffectCount = _visualEffectCount;
            _previousNodeExtCount = _nodeExtCount;
            _previousRichTextSpanCount = _richTextSpanCount;
            _previousComponentSelectionHighlightCount = _componentSelectionHighlightCount;
            _previousImageCropCount = _imageCropCount;
            _previousGradientCount = _gradientCount;
            _previousCanvasCommandCount = _canvasCommandCount;
            _previousCanvasPointCount = _canvasPointCount;
            _previousNodeEffectCount = _nodeEffectCount;
            _previousExtraShadowCount = _extraShadowCount;
            _previousFxDescriptorCount = _fxDescriptorCount;
            _previousInnerShadowCount = _innerShadowCount;
            _previousLightSceneCount = _lightSceneCount;
            _previousLightSourceCount = _lightSourceCount;
            _previousLightOccluderCount = _lightOccluderCount;
            _previousRootNodeIndex = _rootNodeIndex;
            _previousGeneration = _generation;
        }

        _activeHalf ^= 1;
        SwapAndResetEffectRingBits();
        BeginFrameDirection(componentHost?.ResolveEffectiveRootRtl(_defaultRtl) ?? _defaultRtl);
        _nodeCount = 0;
        Array.Clear(GetActivePreserveFocusBits());
        _utf8ByteCount = 0;
        _visualEffectCount = 0;
        _rippleCount = 0;
        _nodeExtCount = 0;
        _richTextSpanCount = 0;
        _selectionHighlightCount = 0;
        _componentSelectionHighlightCount = 0;
        _imageCropCount = 0;
        _gradientCount = 0;
        _canvasCommandCount = 0;
        _canvasPointCount = 0;
        ResetCanvasScopeTokens();
        ResetStyleScopeStack();
        _nodeEffectCount = 0;
        _extraShadowCount = 0;
        _fxDescriptorCount = 0;
        _innerShadowCount = 0;
        _lightSceneCount = 0;
        _lightSourceCount = 0;
        _lightOccluderCount = 0;
        _rootNodeIndex = ElementNode.NoneIndex;
        _hasOverlays = false;
        _logicalWidth = logicalWidth;
        _logicalHeight = logicalHeight;
        _dpiScale = dpiScale;
        unchecked
        {
            _generation++;
            if (_generation == 0)
            {
                _generation = 1;
            }
        }

        return new FrameBuilder(this, _generation, in interaction, componentHost);
    }

    /// <summary>Builds a zero-copy <see cref="FramePacket"/> descriptor for the active half-arena.</summary>
    public FramePacket BuildPacket()
    {
        ThrowIfDisposed();
        return new FramePacket
        {
            Nodes = GetActiveNodesPointer(),
            LayoutBoxesOut = GetActiveLayoutBoxesPointer(),
            Utf8Bytes = GetActiveUtf8Pointer(),
            VisualEffects = GetActiveVisualEffectsPointer(),
            NodeCount = _nodeCount,
            Utf8ByteCount = _utf8ByteCount,
            VisualEffectCount = _visualEffectCount,
            RootNodeIndex = _rootNodeIndex,
            LogicalWidth = _logicalWidth,
            LogicalHeight = _logicalHeight,
            DpiScale = _dpiScale,
            FrameFlags = _accessibilityPreferences.ToFramePacketFlags()
                | (_effectiveFrameRtl ? FramePacketFlags.DefaultRtl : FramePacketFlags.None)
                | FramePacketFlags.CapabilityMaskValid,
            Ripples = GetActiveRipplesPointer(),
            RippleCount = _rippleCount,
            Reserved2 = 0,
            NodeExtIndices = GetActiveNodeExtIndicesPointer(),
            NodeExts = GetActiveNodeExtsPointer(),
            RichTextSpans = GetActiveRichTextSpansPointer(),
            SelectionHighlights = GetActiveSelectionHighlightsPointer(),
            NodeExtCount = _nodeExtCount,
            RichTextSpanCount = _richTextSpanCount,
            SelectionHighlightCount = _selectionHighlightCount,
            OsTextScale = _osTextScale,
            ImageCrops = GetActiveImageCropsPointer(),
            Gradients = GetActiveGradientsPointer(),
            ImageCropCount = _imageCropCount,
            GradientCount = _gradientCount,
            CanvasCommands = GetActiveCanvasCommandsPointer(),
            CanvasPoints = GetActiveCanvasPointsPointer(),
            CanvasCommandCount = _canvasCommandCount,
            CanvasPointCount = _canvasPointCount,
            NodeEffectIndices = GetActiveNodeEffectIndicesPointer(),
            NodeEffects = GetActiveNodeEffectsPointer(),
            ExtraShadows = GetActiveExtraShadowsPointer(),
            NodeEffectCount = _nodeEffectCount,
            ExtraShadowCount = _extraShadowCount,
            NodeLayoutExts = GetActiveNodeLayoutExtsPointer(),
            FxDescriptors = GetActiveFxDescriptorsPointer(),
            InnerShadows = GetActiveInnerShadowsPointer(),
            LightScenes = GetActiveLightScenesPointer(),
            LightSources = GetActiveLightSourcesPointer(),
            LightOccluders = GetActiveLightOccludersPointer(),
            FxDescriptorCount = _fxDescriptorCount,
            InnerShadowCount = _innerShadowCount,
            LightSceneCount = _lightSceneCount,
            LightSourceCount = _lightSourceCount,
            LightOccluderCount = _lightOccluderCount,
            CapabilityMask = _activeCapabilities,
        };
    }

    /// <summary>Gets the UTF-8 byte slice referenced by <paramref name="node"/>.</summary>
    public ReadOnlySpan<byte> GetNodeUtf8Text(in ElementNode node)
    {
        ThrowIfDisposed();
        if (node.TextUtf8Length == 0 ||
            (ulong)node.TextUtf8Offset + node.TextUtf8Length > _utf8ByteCount)
        {
            return ReadOnlySpan<byte>.Empty;
        }

        return new ReadOnlySpan<byte>(GetActiveUtf8Pointer() + node.TextUtf8Offset, (int)node.TextUtf8Length);
    }

    /// <summary>Gets a pointer to the active half-arena base.</summary>
    internal byte* GetActiveHalfBase() => _basePtr + (_activeHalf * HalfArenaBytes);

    /// <summary>Gets a pointer to the previous half-arena base.</summary>
    internal byte* GetPreviousHalfBase() => _basePtr + (_previousHalf * HalfArenaBytes);

    /// <summary>Gets a pointer to the active half-arena's <see cref="ElementNode"/> array.</summary>
    internal ElementNode* GetActiveNodesPointer() => (ElementNode*)(GetActiveHalfBase() + NodesSectionOffset);

    /// <summary>Gets a pointer to the previous half-arena's <see cref="ElementNode"/> array.</summary>
    internal ElementNode* GetPreviousNodesPointer() => (ElementNode*)(GetPreviousHalfBase() + NodesSectionOffset);

    /// <summary>Gets a pointer to the active half-arena's <see cref="LayoutBox"/> array.</summary>
    internal LayoutBox* GetActiveLayoutBoxesPointer() => (LayoutBox*)(GetActiveHalfBase() + LayoutBoxesSectionOffset);

    /// <summary>Gets a pointer to the active half-arena's <see cref="VisualEffect"/> side-table.</summary>
    internal VisualEffect* GetActiveVisualEffectsPointer() => (VisualEffect*)(GetActiveHalfBase() + VisualEffectsSectionOffset);

    /// <summary>Gets a pointer to the previous half-arena's <see cref="VisualEffect"/> side-table.</summary>
    internal VisualEffect* GetPreviousVisualEffectsPointer() => (VisualEffect*)(GetPreviousHalfBase() + VisualEffectsSectionOffset);

    /// <summary>Gets a pointer to the active half-arena's <see cref="RippleEffect"/> side-table.</summary>
    internal RippleEffect* GetActiveRipplesPointer() => (RippleEffect*)(GetActiveHalfBase() + RipplesSectionOffset);

    /// <summary>Gets a pointer to the active half-arena's UTF-8 text slab.</summary>
    internal byte* GetActiveUtf8Pointer() => GetActiveHalfBase() + Utf8SectionOffset;

    /// <summary>Gets a pointer to the previous half-arena's UTF-8 text slab.</summary>
    internal byte* GetPreviousUtf8Pointer() => GetPreviousHalfBase() + Utf8SectionOffset;

    /// <summary>Synchronizes the active half-arena's <see cref="VisualEffect"/> count.</summary>
    internal void SyncVisualEffectCount(uint visualEffectCount) => _visualEffectCount = visualEffectCount;

    /// <summary>Synchronizes the active half-arena's <see cref="RippleEffect"/> count.</summary>
    internal void SyncRippleCount(uint rippleCount) => _rippleCount = rippleCount;

    private ulong[] GetActivePreserveFocusBits() => _activeHalf == 0 ? _preserveFocusBits0 : _preserveFocusBits1;

    private ulong[] GetPreviousPreserveFocusBits() => _previousHalf == 0 ? _preserveFocusBits0 : _preserveFocusBits1;

    /// <summary>
    /// Marks <paramref name="nodeIndex"/> in the active frame so clicking it without
    /// <see cref="InteractionFlags.Focusable"/> preserves existing keyboard focus instead of blurring it
    /// (O(1), 0 B GC on first and all subsequent uses, C#-only per-frame metadata with zero C-ABI impact).
    /// </summary>
    internal void MarkPreserveFocus(uint nodeIndex)
    {
        ThrowIfDisposed();
        if (nodeIndex == ElementNode.NoneIndex || nodeIndex >= MaxNodes)
        {
            return;
        }

        GetActivePreserveFocusBits()[nodeIndex >> 6] |= 1UL << (int)(nodeIndex & 63u);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="nodeIndex"/> was explicitly opted into
    /// preserving existing focus in the active frame via <see cref="MarkPreserveFocus"/> (O(1), 0 B GC).
    /// </summary>
    internal bool IsPreserveFocus(uint nodeIndex)
    {
        if (_disposed || nodeIndex >= _nodeCount || nodeIndex >= MaxNodes)
        {
            return false;
        }

        return (GetActivePreserveFocusBits()[nodeIndex >> 6] & (1UL << (int)(nodeIndex & 63u))) != 0UL;
    }

    /// <summary>
    /// Copies preserve-focus metadata bits from the previous half-arena slice
    /// <c>[prevNodeStart, prevNodeStart + count)</c> into the active half-arena slice
    /// <c>[dstNodeStart, dstNodeStart + count)</c> during subtree memoization (0 B GC).
    /// </summary>
    internal void CopyPreserveFocusBitsFromPreviousHalf(uint prevNodeStart, uint dstNodeStart, uint count)
    {
        if (_disposed || _previousGeneration == 0 || count == 0)
        {
            return;
        }

        ulong[] prevBits = GetPreviousPreserveFocusBits();
        ulong[] activeBits = GetActivePreserveFocusBits();
        uint prevLimit = Math.Min(_previousNodeCount, (uint)MaxNodes);
        for (uint i = 0; i < count; i++)
        {
            uint srcIdx = prevNodeStart + i;
            uint dstIdx = dstNodeStart + i;
            if (srcIdx >= prevLimit || dstIdx >= MaxNodes)
            {
                break;
            }

            ulong dstBit = 1UL << (int)(dstIdx & 63u);
            if ((prevBits[srcIdx >> 6] & (1UL << (int)(srcIdx & 63u))) != 0UL)
            {
                activeBits[dstIdx >> 6] |= dstBit;
            }
            else
            {
                activeBits[dstIdx >> 6] &= ~dstBit;
            }
        }
    }

    /// <summary>
    /// Clears all active-half preserve-focus bits at and above <paramref name="startNodeIndex"/>
    /// so checkpoint / <see cref="ErrorBoundary"/> rollbacks never leak marks onto reused node indices (0 B GC).
    /// </summary>
    private void ClearPreserveFocusBitsFrom(uint startNodeIndex)
    {
        if (startNodeIndex >= MaxNodes)
        {
            return;
        }

        ulong[] bits = GetActivePreserveFocusBits();
        int wordIndex = (int)(startNodeIndex >> 6);
        int bitOffset = (int)(startNodeIndex & 63u);
        if (bitOffset != 0)
        {
            bits[wordIndex] &= (1UL << bitOffset) - 1UL;
            wordIndex++;
        }

        if (wordIndex < bits.Length)
        {
            Array.Clear(bits, wordIndex, bits.Length - wordIndex);
        }
    }

    /// <summary>Checks whether <paramref name="generation"/> matches this live arena's active frame.</summary>
    internal bool IsBuilderActive(uint generation) =>
        !_disposed && generation != 0 && _generation == generation;

    /// <summary>Throws if this arena is disposed or <paramref name="generation"/> is stale.</summary>
    internal void ValidateBuilder(uint generation)
    {
        ThrowIfDisposed();
        if (generation == 0 || _generation != generation)
        {
            throw new InvalidOperationException("FrameBuilder belongs to a previous frame and is no longer active.");
        }
    }

    /// <summary>Synchronizes builder counts back onto this arena.</summary>
    internal void SyncCounts(uint nodeCount, uint utf8ByteCount, uint rootNodeIndex, bool hasOverlays = false)
    {
        _nodeCount = nodeCount;
        _utf8ByteCount = utf8ByteCount;
        _rootNodeIndex = rootNodeIndex;
        if (hasOverlays)
        {
            _hasOverlays = true;
        }
    }

    /// <summary>
    /// Opens a transient post-layout <see cref="FrameBuilder"/> anchored to the current active half-arena
    /// so <c>Ravia.Diagnostics</c> can append a single-pass <see cref="StyleFlags.OverlayPortal"/> immediately
    /// before <c>RenderFrame</c> and roll back all arena counts and sibling links via <see cref="RestoreOverlayCheckpoint"/>.
    /// </summary>
    public bool BeginDiagnosticsOverlayPass(out FrameBuilder overlayBuilder, out ArenaOverlayCheckpoint checkpoint)
    {
        ThrowIfDisposed();
        if (_generation == 0 || _nodeCount + 4 > MaxNodes)
        {
            overlayBuilder = default;
            checkpoint = default;
            return false;
        }

        ElementNode* nodes = GetActiveNodesPointer();
        ushort* nodeExtIndices = GetActiveNodeExtIndicesPointer();
        ushort* nodeEffectIndices = GetActiveNodeEffectIndicesPointer();
        NodeLayoutExt* nodeLayoutExts = GetActiveNodeLayoutExtsPointer();
        uint origNodeCount = _nodeCount;
        uint origUtf8 = _utf8ByteCount;
        uint origFx = _visualEffectCount;
        uint origRipples = _rippleCount;
        uint origNodeExts = _nodeExtCount;
        uint origRichSpans = _richTextSpanCount;
        uint origHighlights = _selectionHighlightCount;
        uint origImageCrops = _imageCropCount;
        uint origGradients = _gradientCount;
        uint origCanvasCommands = _canvasCommandCount;
        uint origCanvasPoints = _canvasPointCount;
        uint origNodeEffects = _nodeEffectCount;
        uint origExtraShadows = _extraShadowCount;
        uint origFxDescriptors = _fxDescriptorCount;
        uint origInnerShadows = _innerShadowCount;
        uint origLightScenes = _lightSceneCount;
        uint origLightSources = _lightSourceCount;
        uint origLightOccluders = _lightOccluderCount;
        uint origRoot = _rootNodeIndex;
        bool origHasOverlays = _hasOverlays;

        uint mutatedParent = ElementNode.NoneIndex;
        uint prevParentFirstChild = ElementNode.NoneIndex;
        uint prevParentChildCount = 0;
        uint mutatedLastChild = ElementNode.NoneIndex;
        uint prevLastChildNextSibling = ElementNode.NoneIndex;
        uint mutatedLeafRoot = ElementNode.NoneIndex;
        uint prevLeafRootNextSibling = ElementNode.NoneIndex;

        uint attachContainerIdx;
        uint attachLastChildIdx;

        if (origRoot == ElementNode.NoneIndex || origNodeCount == 0)
        {
            uint emptyRootIdx = _nodeCount++;
            nodeExtIndices[emptyRootIdx] = 0;
            nodeEffectIndices[emptyRootIdx] = 0;
            nodeLayoutExts[emptyRootIdx] = NodeLayoutExt.Default;
            ElementNode* rootPtr = nodes + emptyRootIdx;
            *rootPtr = default;
            rootPtr->Kind = ElementKind.Container;
            rootPtr->FirstChildIndex = ElementNode.NoneIndex;
            rootPtr->NextSiblingIndex = ElementNode.NoneIndex;
            rootPtr->OverlayAnchorIndex = ElementNode.NoneIndex;
            rootPtr->Style = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            _rootNodeIndex = emptyRootIdx;
            attachContainerIdx = emptyRootIdx;
            attachLastChildIdx = ElementNode.NoneIndex;
        }
        else
        {
            ElementNode* rootPtr = nodes + origRoot;
            bool isLeafRoot = rootPtr->Kind is ElementKind.Text or ElementKind.Icon or ElementKind.Image or ElementKind.RichText;
            if (isLeafRoot)
            {
                mutatedLeafRoot = origRoot;
                prevLeafRootNextSibling = rootPtr->NextSiblingIndex;

                uint wrapperIdx = _nodeCount++;
                nodeExtIndices[wrapperIdx] = 0;
                nodeEffectIndices[wrapperIdx] = 0;
                nodeLayoutExts[wrapperIdx] = NodeLayoutExt.Default;
                ElementNode* wrapPtr = nodes + wrapperIdx;
                *wrapPtr = default;
                wrapPtr->Kind = ElementKind.Container;
                wrapPtr->FirstChildIndex = origRoot;
                wrapPtr->NextSiblingIndex = ElementNode.NoneIndex;
                wrapPtr->ChildCount = 1;
                wrapPtr->OverlayAnchorIndex = ElementNode.NoneIndex;
                wrapPtr->Style = Style.Default with
                {
                    Direction = FlexDirection.Column,
                    AlignItems = AlignItems.FlexStart,
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Percent(100f),
                };
                rootPtr->NextSiblingIndex = ElementNode.NoneIndex;
                _rootNodeIndex = wrapperIdx;
                attachContainerIdx = wrapperIdx;
                attachLastChildIdx = origRoot;
            }
            else
            {
                mutatedParent = origRoot;
                prevParentFirstChild = rootPtr->FirstChildIndex;
                prevParentChildCount = rootPtr->ChildCount;

                uint last = ElementNode.NoneIndex;
                uint cur = rootPtr->FirstChildIndex;
                uint guard = 0;
                while (cur != ElementNode.NoneIndex && cur < origNodeCount && guard < origNodeCount)
                {
                    last = cur;
                    cur = (nodes + cur)->NextSiblingIndex;
                    guard++;
                }

                if (last != ElementNode.NoneIndex)
                {
                    mutatedLastChild = last;
                    prevLastChildNextSibling = (nodes + last)->NextSiblingIndex;
                }

                attachContainerIdx = origRoot;
                attachLastChildIdx = last;
            }
        }

        checkpoint = new ArenaOverlayCheckpoint(
            origNodeCount,
            origUtf8,
            origFx,
            origRipples,
            origNodeExts,
            origRichSpans,
            origHighlights,
            origImageCrops,
            origGradients,
            origCanvasCommands,
            origCanvasPoints,
            origNodeEffects,
            origExtraShadows,
            origRoot,
            origHasOverlays,
            mutatedParent,
            prevParentFirstChild,
            prevParentChildCount,
            mutatedLastChild,
            prevLastChildNextSibling,
            mutatedLeafRoot,
            prevLeafRootNextSibling,
            origFxDescriptors,
            origInnerShadows,
            origLightScenes,
            origLightSources,
            origLightOccluders,
            _activeCanvasScopeSeq,
            _activeCanvasScopeRevision);

        overlayBuilder = FrameBuilder.CreateForDiagnosticsOverlay(this, _generation, attachContainerIdx, attachLastChildIdx);
        return true;
    }

    /// <summary>
    /// Restores the active half-arena counts and mutated child/sibling pointers captured by
    /// <see cref="BeginDiagnosticsOverlayPass"/> immediately after <c>RenderFrame</c>.
    /// </summary>
    public void RestoreOverlayCheckpoint(in ArenaOverlayCheckpoint checkpoint)
    {
        ThrowIfDisposed();
        ElementNode* nodes = GetActiveNodesPointer();
        if (checkpoint.MutatedParentIndex != ElementNode.NoneIndex && checkpoint.MutatedParentIndex < MaxNodes)
        {
            ElementNode* parentPtr = nodes + checkpoint.MutatedParentIndex;
            parentPtr->FirstChildIndex = checkpoint.PrevParentFirstChild;
            parentPtr->ChildCount = checkpoint.PrevParentChildCount;
        }

        if (checkpoint.MutatedLastChildIndex != ElementNode.NoneIndex && checkpoint.MutatedLastChildIndex < MaxNodes)
        {
            (nodes + checkpoint.MutatedLastChildIndex)->NextSiblingIndex = checkpoint.PrevLastChildNextSibling;
        }

        if (checkpoint.MutatedLeafRootIndex != ElementNode.NoneIndex && checkpoint.MutatedLeafRootIndex < MaxNodes)
        {
            (nodes + checkpoint.MutatedLeafRootIndex)->NextSiblingIndex = checkpoint.PrevLeafRootNextSibling;
        }

        ClearPreserveFocusBitsFrom(checkpoint.NodeCount);
        _nodeCount = checkpoint.NodeCount;
        _utf8ByteCount = checkpoint.Utf8ByteCount;
        _visualEffectCount = checkpoint.VisualEffectCount;
        _rippleCount = checkpoint.RippleCount;
        _nodeExtCount = checkpoint.NodeExtCount;
        _richTextSpanCount = checkpoint.RichTextSpanCount;
        _selectionHighlightCount = checkpoint.SelectionHighlightCount;
        if (_componentSelectionHighlightCount > _selectionHighlightCount)
        {
            _componentSelectionHighlightCount = _selectionHighlightCount;
        }

        _imageCropCount = checkpoint.ImageCropCount;
        _gradientCount = checkpoint.GradientCount;
        _canvasCommandCount = checkpoint.CanvasCommandCount;
        _canvasPointCount = checkpoint.CanvasPointCount;
        SyncCanvasScopeToken(checkpoint.ActiveCanvasScopeSeq, checkpoint.ActiveCanvasScopeRevision);
        _nodeEffectCount = checkpoint.NodeEffectCount;
        _extraShadowCount = checkpoint.ExtraShadowCount;
        _fxDescriptorCount = checkpoint.FxDescriptorCount;
        _innerShadowCount = checkpoint.InnerShadowCount;
        _lightSceneCount = checkpoint.LightSceneCount;
        _lightSourceCount = checkpoint.LightSourceCount;
        _lightOccluderCount = checkpoint.LightOccluderCount;
        _rootNodeIndex = checkpoint.RootNodeIndex;
        _hasOverlays = checkpoint.HasOverlays;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _generation = 0;
        _previousGeneration = 0;
        Array.Clear(_preserveFocusBits0);
        Array.Clear(_preserveFocusBits1);
        ResetCanvasScopeTokens();
        ResetStyleScopeStack();
        if (_basePtr != null)
        {
            NativeMemory.AlignedFree(_basePtr);
            _basePtr = null;
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
