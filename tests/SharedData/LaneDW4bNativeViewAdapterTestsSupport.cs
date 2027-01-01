using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneDW4bNativeViewAdapterTests</c> cases, used by more than one suite.</summary>
internal static class LaneDW4bNativeViewAdapterTestsSupport
{
    public readonly record struct TestNativeProps(string Label, int Value, bool Enabled);

    internal sealed class LoopbackOverlayBackend : INativeHostBackend, INativeOverlayFrameSink
    {
        private struct Entry
        {
            public uint HostId;
            public INativeHostSurface Surface;
            public INativeOverlayOcclusionListener? Listener;
            public bool Occluded;
        }

        private readonly Entry[] _entries = new Entry[8];
        private int _entryCount;
        private readonly OverlayOcclusionEntry[] _occScratch = new OverlayOcclusionEntry[NativeOverlayOcclusion.MaxEntries];
        private readonly OverlayRect[] _blockerScratch = new OverlayRect[NativeOverlayOcclusion.MaxBlockers];

        public int AttachCount { get; private set; }
        public int DetachCount { get; private set; }
        public int SyncCount { get; private set; }
        public int VisibleTrueUnderlayCount { get; private set; }
        public nint LastAttachedViewHandle { get; private set; }
        public nint LastAttachedVcHandle { get; private set; }
        public bool FailIfHandleZeroOnAttach { get; set; }
        public bool DisposedSeenBeforeOnDetached { get; private set; }

        public void SetUnderlayModeActive(bool active) => _ = active;

        public void AttachUnderlay(uint hostId, INativeHostSurface surface)
        {
            AttachCount++;
            if (surface is INativeHostLayerSurface { Layer: NativeHostLayer.InteractiveOverlay } layered)
            {
                LastAttachedViewHandle = layered.NativeViewHandle;
                LastAttachedVcHandle = layered.NativeViewControllerHandle;
                if (FailIfHandleZeroOnAttach && LastAttachedViewHandle == 0 && LastAttachedVcHandle == 0)
                {
                    throw new InvalidOperationException("NativeViewHandle and NativeViewControllerHandle were both 0 on attach.");
                }

                _entries[_entryCount++] = new Entry
                {
                    HostId = hostId,
                    Surface = surface,
                    Listener = surface as INativeOverlayOcclusionListener,
                };
                surface.OnAttached(0xABCD);
                return;
            }

            VisibleTrueUnderlayCount++;
            surface.OnAttached(0xBEEF);
        }

        public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement placement)
        {
            _ = hostId;
            _ = surface;
            _ = placement;
        }

        public void DetachUnderlay(uint hostId, INativeHostSurface surface)
        {
            DetachCount++;
            if (surface is NativeViewAdapter<TestNativeProps> { IsDisposed: true })
            {
                DisposedSeenBeforeOnDetached = true;
            }
            for (int i = 0; i < _entryCount; i++)
            {
                if (_entries[i].HostId == hostId)
                {
                    Entry removed = _entries[i];
                    int last = --_entryCount;
                    if (i != last)
                    {
                        _entries[i] = _entries[last];
                    }

                    _entries[last] = default;
                    if (removed.Occluded)
                    {
                        removed.Listener?.OnOcclusionChanged(false);
                    }

                    surface.OnDetached();
                    return;
                }
            }

            if (VisibleTrueUnderlayCount > 0)
            {
                VisibleTrueUnderlayCount--;
            }

            surface.OnDetached();
        }

        public void OnNativeHostsSynced(FrameArena arena, bool transparentSwapchainActive)
        {
            _ = transparentSwapchainActive;
            SyncCount++;
            if (_entryCount == 0)
            {
                return;
            }

            int count = NativeOverlayOcclusion.Compute(arena, _occScratch, _blockerScratch, out _, out _);
            ReadOnlySpan<OverlayOcclusionEntry> found = _occScratch.AsSpan(0, count);
            for (int i = 0; i < _entryCount; i++)
            {
                int at = NativeOverlayOcclusion.IndexOfHost(found, _entries[i].HostId);
                bool occluded = at >= 0 && found[at].Occluded;
                if (occluded != _entries[i].Occluded)
                {
                    _entries[i].Occluded = occluded;
                    _entries[i].Listener?.OnOcclusionChanged(occluded);
                }
            }
        }

