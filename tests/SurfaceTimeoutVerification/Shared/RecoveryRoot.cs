using Ravia.Bridge;

namespace Ravia.Verification.Timeout;

#if EMBEDDED && WINDOW_HOST
#error Choose exactly one host
#endif

internal sealed class RecoveryRoot : RaviaComponent, IDisposable
{
    private readonly ProbeState _state = new();
    private readonly ProbeViewport _viewport;
    private readonly ProbeSurface _underlay;
    private readonly ProbeSurface? _overlay;
    private readonly DeferredRedraw _deferred;
    private bool _seeded;

    internal bool HasExpectedText(bool dirty) => TryGetInputUtf8(5, out var text)
        && text.SequenceEqual(dirty ? "seed!"u8 : "seed"u8);

    public RecoveryRoot()
    {
#if DEBUG && TIMEOUT_OBSERVER
        TrialExport.Start();
#endif
        _viewport = new(_state);
        _deferred = new(_viewport.Deliver);
        _underlay = new(_state, NativeHostLayer.Underlay);
#if EMBEDDED && !IOS && !ANDROID
        _overlay = null;
#else
        _overlay = new(_state, NativeHostLayer.InteractiveOverlay);
#endif
    }

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        _state.Root.Begin();
#if TIMEOUT_OBSERVER
        _state.Binding = Gpu.TimeoutObserver.Active;
#endif
        uint id = selfId.Value;
        var panel = Style.Default with
        {
            Width = Dimension.Percent(100),
            Height = Dimension.Percent(100),
            Padding = new Edges(60, 12, 12, 12),
            Background = ColorToken.FromTheme(ThemeColorId.Surface)
        };
        var cell = Style.Default with { Width = Dimension.Px(260), Height = Dimension.Px(40) };
        b.OpenCol(in panel, id, 1);
        b.Text(Style.Default, $"Presses {_state.Presses}   Native {_state.NativeHits}");
        b.Text(Style.Default, $"Input {_state.Inputs}   Change {_state.Changes}   Blur {_state.Blurs}");
        Button(ref b, id, 2, "Press sentinel", "Press sentinel"u8, in cell);
        Button(ref b, id, 3, "Redraw viewport", "Redraw viewport"u8, in cell);
        Button(ref b, id, 4, "Toggle blocker", "Toggle blocker"u8, in cell);
        b.TextInputUtf8Sync(in cell, "seed"u8, !_seeded, componentId: id, stableKey: 5, eventSlotId: 5);
        _seeded = true;
        b.OpenGpuViewport(in cell, _viewport, id, 6);
        b.CloseGpuViewport();
        var clip = cell with { Overflow = OverflowMode.Clip };
        var marker = cell with
        {
            Width = Dimension.Px(_overlay is null ? 300 : 150),
            FlexShrink = 0,
            Margin = new Edges(0, 0, 0, (_state.Presses & 1) * 24)
        };
        b.OpenRow(in clip, id, 7);
        _underlay.NodeKey = NativeHostNodeKey.Compose(id, 8);
        b.OpenNativeHost(in marker, _underlay, id, 8);
        b.CloseNativeHost();
        if (_overlay is not null)
        {
            _overlay.NodeKey = NativeHostNodeKey.Compose(id, 9);
            b.OpenNativeHost(in marker, _overlay, id, 9);
            b.CloseNativeHost();
        }
        if (_state.Blocked)
        {
            var blocker = cell with { Background = ColorToken.FromTheme(ThemeColorId.Surface) };
            b.OpenOverlay(in blocker, offsetPx: -40, componentId: id, stableKey: 10);
            b.Text(Style.Default, "Blocked"u8);
            b.CloseOverlay();
        }
        b.CloseRow();
        b.CloseCol();
        _state.Root.End();
    }

    private static void Button(scoped ref FrameBuilder b, uint id, ushort slot, string label,
        scoped ReadOnlySpan<byte> text, in Style style)
    {
        uint node = b.OpenButton(in style, id, slot, eventSlotId: slot);
        b.SetAccessibilityLabel(node, id, slot, label);
        b.Text(Style.Default, text);
        b.CloseButton();
    }

    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == 5)
        {
            switch (e.Kind)
            {
                case UiEventKind.Input: _state.Inputs++; break;
                case UiEventKind.Change:
                    _state.Changes++;
                    _state.ChangedBytes = TryGetInputUtf8(in e, out var changed) ? changed.Length : 0;
                    break;
                case UiEventKind.Submit:
                    _state.Submits++;
                    _state.SubmittedBytes = TryGetInputUtf8(in e, out var submitted) ? submitted.Length : 0;
                    break;
                case UiEventKind.Focus: _state.Focuses++; break;
                case UiEventKind.Blur: _state.Blurs++; break;
            }
            return;
        }
        if (e.Kind != UiEventKind.Click) return;
        switch (slotId)
        {
            case 2:
                _state.Presses++;
                RequestFull();
                return;
            case 3: _viewport.Queue(_deferred); return;
            case 4: _state.Blocked = !_state.Blocked; break;
            default: return;
        }
        StateHasChanged();
    }

    // Independent demands for held-contact and composition trials at a settled UI boundary.
    internal void RequestFull()
    {
#if TIMEOUT_OBSERVER
        _state.Binding?.Request(false);
#endif
        StateHasChanged();
    }

    internal void RequestCached() => _viewport.Redraw();

    internal void SetPending(bool pending)
    {
        if (_overlay is null) return;
        _overlay.Pending = pending;
        StateHasChanged();
    }

    public void Dispose()
    {
        _deferred.Dispose();
        _overlay?.Dispose();
        _underlay.Dispose();
    }
}
