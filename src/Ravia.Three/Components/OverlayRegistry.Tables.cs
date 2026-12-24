using System.Diagnostics;

namespace Ravia.Three.Components;

/// <summary>
/// Number of times the canvas has rendered. <c>&lt;Html&gt;</c> reads it as a non-fixed cascading value, so a label inside a
/// memoized component renders again with the canvas and is stamped as still present.
/// </summary>
internal readonly record struct OverlayEpoch(uint Value);

/// <summary>
/// The <c>&lt;Html&gt;</c> labels and accessible meshes of one canvas (plan m10d F3b-4 H2). The tables have a fixed size and are
/// created with the first entry. Slots are reused; the sequence number of an entry never is, and everything derived from
/// an entry is keyed by it.
/// </summary>
internal sealed partial class OverlayRegistry(ThreeState state)
{
    internal const int HtmlLimit = 64;
    internal const int ProxyLimit = 256;

    /// <summary>One label: what to draw, where it projects, and what the label layer last drew.</summary>
    internal struct HtmlSlot
    {
        internal uint Sequence;
        internal uint Stamp;
        internal Object3D Anchor;
        internal RenderFragment Content;
        internal StyleScopeChain Scopes;
        internal string? TestId;
        internal float Factor;
        internal bool Occlude, Interactive;
        internal Projected Place;
        internal bool Placed, Occluded, OcclusionKnown;
        internal float Width, Height;
        internal Projected DrawnPlace;
        internal bool Drawn;
    }

    /// <summary>One labeled, clickable object and the rectangle it covers.</summary>
    internal struct ProxySlot
    {
        internal uint Sequence;
        internal Object3D Target;
        internal string Label;
        internal Bounds Area;
        internal bool Visible;
        internal Bounds DrawnArea;
        internal bool Drawn;
    }

    /// <summary>A rectangle in the view's logical pixels.</summary>
    internal readonly record struct Bounds(float Left, float Top, float Right, float Bottom);

    internal readonly HtmlSlot[] Html = new HtmlSlot[HtmlLimit];
    internal readonly ProxySlot[] Proxies = new ProxySlot[ProxyLimit];

    // Slot indices in the order the entries were added; labels are re-sorted far to near, see SortByDepth.
    internal readonly int[] HtmlOrder = new int[HtmlLimit];
    internal readonly int[] ProxyOrder = new int[ProxyLimit];
    private uint _sequence;
    private long _generation = RaviaHotReloadRegistry.UpdateCount;
    private bool _warnedHtml, _warnedProxies, _warnedFactor;

    internal int HtmlCount { get; private set; }

    internal int ProxyCount { get; private set; }

    /// <summary>True once a label or proxy was refused (tests; one diagnostic each is logged).</summary>
    internal bool Overflowed => _warnedHtml || _warnedProxies;

    /// <summary>
    /// A proxy was removed or renamed after its layer rendered: one more render is needed. A removed label needs none,
    /// because its layer renders after the content and already skipped it.
    /// </summary>
    internal bool LayersStale { get; set; }

    /// <summary>A label was refused in the current canvas render. It gets another chance once a slot is free.</summary>
    internal bool HtmlRefused { get; private set; }

    internal ThreeOverlayLayer? OverlayLayer { get; set; }

    internal ThreeAccessibilityLayer? AccessibilityLayer { get; set; }

    /// <summary>The canvas starts a render: labels stamped with an earlier epoch are gone unless they register again.</summary>
    internal void BeginRender()
    {
        HtmlRefused = false;
        long generation = RaviaHotReloadRegistry.UpdateCount;
        if (generation == _generation) return;
        _generation = generation;
        ResetAfterHotReload();
    }

    /// <summary>Whether a label registered in the current canvas render. Otherwise its content must not run.</summary>
    internal bool IsCurrent(in HtmlSlot slot) => slot.Stamp == state.RenderEpoch;