        public void OnFramePresented()
        {
        }
    }

    internal sealed class NativeViewHarnessHost : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_occludedFallback = RenderOccludedFallback;

        private static readonly RenderFragmentDelegate s_unsupportedFallback = RenderUnsupportedFallback;

        private static void RenderOccludedFallback(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey)
        {
            _ = owner;
            Style box = Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            _ = b.Box(in box, ownerId.Value, RaviaKeys.Combine(scopeKey, 701u));
        }

        private static void RenderUnsupportedFallback(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey)
        {
            _ = owner;
            Style box = Ravia.Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(40f),
            };
            _ = b.Box(in box, ownerId.Value, RaviaKeys.Combine(scopeKey, 702u));
        }

        private static readonly RaviaCallbackDelegate<bool> s_onOccluded =
            static (owner, occluded) => ((NativeViewHarnessHost)owner).RecordOcclusion(occluded);

        private static readonly RaviaCallbackDelegate s_onAttached =
            static owner => ((NativeViewHarnessHost)owner).AttachedEventCount++;

        private static readonly RaviaCallbackDelegate s_onDetached =
            static owner => ((NativeViewHarnessHost)owner).DetachedEventCount++;

        public NativeView<TestNativeProps>? MountedChild { get; private set; }
        public NativeViewAdapter<TestNativeProps>? Adapter { get; set; }
        public string? ViewKey { get; set; }
        public TestNativeProps Props { get; set; } = new("Pay", 100, true);
        public bool Hidden { get; set; }
        public bool UnmountNativeView { get; set; }
        public bool DisposeAdapterOnUnmount { get; set; }
        public bool ShowOccludingPortal { get; set; }
        public bool ProvideOccludedFallback { get; set; } = true;
        public bool ProvideUnsupportedFallback { get; set; } = true;
        public int OcclusionCallbackCount { get; private set; }
        public bool LastOccludedValue { get; private set; }
        public int AttachedEventCount { get; private set; }
        public int DetachedEventCount { get; private set; }

        public void Touch() => StateHasChanged();

        private void RecordOcclusion(bool occluded)
        {
            OcclusionCallbackCount++;
            LastOccludedValue = occluded;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            _ = b.OpenBox(in rootStyle, selfId.Value, 1u);

            if (!UnmountNativeView)
            {
                if (!b.TryGetChild(selfId, 10u, 1u, out NativeView<TestNativeProps>? child, out ComponentId childId))
                {
                    child = new NativeView<TestNativeProps>();
                    childId = b.MountChild(selfId, 10u, 1u, child);
                }

                MountedChild = child;
                child.Adapter = Adapter;
                child.ViewKey = ViewKey;
                child.Props = Props;
                child.Hidden = Hidden;
                child.DisposeAdapterOnUnmount = DisposeAdapterOnUnmount;
                child.AccessibilityLabel = "Test Native View";
                child.Style = StyleOverride.None
                    .WithWidth(Dimension.Px(300f))
                    .WithHeight(Dimension.Px(180f));
                child.OccludedFallback = ProvideOccludedFallback
                    ? new RenderFragment(this, selfId, s_occludedFallback, 11u)
                    : default;
                child.UnsupportedFallback = ProvideUnsupportedFallback
                    ? new RenderFragment(this, selfId, s_unsupportedFallback, 12u)
                    : default;
                child.OnOccludedChanged = new RaviaCallback<bool>(this, s_onOccluded);
                child.OnAttached = new RaviaCallback(this, s_onAttached);
                child.OnDetached = new RaviaCallback(this, s_onDetached);
                b.RenderChild(child, childId, paramsChanged: true);
            }

            if (ShowOccludingPortal)
            {
                Style portalStyle = Ravia.Style.Default with
                {
                    Width = Dimension.Px(320f),
                    Height = Dimension.Px(220f),
                    Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                };
                _ = b.OpenOverlay(
                    in portalStyle,
                    placement: OverlayPlacement.TopStart,
                    offsetPx: 0,
                    dismissOnOutsideClick: false,
                    occludesPointer: true,
                    componentId: selfId.Value,
                    stableKey: 20u);
                b.CloseOverlay();
            }

            b.CloseBox();
        }
    }

    internal sealed class NativeViewFixture : IDisposable
    {
        public FrameArena Arena { get; } = new();
        public RaviaGpuContext Gpu { get; } = new();
        public RaviaHeadlessRenderer Headless { get; } = new(640, 480);
        public SwapchainTrackingRenderer Renderer { get; }
        public LoopbackOverlayBackend Backend { get; } = new();
        public NativeHostManager NativeHosts { get; }
        public RaviaBridgeServices Bridge { get; } = new();
        public NativeViewHarnessHost Host { get; } = new();
        public ComponentScene<NativeViewHarnessHost> Scene { get; }
        public FrameLoopController Loop { get; }

        public NativeViewFixture()
        {
            Renderer = new SwapchainTrackingRenderer(Gpu, Headless);
            NativeHosts = new NativeHostManager(Backend);
            Scene = new ComponentScene<NativeViewHarnessHost>(Host);
            Scene.AttachBridge(Bridge);
            Scene.AttachNativeHostManager(NativeHosts);
            Loop = new FrameLoopController(Scene, Arena, Renderer, ViewportMetrics.FromLogical(640f, 480f, 1f))
            {
                NativeOverlaySink = Backend,
            };
        }

        public FrameStepResult StepDirty()
        {
            Host.Touch();
            return Loop.StepIfDirty();
        }

        public void Dispose()
        {
            Scene.UnmountScene();
            Scene.AttachNativeHostManager(null);
            NativeHosts.Dispose();
            Bridge.Dispose();
            Headless.Dispose();
            Gpu.Dispose();
            Arena.Dispose();
        }
    }
}
