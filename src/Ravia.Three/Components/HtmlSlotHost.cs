namespace Ravia.Three.Components;

/// <summary>
/// The box of one <c>&lt;Html&gt;</c> label. It measures the content, then centres it on the projected point with a
/// post-layout transform, so moving a label never lays it out again (as <c>MapMarker</c> does).
/// </summary>
internal sealed class HtmlSlotHost(ThreeState state, uint sequence) : RaviaComponent
{
    private const uint BoxKey = 0x5448_5442u; // 'THTB'

    private bool _tookInput;
    private bool _ending;

    // What lost focus in this render, until the render is over and its events can run.
    private IComponentHost? _host;
    private ComponentId _unfocused;
    private uint _unfocusedKey;
    private ushort _unfocusedSlot;

    /// <summary>The label's current table slot.</summary>
    internal int Slot { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        if (state.Overlay is not { } registry) return;
        ref OverlayRegistry.HtmlSlot slot = ref registry.Html[Slot];
        if (slot.Sequence != sequence || !registry.IsCurrent(slot)) return;
        ComponentId selfId = b.OwnerId;
        bool measured = TryGetSettledLayoutBox(out LayoutBox box, BoxKey) && box.Width > 0 && box.Height > 0;
        slot.Width = measured ? box.Width : 0;
        slot.Height = measured ? box.Height : 0;
        bool shown = measured && registry.IsShown(slot);
        slot.Drawn = shown;
        slot.DrawnPlace = slot.Place;

        Style style = Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0, float.NaN, float.NaN, 0),
            Direction = FlexDirection.Column,
            FlexShrink = 0,
        };
        float dpr = state.View?.HostPixelRatio ?? 1;
        // Hidden content stays mounted but takes no input and is left out of the accessibility tree (opacity 0).
        VisualEffect effect = VisualEffect.Identity with { Opacity = shown ? 1 : 0 };
        if (shown)
        {
            effect.TranslateX = OverlayRegistry.Snap(slot.Place.X - (slot.Width / 2), dpr);
            effect.TranslateY = OverlayRegistry.Snap(slot.Place.Y - (slot.Height / 2), dpr);
            effect.ScaleX = effect.ScaleY = slot.Place.Scale;
        }

        b.AttachVisualEffect(ref style, in effect);
        uint node = b.OpenBox(in style, selfId.Value, BoxKey);
        if (node != ElementNode.NoneIndex)
        {
            _ = b.BeginLayoutBox(selfId, BoxKey, node);
            if (!string.IsNullOrEmpty(slot.TestId)) b.SetTestId(node, selfId.Value, BoxKey, slot.TestId);
        }

        // Copies: the content may add or remove labels.
        RenderFragment content = slot.Content;
        StyleScopeChain scopes = slot.Scopes;
        // A label that stops taking input while it has focus is drawn once more as if it did: its content must still have its
        // unsaved edit when EndFocus reports the blur. ReleaseFocus takes the input away from that frame's nodes, so the next
        // frame is always drawn without input, or unchanged content would be copied from those nodes.
        bool wantsInput = shown && slot.Interactive;
        bool takesInput = wantsInput && !_ending;
        _ending = _tookInput && !takesInput && HadFocus(ref b, selfId);
        _tookInput = takesInput;
        using (InteractionSuppressionScope quiet = takesInput || _ending ? default : b.PushSuppressInteraction())
        {
            RenderContent(ref b, content, scopes, b.CaptureStyleScopeChain().Count);
        }

        if (!takesInput && node != ElementNode.NoneIndex && (ReleaseFocus(ref b, node, _ending) || _ending || wantsInput))
        {
            _host = b.ComponentHost;
            b.EnqueuePostPruneCallback(new RaviaCallback(this, static o => ((HtmlSlotHost)o).EndFocus()));
        }

        b.CloseBox();
    }

    /// <summary>Whether focus was inside this label in the last frame.</summary>
    private static bool HadFocus(scoped ref FrameBuilder b, ComponentId self)
    {
        InteractionSnapshot focus = b.Interaction;
        if (focus.FocusedComponentId == 0 || b.Arena is not { } arena) return false;
        ReadOnlySpan<ElementNode> last = arena.PreviousNodes;
        return HitTester.TryFindNodeByKey(last, arena.PreviousRootNodeIndex, self.Value, BoxKey, out HitTestMatch box) &&
            HitTester.TryFindNodeByKey(last, last[(int)box.NodeIndex].FirstChildIndex, focus.FocusedComponentId, focus.FocusedStableKey, out _);
    }

    /// <summary>
    /// Takes keyboard focus away from content that no longer takes input, or typing would still reach a hidden text field.
    /// Focus stays with a node as long as the frame has one with its key, so the focused node goes without a key for one frame.
    /// With <paramref name="all"/>, nothing else in the label takes input in this frame either.
    /// </summary>
    private unsafe bool ReleaseFocus(scoped ref FrameBuilder b, uint box, bool all)
    {
        InteractionSnapshot focus = b.Interaction;
        if (focus.FocusedComponentId == 0 || b.Arena is not { } arena) return false;
        ElementNode* nodes = arena.GetActiveNodesPointer();
        bool found = false;
        for (uint i = box + 1; i < b.NodeCount; i++)
        {
            if (nodes[i].ComponentId == focus.FocusedComponentId && nodes[i].StableKey == focus.FocusedStableKey)
            {
                if (!found)
                {
                    _unfocused = new ComponentId(focus.FocusedComponentId);
                    _unfocusedKey = focus.FocusedStableKey;
                    _unfocusedSlot = nodes[i].EventSlotId;
                }

                nodes[i].StableKey = 0;
                found = true;
            }

            if (!all) continue;
            nodes[i].InteractionFlags = InteractionFlags.None;
            nodes[i].EventSlotId = ElementNode.NoEventSlot;
        }

        if (all && b.ComponentHost is { } host)
        {
            host.GestureTargets?.RollbackNodesFrom(box + 1, host.CurrentFrame);
            host.ShortcutScopes?.RollbackNodesFrom(box + 1, host.CurrentFrame);
        }

        return found;
    }

    /// <summary>
    /// Runs after the render. Asks for the frame without input, and does what moving focus elsewhere does: commits an
    /// unfinished composition, reports the edit, then the blur. The core drops focus from a missing node without any of it,
    /// because such a node is normally gone for good.
    /// </summary>
    private void EndFocus()
    {
        if (_host is not { } host) return;
        ComponentId owner = _unfocused;
        _host = null;
        _unfocused = default;
        StateHasChanged();
        if (!owner.IsValid) return;

        // First, in case a handler throws: this frame still shows the caret and has the node without its key.
        host.MarkComponentDirty(owner);
        TextInputStateTable inputs = host.TextInputStates;
        if (inputs.TryGetSlot(owner.Value, _unfocusedKey) is { } field)
        {
            if (field.Buffer.HasMarkedText)
            {
                // Pasting nothing keeps the composed text and tells the system's input method to stop.
                _ = inputs.TryPasteUtf8(owner, _unfocusedKey, [], host);
                Report(UiEventKind.Input);
            }

            if (field.Buffer.IsDirtySinceFocus)
            {
                field.Buffer.IsDirtySinceFocus = false;
                Report(UiEventKind.Change);
            }

            void Report(UiEventKind kind) => _ = host.DispatchEvent(owner, field.EventSlotId,
                new UiEvent(kind, nodeIndex: field.ContainerNodeIndex, stableKey: _unfocusedKey));
        }

        _ = host.DispatchEvent(owner, _unfocusedSlot, new UiEvent(UiEventKind.Blur, stableKey: _unfocusedKey));
    }

    /// <summary>Restores the style scopes between the canvas and the label, then runs the content.</summary>
    private void RenderContent(scoped ref FrameBuilder b, in RenderFragment content, in StyleScopeChain scopes, int depth)
    {
        if (depth < scopes.Count)
        {
            using StyleScopeHandle scope = b.PushStyleScope(scopes[depth]);
            RenderContent(ref b, content, scopes, depth + 1);
            return;
        }

        content.Invoke(ref b, itemKey: sequence);
    }
}