    /// <summary>Adds or updates a label during its render. Returns its slot, or −1 when the table is full.</summary>
    internal int SetHtml(int index, ref uint sequence, Object3D anchor, in RenderFragment content, in StyleScopeChain scopes,
        uint stamp, float? factor, bool occlude, bool interactive, string? testId)
    {
        bool changed = false;
        if (index < 0 || sequence == 0 || Html[index].Sequence != sequence)
        {
            index = Free(Html);
            if (index < 0)
            {
                HtmlRefused = true;
                Warn(ref _warnedHtml, "THREE.Html: a canvas shows at most 64 labels; the others are not drawn.");
                return -1;
            }

            Html[index] = new HtmlSlot { Sequence = sequence = NextSequence(), Anchor = anchor };
            HtmlOrder[HtmlCount++] = index;
            changed = true;
        }

        ref HtmlSlot slot = ref Html[index];
        float scale = 0;
        if (factor is { } value)
        {
            if (float.IsFinite(value) && value > 0) scale = value;
            else Warn(ref _warnedFactor, "THREE.Html: DistanceFactor must be finite and greater than zero; it is ignored.");
        }

        if (slot.Occlude != occlude)
        {
            // A label already on screen stays until its first ray; a new one waits for it.
            slot.Occluded = false;
            slot.OcclusionKnown = slot.Drawn;
        }

        changed |= slot.Factor != scale || slot.Occlude != occlude;
        slot.Anchor = anchor;
        slot.Content = content;
        slot.Scopes = scopes;
        slot.Stamp = stamp;
        slot.Factor = scale;
        slot.Occlude = occlude;
        slot.Interactive = interactive;
        slot.TestId = testId;
        if (changed) state.Invalidate();
        return index;
    }

    internal void RemoveHtml(int index, uint sequence)
    {
        if (index < 0 || Html[index].Sequence != sequence) return;
        Html[index] = default;
        HtmlCount = RemoveOrder(HtmlOrder, HtmlCount, index);
    }

    /// <summary>
    /// Adds or renames an accessible object. Returns its slot, or −1 when the table is full; a refused object asks again
    /// when its own parameters change.
    /// </summary>
    internal int SetProxy(int index, Object3D target, string label)
    {
        if (index >= 0)
        {
            ref ProxySlot current = ref Proxies[index];
            if (!string.Equals(current.Label, label, StringComparison.Ordinal))
            {
                current.Label = label;
                LayersStale = true;
            }

            return index;
        }

        index = Free(Proxies);
        if (index < 0)
        {
            Warn(ref _warnedProxies, "THREE.ThreeCanvas: at most 256 labeled clickable meshes are exposed to assistive technology.");
            return -1;
        }

        Proxies[index] = new ProxySlot { Sequence = NextSequence(), Target = target, Label = label };
        ProxyOrder[ProxyCount++] = index;
        state.Invalidate();
        return index;
    }

    internal void RemoveProxy(int index)
    {
        if (index < 0 || Proxies[index].Sequence == 0) return;
        Proxies[index] = default;
        ProxyCount = RemoveOrder(ProxyOrder, ProxyCount, index);
        LayersStale = true;
    }

    /// <summary>The live object behind a proxy key, or <see langword="null"/> when it is gone.</summary>
    internal Object3D? FindProxy(uint key)
    {
        for (int i = 0; i < ProxyCount; i++)
        {
            ref ProxySlot slot = ref Proxies[ProxyOrder[i]];
            if (ThreeAccessibilityLayer.Key(slot.Sequence) == key) return slot.Target;
        }

        return null;
    }

    /// <summary>
    /// After a Debug code update: drops every label (their content delegates may be stale; they register again in the same
    /// render) and recomputes the proxies, which hold no delegate.
    /// </summary>
    private void ResetAfterHotReload()
    {
        Array.Clear(Html);
        HtmlCount = 0;
        for (int i = 0; i < ProxyCount; i++) Proxies[ProxyOrder[i]].Drawn = false;
        state.Invalidate();
    }

    /// <summary>Asks both layers for a render. Never invalidates the canvas, so this cannot start a frame loop.</summary>
    internal void RefreshLayers()
    {
        LayersStale = false;
        AccessibilityLayer?.Refresh();
        OverlayLayer?.Refresh();
    }

    internal void Dispose()
    {
        Array.Clear(Html);
        Array.Clear(Proxies);
        HtmlCount = ProxyCount = 0;
        OverlayLayer = null;
        AccessibilityLayer = null;
        ReleaseRays();
    }

    private uint NextSequence() => _sequence = (_sequence + 1) & 0x7FFF_FFFF;

    private static int Free(HtmlSlot[] slots)
    {
        for (int i = 0; i < slots.Length; i++)
            if (slots[i].Sequence == 0) return i;
        return -1;
    }

    private static int Free(ProxySlot[] slots)
    {
        for (int i = 0; i < slots.Length; i++)
            if (slots[i].Sequence == 0) return i;
        return -1;
    }

    private static int RemoveOrder(int[] order, int count, int index)
    {
        int at = Array.IndexOf(order, index, 0, count);
        Array.Copy(order, at + 1, order, at, count - at - 1);
        return count - 1;
    }

    private static void Warn(ref bool warned, string message)
    {
        if (warned) return;
        warned = true;
        Debug.WriteLine(message);
    }
}
