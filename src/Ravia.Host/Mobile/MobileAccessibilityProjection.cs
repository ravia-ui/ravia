namespace Ravia.Host;

/// <summary>Physical pixel rectangle computed for Android <c>AccessibilityNodeInfo.SetBoundsInScreen</c>.</summary>
public readonly record struct MobileAccessibilityPixelRect(int Left, int Top, int Right, int Bottom);

/// <summary>
/// On-demand, platform-neutral accessibility projection helper shared by bare iOS (<c>UIAccessibility</c>)
/// and Android (<c>AccessibilityNodeProvider</c>) hosts. Allocates 0 accessibility structures while
/// assistive technologies (VoiceOver / TalkBack) are inactive.
/// </summary>
public sealed class MobileAccessibilityProjection
{
    private AccessibilityTree? _cachedTree;
    private uint _cachedVersion;
    private uint _isolationGeneration;
    private bool _isolated;
    private readonly Dictionary<ulong, int> _stableToVirtualId = new();
    private readonly Dictionary<int, ulong> _virtualToStableId = new();
    private int _nextVirtualId = 1;

    /// <summary>True once a screen reader has queried the accessibility tree at least once.</summary>
    public bool IsActive => _cachedTree is not null;

    /// <summary>Current number of mapped virtual IDs (for Android <c>AccessibilityNodeProvider</c>).</summary>
    public int MappedVirtualIdCount => _stableToVirtualId.Count;

    /// <summary>
    /// Materializes or returns the cached <see cref="AccessibilityTree"/> for <paramref name="target"/>,
    /// rebuilding on a new accessibility version or surface isolation transition.
    /// </summary>
    public AccessibilityTree GetOrRefreshTree(IAccessibilityHostTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var controller = target as FrameLoopController;
        uint generation = controller?.IsolationGeneration ?? 0;
        bool isolated = controller?.IsSurfaceIsolated == true;
        // TalkBack can skip the entire unavailable interval and next send a queued
        // action. Retire the old IDs even if no one ever requested the empty tree.
        if (generation != _isolationGeneration || isolated != _isolated)
        {
            Reset();
            _isolationGeneration = generation;
            _isolated = isolated;
        }

        uint version = target.AccessibilityVersion;
        if (_cachedTree is not null && _cachedVersion == version)
        {
            return _cachedTree;
        }

        AccessibilityTree tree = target.BuildAccessibilityTree();
        _cachedTree = tree;
        _cachedVersion = version;
        SyncVirtualIds(tree);
        return tree;
    }

    /// <summary>Clears cached accessibility snapshots and virtual ID mappings when assistive technology deactivates.</summary>
    public void Reset()
    {
        _cachedTree = null;
        _cachedVersion = 0;
        _stableToVirtualId.Clear();
        _virtualToStableId.Clear();
    }

    /// <summary>Returns the stable positive Android virtual view ID assigned to <paramref name="stableId"/>.</summary>
    public int GetOrAssignVirtualId(ulong stableId)
    {
        if (stableId == 0)
        {
            return 0;
        }

        if (_stableToVirtualId.TryGetValue(stableId, out int existing))
        {
            return existing;
        }

        int assigned = _nextVirtualId++;
        if (_nextVirtualId <= 0)
        {
            _nextVirtualId = 1;
        }

        _stableToVirtualId[stableId] = assigned;
        _virtualToStableId[assigned] = stableId;
        return assigned;
    }

    /// <summary>Resolves an Android virtual view ID back to its current <see cref="AccessibilityNode"/> index.</summary>
    public bool TryFindNodeByVirtualId(AccessibilityTree tree, int virtualId, out int nodeIndex)
    {
        ArgumentNullException.ThrowIfNull(tree);
        if (!_virtualToStableId.TryGetValue(virtualId, out ulong stableId))
        {
            nodeIndex = -1;
            return false;
        }

        return tree.TryFindByStableId(stableId, out nodeIndex);
    }

    /// <summary>
    /// Converts a logical-point <see cref="AccessibilityNode"/> rectangle into snapped Android screen
    /// physical pixels using global-edge snapping (<c>Round(x * scale)</c>).
    /// </summary>
    public static MobileAccessibilityPixelRect ToPhysicalScreenRect(
        in AccessibilityNode node,
        float dpiScale,
        int viewScreenOriginX = 0,
        int viewScreenOriginY = 0)
    {
        float scale = dpiScale > 0f && float.IsFinite(dpiScale) ? dpiScale : 1f;
        LayoutBox b = node.Bounds;
        int left = viewScreenOriginX + (int)MathF.Round(b.X * scale, MidpointRounding.AwayFromZero);
        int top = viewScreenOriginY + (int)MathF.Round(b.Y * scale, MidpointRounding.AwayFromZero);
        int right = viewScreenOriginX + (int)MathF.Round((b.X + b.Width) * scale, MidpointRounding.AwayFromZero);
        int bottom = viewScreenOriginY + (int)MathF.Round((b.Y + b.Height) * scale, MidpointRounding.AwayFromZero);
        return new MobileAccessibilityPixelRect(left, top, Math.Max(left, right), Math.Max(top, bottom));
    }

    /// <summary>Finds the deepest accessibility node containing (<paramref name="logicalX"/>, <paramref name="logicalY"/>).</summary>
    public static int HitTestNode(AccessibilityTree tree, float logicalX, float logicalY)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return tree.HitTest(logicalX, logicalY);
    }

    private void SyncVirtualIds(AccessibilityTree tree)
    {
        if (tree.Nodes.Length == 0)
        {
            _stableToVirtualId.Clear();
            _virtualToStableId.Clear();
            return;
        }

        for (int i = 0; i < tree.Nodes.Length; i++)
        {
            _ = GetOrAssignVirtualId(tree.Nodes[i].StableId);
        }

        // Prune removed nodes when mapping table exceeds active node count.
        if (_stableToVirtualId.Count > tree.Nodes.Length)
        {
            List<ulong>? stale = null;
            foreach (ulong stableId in _stableToVirtualId.Keys)
            {
                if (!tree.TryFindByStableId(stableId, out _))
                {
                    stale ??= new List<ulong>();
                    stale.Add(stableId);
                }
            }

            if (stale is not null)
            {
                for (int i = 0; i < stale.Count; i++)
                {
                    if (_stableToVirtualId.Remove(stale[i], out int vid))
                    {
                        _virtualToStableId.Remove(vid);
                    }
                }
            }
        }
    }
}
