using Ravia.Bridge;
using Ravia.Camera;
using Ravia.Camera.Web;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// Blocking Wave 8C (<c>M15e / D8a</c>) Web camera adapter verification covering <c>D8a-MF1</c>,
/// <c>D8a-MF2</c>, <c>D8a-MF3</c>, multi-<see cref="CameraView"/> sibling unmount (<c>2 -&gt; 1 -&gt; 0</c>),
/// <c>Clear()</c>/remount stale sweeps, and <c>D8a-MF7</c> <c>0 B</c> steady-state GC.
/// </summary>
[Collection("WebZeroGc")]
public sealed class LaneDM15CameraAdapterTests
{
    private sealed class FragmentCameraCard : RaviaComponent, IRaviaWebRenderable
    {
        public const uint HeaderKey = 1u;
        public const uint FooterKey = 2u;

        private static readonly RenderFragmentDelegate s_cardPreProbe = static (object owner, scoped ref FrameBuilder fb, ComponentId _, uint scope) =>
        {
            var card = (FragmentCameraCard)owner;
            card.OwnerBeforeChildContent = fb.OwnerId;
            card.ScopeBeforeChildContent = scope;
        };

        private static readonly RenderFragmentDelegate s_cardPostProbe = static (object owner, scoped ref FrameBuilder fb, ComponentId _, uint scope) =>
        {
            var card = (FragmentCameraCard)owner;
            card.OwnerAfterChildContent = fb.OwnerId;
            card.ScopeAfterChildContent = scope;
        };

        public RenderFragment ChildContent { get; set; }

        public int HeaderClicks { get; private set; }

        public int FooterClicks { get; private set; }

        public ComponentId OwnerBeforeChildContent { get; private set; }

        public uint ScopeBeforeChildContent { get; private set; }

        public ComponentId OwnerAfterChildContent { get; private set; }

        public uint ScopeAfterChildContent { get; private set; }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = selfId;
            _ = b.Box(Style.Default, b.OwnerId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            _ = b.OpenElement(WebNodeKind.Col, selfId.Value, 10u, "d8a-card"u8);
            _ = b.OpenElement(
                WebNodeKind.Button,
                selfId.Value,
                HeaderKey,
                "d8a-btn"u8,
                ElementNode.SimpleEventSlot,
                InteractionFlags.Clickable,
                testId: "d8a-card-header");
            b.Text(selfId.Value, 101u, ReadOnlySpan<byte>.Empty, "CardHeader"u8);
            b.CloseElement();

            var preProbe = new RenderFragment(this, selfId, s_cardPreProbe);
            b.RenderFragmentIntoScratch(in preProbe, out FrameArena? _, out uint _, out uint _);

            RenderFragment childContent = ChildContent;
            b.InvokeFragment(in childContent);

            var postProbe = new RenderFragment(this, selfId, s_cardPostProbe);
            b.RenderFragmentIntoScratch(in postProbe, out FrameArena? _, out uint _, out uint _);

            _ = b.OpenElement(
                WebNodeKind.Button,
                selfId.Value,
                FooterKey,
                "d8a-btn"u8,
                ElementNode.SimpleEventSlot,
                InteractionFlags.Clickable,
                testId: "d8a-card-footer");
            b.Text(selfId.Value, 102u, ReadOnlySpan<byte>.Empty, "CardFooter"u8);
            b.CloseElement();
            b.CloseElement();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (e.StableKey == HeaderKey)
            {
                HeaderClicks++;
                StateHasChanged();
            }
            else if (e.StableKey == FooterKey)
            {
                FooterClicks++;
                StateHasChanged();
            }
        }
    }

    private sealed class FragmentWithNestedCameraRoot : RaviaComponent, IRaviaWebRenderable
    {
        public const uint ParentBeforeKey = 10u;
        public const uint ParentAfterKey = 11u;
        public const uint CardScopeKey = 77u;
        public const uint FragBeforeLocalKey = 1u;
        public const uint FragAfterLocalKey = 2u;

        public static readonly uint FragBeforeResolvedKey = RaviaKeys.Combine(CardScopeKey, FragBeforeLocalKey);
        public static readonly uint FragAfterResolvedKey = RaviaKeys.Combine(CardScopeKey, FragAfterLocalKey);

        private static readonly RenderFragmentDelegate s_nativeFallback = static (object _, scoped ref FrameBuilder fb, ComponentId ownerId, uint scope) =>
            _ = fb.Box(Style.Default, ownerId.Value, RaviaKeys.Combine(scope, 99u));

        private static readonly RenderFragmentDelegate s_fragPostCameraProbe = static (object owner, scoped ref FrameBuilder fb, ComponentId _, uint scope) =>
        {
            var root = (FragmentWithNestedCameraRoot)owner;
            root.OwnerInFragmentAfterCamera = fb.OwnerId;
            root.ScopeInFragmentAfterCamera = scope;
        };

        private static readonly WebRenderFragmentDelegate s_webFragment = static (object ownerObj, scoped ref WebTreeBuilder b, ComponentId ownerId, uint scope) =>
        {
            var root = (FragmentWithNestedCameraRoot)ownerObj;
            _ = b.OpenElement(
                WebNodeKind.Button,
                ownerId.Value,
                RaviaKeys.Combine(scope, FragBeforeLocalKey),
                "d8a-btn"u8,
                ElementNode.SimpleEventSlot,
                InteractionFlags.Clickable,
                testId: "d8a-frag-before");
            b.Text(ownerId.Value, RaviaKeys.Combine(scope, 201u), ReadOnlySpan<byte>.Empty, "FragBefore"u8);
            b.CloseElement();

            if (root.MountCamera)
            {
                uint camKey = RaviaKeys.Combine(scope, 50u);
                if (!b.TryGetChild(ownerId, 1u, camKey, out CameraView? cam, out ComponentId camId))
                {
                    cam = new CameraView();
                    camId = b.MountChild(ownerId, 1u, camKey, cam);
                }

                root.LastCameraView = cam;
                root.LastCameraId = camId;
                cam.Active = true;
                b.RenderChild(cam, camId, paramsChanged: true);
            }

            var postProbe = new RenderFragment(root, ownerId, s_fragPostCameraProbe, scope);
            b.RenderFragmentIntoScratch(in postProbe, out FrameArena? _, out uint _, out uint _);

            _ = b.OpenElement(
                WebNodeKind.Button,
                ownerId.Value,
                RaviaKeys.Combine(scope, FragAfterLocalKey),
                "d8a-btn"u8,
                ElementNode.SimpleEventSlot,
                InteractionFlags.Clickable,
                testId: "d8a-frag-after");
            b.Text(ownerId.Value, RaviaKeys.Combine(scope, 202u), ReadOnlySpan<byte>.Empty, "FragAfter"u8);
            b.CloseElement();
        };

        public bool MountCamera { get; set; } = true;

        public FragmentCameraCard? Card { get; private set; }

        public CameraView? LastCameraView { get; private set; }

        public ComponentId LastCameraId { get; private set; }

        public ComponentId OwnerInFragmentAfterCamera { get; private set; }

        public uint ScopeInFragmentAfterCamera { get; private set; }

        public int ParentBeforeClicks { get; private set; }

        public int ParentAfterClicks { get; private set; }

        public int FragBeforeClicks { get; private set; }

        public int FragAfterClicks { get; private set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = selfId;
            _ = b.Box(Style.Default, b.OwnerId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            _ = b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "d8a-root"u8);

            _ = b.OpenElement(
                WebNodeKind.Button,
                selfId.Value,
                ParentBeforeKey,
                "d8a-btn"u8,
                ElementNode.SimpleEventSlot,
                InteractionFlags.Clickable,
                testId: "d8a-parent-before");
            b.Text(selfId.Value, 110u, ReadOnlySpan<byte>.Empty, "ParentBefore"u8);
            b.CloseElement();

            if (!b.TryGetChild(selfId, 2u, 1u, out FragmentCameraCard? card, out ComponentId cardId))
            {
                card = new FragmentCameraCard();
                cardId = b.MountChild(selfId, 2u, 1u, card);
            }

            Card = card;
            var frag = new RenderFragment(this, selfId, s_nativeFallback, CardScopeKey);
            b.RegisterWebFragment(in frag, s_webFragment);
            card.ChildContent = frag;
            b.RenderChild(card, cardId, paramsChanged: true);

            _ = b.OpenElement(
                WebNodeKind.Button,
                selfId.Value,
                ParentAfterKey,
                "d8a-btn"u8,
                ElementNode.SimpleEventSlot,
                InteractionFlags.Clickable,
                testId: "d8a-parent-after");
            b.Text(selfId.Value, 111u, ReadOnlySpan<byte>.Empty, "ParentAfter"u8);
            b.CloseElement();

            b.CloseElement();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (e.StableKey == ParentBeforeKey)
            {
                ParentBeforeClicks++;
            }
            else if (e.StableKey == ParentAfterKey)
            {
                ParentAfterClicks++;
            }
            else if (e.StableKey == FragBeforeResolvedKey)
            {
                FragBeforeClicks++;
            }
            else if (e.StableKey == FragAfterResolvedKey)
            {
                FragAfterClicks++;
            }
            else
            {
                return;
            }

            StateHasChanged();
        }
    }

    private sealed class DirectRegistryProbeRoot : RaviaComponent, IRaviaWebRenderable
    {
        private static readonly RenderFragmentDelegate s_leakCanvasFragment = static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
        {
            Style canvasStyle = Style.Default with
            {
                Width = Dimension.Px(64f),
                Height = Dimension.Px(48f),
            };
            // Intentionally leave CanvasScope undisposed so ActiveCanvasScopeSeq stays non-zero.
            CanvasScope leaked = fb.Canvas(in canvasStyle, InteractionMode.None, key: 501u);
            leaked.FillRect(0f, 0f, 20f, 20f, ColorToken.FromRgba(239, 68, 68, 255));
        };

        public WebCameraAdapterRegistry? DirectRegistry { get; set; }

        public bool MountPrimaryCamera { get; set; }

        public CameraView? PrimaryCamera { get; private set; }

        public ComponentId PrimaryCameraId { get; private set; }

        public bool InvokeDirectWithOverride { get; set; }

        public CameraView? DirectOverrideView { get; set; }

        public ComponentId DirectOverrideId { get; set; }

        public bool OpenLeakedCanvasBeforeCamera { get; set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = selfId;
            _ = b.Box(Style.Default, b.OwnerId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            _ = b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "d8a-probe"u8);

            if (OpenLeakedCanvasBeforeCamera)
            {
                var leakFrag = new RenderFragment(this, selfId, s_leakCanvasFragment);
                b.RenderFragmentIntoScratch(in leakFrag, out FrameArena? _, out uint _, out uint _);
            }

            if (MountPrimaryCamera)
            {
                if (!b.TryGetChild(selfId, 1u, 1u, out CameraView? cam, out ComponentId camId))
                {
                    cam = new CameraView();
                    camId = b.MountChild(selfId, 1u, 1u, cam);
                }

                PrimaryCamera = cam;
                PrimaryCameraId = camId;
                cam.Active = true;
                b.RenderChild(cam, camId, paramsChanged: true);
            }

            if (InvokeDirectWithOverride && DirectRegistry is not null && DirectOverrideView is not null)
            {
                DirectRegistry.RenderCameraView(DirectOverrideView, ref b, DirectOverrideId);
            }

            b.CloseElement();
        }
    }

    private sealed class ThrowingCameraService(BrowserCameraService inner) : ICameraService
    {
        public bool ThrowOnCreateSession { get; set; }

        public bool IsSupported => inner.IsSupported;

        public IReadOnlyList<CameraDeviceInfo> GetAvailableDevices() => inner.GetAvailableDevices();

        public ICameraSession CreateSession(CameraOptions options, IExternalTextureHost? externalTextures = null)
        {
            if (ThrowOnCreateSession)
            {
                throw new InvalidOperationException("Simulated Frame-1 CreateSession failure");
            }

            return inner.CreateSession(options, externalTextures);
        }
    }

    private sealed class Tier1ThrowAndMultiCameraRoot : RaviaComponent, IRaviaWebRenderable
    {
        public const uint TrailingButtonKey = 77u;

        private static readonly RenderFragmentDelegate s_postCatchProbe = static (object owner, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
            ((Tier1ThrowAndMultiCameraRoot)owner).PostCatchOwner = fb.OwnerId;

        private static readonly RaviaCallbackDelegate<CameraState> s_onStateChanged = static (object owner, CameraState state) =>
        {
            var root = (Tier1ThrowAndMultiCameraRoot)owner;
            root.ObservedStates.Add(state);
            if (root.ThrowOnStateChanged)
            {
                throw new InvalidOperationException("Frame-2 OnStateChanged boom");
            }
        };

        private readonly RaviaCallback<CameraState> _stateCallback;

        public Tier1ThrowAndMultiCameraRoot()
        {
            _stateCallback = new RaviaCallback<CameraState>(this, s_onStateChanged);
        }

        public bool MountCam1 { get; set; } = true;

        public bool MountCam2 { get; set; }

        public bool CatchCameraThrows { get; set; }

        public bool ThrowOnStateChanged { get; set; }

        public CameraView? Cam1 { get; private set; }

        public ComponentId Cam1Id { get; private set; }

        public CameraView? Cam2 { get; private set; }

        public ComponentId Cam2Id { get; private set; }

        public Exception? CaughtException { get; private set; }

        public ComponentId PostCatchOwner { get; private set; }

        public int TrailingClicks { get; private set; }

        public List<CameraState> ObservedStates { get; } = [];

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = selfId;
            _ = b.Box(Style.Default, b.OwnerId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            CaughtException = null;
            _ = b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "d8a-multi"u8);

            if (MountCam1)
            {
                if (!b.TryGetChild(selfId, 1u, 1u, out CameraView? cam1, out ComponentId cam1Id))
                {
                    cam1 = new CameraView();
                    cam1Id = b.MountChild(selfId, 1u, 1u, cam1);
                }

                Cam1 = cam1;
                Cam1Id = cam1Id;
                cam1.Active = true;
                cam1.OnStateChanged = _stateCallback;

                if (CatchCameraThrows)
                {
                    try
                    {
                        b.RenderChild(cam1, cam1Id, paramsChanged: true);
                    }
                    catch (InvalidOperationException ex)
                    {
                        CaughtException = ex;
                    }
                }
                else
                {
                    b.RenderChild(cam1, cam1Id, paramsChanged: true);
                }
            }

            if (MountCam2)
            {
                if (!b.TryGetChild(selfId, 1u, 2u, out CameraView? cam2, out ComponentId cam2Id))
                {
                    cam2 = new CameraView();
                    cam2Id = b.MountChild(selfId, 1u, 2u, cam2);
                }

                Cam2 = cam2;
                Cam2Id = cam2Id;
                cam2.Active = true;
                b.RenderChild(cam2, cam2Id, paramsChanged: true);
            }

            var probe = new RenderFragment(this, selfId, s_postCatchProbe);
            b.RenderFragmentIntoScratch(in probe, out FrameArena? _, out uint _, out uint _);

            _ = b.OpenElement(
                WebNodeKind.Button,
                selfId.Value,
                TrailingButtonKey,
                "d8a-btn"u8,
                ElementNode.SimpleEventSlot,
                InteractionFlags.Clickable,
                testId: "d8a-trailing-btn");
            b.Text(selfId.Value, 90u, ReadOnlySpan<byte>.Empty, "Trailing"u8);
            b.CloseElement();

            b.CloseElement();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click && e.StableKey == TrailingButtonKey)
            {
                TrailingClicks++;
                StateHasChanged();
            }
        }
    }

    // D8a-MF1: CameraView nested inside a parent/card RenderFragment in RaviaWebHost.
    [Fact]
    public void D8a_MF1_CameraViewNestedInParentCardFragment_SwitchesAndRestoresOwner_RoutesSurroundingButtons()
    {
        var bridge = new RaviaBridgeServices();
        var dom = new InMemoryWebDomBackend();
        using var interop = new InMemoryWebCameraInterop();
        using var host = new RaviaWebHost(dom, bridge);
        host.UpdateViewport(640f, 480f);
        host.UseWebCamera(interop: interop);

        using var registry = new WebCameraAdapterRegistry(host);
        host.RegisterAdapter<CameraView>(registry.RenderCameraView);

        var root = new FragmentWithNestedCameraRoot();
        ComponentId rootId = host.MountRoot(root, "app");

        Assert.NotNull(root.Card);
        Assert.NotNull(root.LastCameraView);
        Assert.True(root.LastCameraId.IsValid);
        Assert.Equal(root.LastCameraId, root.LastCameraView!.Id);
        Assert.Equal(1, registry.MountedViewCount);
        Assert.Equal(1, interop.ActiveSessionCount);
        Assert.Equal(1, interop.AttachedPreviewCount);

        BrowserCameraSession session = Assert.IsType<BrowserCameraSession>(root.LastCameraView.Session);
        (uint ComponentId, uint SurfaceKey)? attached = interop.GetAttachedPreview(session.SessionId);
        Assert.True(attached.HasValue);
        Assert.Equal(root.LastCameraId.Value, attached!.Value.ComponentId);

        // Owner & scope verified before/after CameraView inside both fragment and enclosing card.
        Assert.Equal(root.Card!.Id, root.Card.OwnerBeforeChildContent);
        Assert.Equal(0u, root.Card.ScopeBeforeChildContent);
        Assert.Equal(rootId, root.OwnerInFragmentAfterCamera);
        Assert.Equal(FragmentWithNestedCameraRoot.CardScopeKey, root.ScopeInFragmentAfterCamera);
        Assert.Equal(root.Card.Id, root.Card.OwnerAfterChildContent);
        Assert.Equal(0u, root.Card.ScopeAfterChildContent);

        string html = dom.RenderHtmlSnapshot();
        Assert.Contains("<video", html, StringComparison.Ordinal);
        Assert.DoesNotContain("src=\"http", html, StringComparison.Ordinal);

        // Verify all 6 surrounding buttons retain exact OwnerId & StableKey and dispatch strictly to their owners.
        AssertClickDispatches(dom, host, "d8a-parent-before", rootId.Value, FragmentWithNestedCameraRoot.ParentBeforeKey);
        Assert.Equal(1, root.ParentBeforeClicks);
        Assert.Equal(0, root.ParentAfterClicks);

        AssertClickDispatches(dom, host, "d8a-card-header", root.Card.Id.Value, FragmentCameraCard.HeaderKey);
        Assert.Equal(1, root.Card.HeaderClicks);
        Assert.Equal(0, root.Card.FooterClicks);

        AssertClickDispatches(dom, host, "d8a-frag-before", rootId.Value, FragmentWithNestedCameraRoot.FragBeforeResolvedKey);
        Assert.Equal(1, root.FragBeforeClicks);
        Assert.Equal(0, root.FragAfterClicks);

        AssertClickDispatches(dom, host, "d8a-frag-after", rootId.Value, FragmentWithNestedCameraRoot.FragAfterResolvedKey);
        Assert.Equal(1, root.FragAfterClicks);

        AssertClickDispatches(dom, host, "d8a-card-footer", root.Card.Id.Value, FragmentCameraCard.FooterKey);
        Assert.Equal(1, root.Card.FooterClicks);

        AssertClickDispatches(dom, host, "d8a-parent-after", rootId.Value, FragmentWithNestedCameraRoot.ParentAfterKey);
        Assert.Equal(1, root.ParentAfterClicks);

        // Unmounting CameraView sweeps MountedViewCount -> 0 and detaches preview DOM.
        root.MountCamera = false;
        root.TriggerRender();
        _ = host.RenderFrame();

        Assert.Equal(0, registry.MountedViewCount);
        Assert.Equal(0, interop.ActiveSessionCount);
        Assert.Equal(0, interop.AttachedPreviewCount);
    }

    // D8a-MF2: Frame-1 throw safety (invalid/unmounted selfId, active CanvasScope, CreateSession throw) & instance mismatch.
    [Fact]
    public void D8a_MF2_Frame1ThrowSafety_UnmountedSelfId_ActiveCanvasScope_CreateSessionThrow_AndInstanceMismatch()
    {
        // Part A: Invalid ComponentId.None and stale unmounted ComponentId fail fast with ArgumentException and leave MountedViewCount == 0.
        {
            var bridge = new RaviaBridgeServices();
            var dom = new InMemoryWebDomBackend();
            using var interop = new InMemoryWebCameraInterop();
            using var host = new RaviaWebHost(dom, bridge);
            host.UseWebCamera(interop: interop);
            using var registry = new WebCameraAdapterRegistry(host);
            host.RegisterAdapter<CameraView>(registry.RenderCameraView);

            var root = new DirectRegistryProbeRoot
            {
                DirectRegistry = registry,
                InvokeDirectWithOverride = true,
                DirectOverrideView = new CameraView(),
                DirectOverrideId = ComponentId.None,
            };

            _ = Assert.Throws<ArgumentException>(() => host.MountRoot(root, "app"));
            Assert.Equal(0, registry.MountedViewCount);
            Assert.Equal(0, interop.AttachedPreviewCount);

            // Mount a real CameraView, capture its ID, unmount it, then invoke RenderCameraView with that stale unmounted ID.
            root.InvokeDirectWithOverride = false;
            root.MountPrimaryCamera = true;
            root.TriggerRender();
            _ = host.RenderFrame();
            ComponentId staleId = root.PrimaryCameraId;
            CameraView staleView = Assert.IsType<CameraView>(root.PrimaryCamera);
            Assert.Equal(1, registry.MountedViewCount);

            root.MountPrimaryCamera = false;
            root.TriggerRender();
            _ = host.RenderFrame();
            Assert.False(host.Components.IsMounted(staleId));
            Assert.Equal(0, registry.MountedViewCount);

            root.InvokeDirectWithOverride = true;
            root.DirectOverrideView = staleView;
            root.DirectOverrideId = staleId;
            root.TriggerRender();
            _ = Assert.Throws<ArgumentException>(() => host.RenderFrame());
            Assert.Equal(0, registry.MountedViewCount);
            Assert.Equal(0, interop.AttachedPreviewCount);
        }

        // Part B: Active undisposed CanvasScope throws InvalidOperationException on Frame 1 with MountedViewCount == 0, then recovers.
        {
            var bridge = new RaviaBridgeServices();
            var dom = new InMemoryWebDomBackend();
            using var interop = new InMemoryWebCameraInterop();
            using var host = new RaviaWebHost(dom, bridge);
            host.UseWebCamera(interop: interop);
            using var registry = new WebCameraAdapterRegistry(host);
            host.RegisterAdapter<CameraView>(registry.RenderCameraView);

            var root = new DirectRegistryProbeRoot
            {
                OpenLeakedCanvasBeforeCamera = true,
                MountPrimaryCamera = true,
            };

            _ = Assert.Throws<InvalidOperationException>(() => host.MountRoot(root, "app"));
            Assert.Equal(0, registry.MountedViewCount);
            Assert.Equal(0, interop.AttachedPreviewCount);

            // Next healthy frame recovers cleanly.
            root.OpenLeakedCanvasBeforeCamera = false;
            root.TriggerRender();
            _ = host.RenderFrame();
            Assert.Equal(1, registry.MountedViewCount);
            Assert.Equal(1, interop.AttachedPreviewCount);
        }

        // Part C: Frame-1 ICameraService.CreateSession throw leaves MountedViewCount == 0 with zero BindPreviewDom, then recovers.
        {
            var bridge = new RaviaBridgeServices();
            var dom = new InMemoryWebDomBackend();
            using var interop = new InMemoryWebCameraInterop();
            using var innerService = new BrowserCameraService(interop);
            var throwingService = new ThrowingCameraService(innerService) { ThrowOnCreateSession = true };
            bridge.RegisterOrUpdateDefault<ICameraService>(throwingService, ownsLifetime: false);

            using var host = new RaviaWebHost(dom, bridge);
            using var registry = new WebCameraAdapterRegistry(host);
            host.RegisterAdapter<CameraView>(registry.RenderCameraView);

            var root = new DirectRegistryProbeRoot { MountPrimaryCamera = true };
            InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => host.MountRoot(root, "app"));
            Assert.Equal("Simulated Frame-1 CreateSession failure", ex.Message);
            Assert.Equal(0, registry.MountedViewCount);
            Assert.Equal(0, interop.ActiveSessionCount);
            Assert.Equal(0, interop.AttachedPreviewCount);

            // Recovery once CreateSession stops throwing.
            throwingService.ThrowOnCreateSession = false;
            root.TriggerRender();
            _ = host.RenderFrame();
            Assert.Equal(1, registry.MountedViewCount);
            Assert.Equal(1, interop.ActiveSessionCount);
            Assert.Equal(1, interop.AttachedPreviewCount);
        }

        // Part D: ReferenceEquals(mount.View, view) mismatch unbinds old session and replaces record cleanly.
        {
            var bridge = new RaviaBridgeServices();
            var dom = new InMemoryWebDomBackend();
            using var interop = new InMemoryWebCameraInterop();
            using var host = new RaviaWebHost(dom, bridge);
            host.UseWebCamera(interop: interop);
            using var registry = new WebCameraAdapterRegistry(host);
            host.RegisterAdapter<CameraView>(registry.RenderCameraView);

            var root = new DirectRegistryProbeRoot
            {
                DirectRegistry = registry,
                MountPrimaryCamera = true,
            };
            _ = host.MountRoot(root, "app");

            CameraView originalView = Assert.IsType<CameraView>(root.PrimaryCamera);
            ComponentId sharedId = root.PrimaryCameraId;
            BrowserCameraSession originalSession = Assert.IsType<BrowserCameraSession>(originalView.Session);
            Assert.Equal(1, registry.MountedViewCount);
            Assert.Equal(1, interop.AttachedPreviewCount);
            Assert.NotNull(interop.GetAttachedPreview(originalSession.SessionId));

            // Render a different CameraView instance under the same ComponentId directly into registry.
            // Keep MountPrimaryCamera true so sharedId remains mounted on host while replacementView renders under sharedId.
            var replacementView = new CameraView();
            root.MountPrimaryCamera = true;
            root.InvokeDirectWithOverride = true;
            root.DirectOverrideView = replacementView;
            root.DirectOverrideId = sharedId;
            root.TriggerRender();
            _ = host.RenderFrame();

            // Original view's preview MUST have been unbound when replacementView replaced the record under sharedId!
            Assert.Equal(1, registry.MountedViewCount);
            Assert.Null(interop.GetAttachedPreview(originalSession.SessionId));
            Assert.Equal(0, interop.AttachedPreviewCount);
            Assert.NotNull(replacementView.Session);
        }
    }

    // D8a-MF3: Frame-2 OnStateChanged throw under Tier-1 try/catch + uncaught RenderFrame() unwind,
    // multi-CameraView sibling unmount (2 -> 1 -> 0), and Clear()/remount sweep.
    [Fact]
    public void D8a_MF3_Frame2ThrowUnderTier1Catch_UncaughtUnwind_MultiCameraSiblingUnmount_AndClearRemountSweep()
    {
        // Part A: Tier-1 parent catches Frame-2 OnStateChanged throw -> RenderOwner restored, post-prune armed, unmount drops to 0.
        {
            var bridge = new RaviaBridgeServices();
            var dom = new InMemoryWebDomBackend();
            using var interop = new InMemoryWebCameraInterop();
            using var host = new RaviaWebHost(dom, bridge);
            host.UseWebCamera(interop: interop);
            using var registry = new WebCameraAdapterRegistry(host);
            host.RegisterAdapter<CameraView>(registry.RenderCameraView);

            var root = new Tier1ThrowAndMultiCameraRoot { MountCam1 = true, CatchCameraThrows = true };
            ComponentId rootId = host.MountRoot(root, "app");
            Assert.Equal(1, registry.MountedViewCount);
            Assert.Equal(1, interop.ActiveSessionCount);
            Assert.Equal(1, interop.AttachedPreviewCount);

            BrowserCameraSession session = Assert.IsType<BrowserCameraSession>(root.Cam1!.Session);
            root.ThrowOnStateChanged = true;
            interop.SimulateTrackEvent(session.SessionId, WebCameraEvents.TrackMuted);

            _ = host.RenderFrame();
            Assert.NotNull(root.CaughtException);
            Assert.Equal("Frame-2 OnStateChanged boom", root.CaughtException!.Message);
            Assert.Equal(rootId, root.PostCatchOwner);
            // Caught Frame-2 throw MUST unbind the preview DOM handle so removed <video> is not left dangling.
            Assert.Equal(0, interop.AttachedPreviewCount);

            // Trailing sibling button still routes clicks cleanly to root after caught camera throw.
            AssertClickDispatches(dom, host, "d8a-trailing-btn", rootId.Value, Tier1ThrowAndMultiCameraRoot.TrailingButtonKey);
            Assert.Equal(1, root.TrailingClicks);

            // Frame-3 recovery without unmounting (track unmuted -> Running) MUST re-attach preview DOM cleanly via BindPreviewDom.
            root.ThrowOnStateChanged = false;
            interop.SimulateTrackEvent(session.SessionId, WebCameraEvents.TrackUnmuted);
            root.TriggerRender();
            _ = host.RenderFrame();
            Assert.Null(root.CaughtException);
            Assert.Equal(1, registry.MountedViewCount);
            Assert.Equal(1, interop.AttachedPreviewCount);

            // Unmounting CameraView sweeps MountedViewCount -> 0 and detaches preview DOM.
            root.MountCam1 = false;
            root.TriggerRender();
            _ = host.RenderFrame();
            Assert.Equal(0, registry.MountedViewCount);
            Assert.Equal(0, interop.ActiveSessionCount);
            Assert.Equal(0, interop.AttachedPreviewCount);
        }

        // Part B: Uncaught Frame-2 OnStateChanged throw unwinds RenderFrame(), then recovers and unmounts cleanly.
        {
            var bridge = new RaviaBridgeServices();
            var dom = new InMemoryWebDomBackend();
            using var interop = new InMemoryWebCameraInterop();
            using var host = new RaviaWebHost(dom, bridge);
            host.UseWebCamera(interop: interop);
            using var registry = new WebCameraAdapterRegistry(host);
            host.RegisterAdapter<CameraView>(registry.RenderCameraView);

            var root = new Tier1ThrowAndMultiCameraRoot { MountCam1 = true, CatchCameraThrows = false };
            _ = host.MountRoot(root, "app");
            BrowserCameraSession session = Assert.IsType<BrowserCameraSession>(root.Cam1!.Session);

            root.ThrowOnStateChanged = true;
            interop.SimulateTrackEvent(session.SessionId, WebCameraEvents.TrackMuted);
            InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => host.RenderFrame());
            Assert.Equal("Frame-2 OnStateChanged boom", ex.Message);

            // Disarm and unmount -> MountedViewCount drops to 0 and preview DOM detaches.
            root.ThrowOnStateChanged = false;
            root.MountCam1 = false;
            root.TriggerRender();
            _ = host.RenderFrame();
            Assert.Equal(0, registry.MountedViewCount);
            Assert.Equal(0, interop.ActiveSessionCount);
            Assert.Equal(0, interop.AttachedPreviewCount);
        }

        // Part B2: Frame-2 ReconcileSession throws after disposing previous session -> BoundSession is unbound in catch & re-armed.
        {
            var bridge = new RaviaBridgeServices();
            var dom = new InMemoryWebDomBackend();
            using var interop = new InMemoryWebCameraInterop();
            using var innerService = new BrowserCameraService(interop);
            var throwingService = new ThrowingCameraService(innerService);
            bridge.RegisterOrUpdateDefault<ICameraService>(throwingService, ownsLifetime: false);

            using var host = new RaviaWebHost(dom, bridge);
            using var registry = new WebCameraAdapterRegistry(host);
            host.RegisterAdapter<CameraView>(registry.RenderCameraView);

            var root = new Tier1ThrowAndMultiCameraRoot { MountCam1 = true, CatchCameraThrows = false };
            _ = host.MountRoot(root, "app");
            Assert.Equal(1, registry.MountedViewCount);
            Assert.Equal(1, interop.AttachedPreviewCount);

            // Trigger session recreate on Frame 2 (Facing Back -> Front) while CreateSession throws after old session is disposed.
            throwingService.ThrowOnCreateSession = true;
            root.Cam1!.Facing = CameraFacing.Front;
            root.TriggerRender();
            InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => host.RenderFrame());
            Assert.Equal("Simulated Frame-1 CreateSession failure", ex.Message);
            Assert.Equal(0, interop.AttachedPreviewCount);

            // Recovery & unmount sweep drops MountedViewCount to 0.
            throwingService.ThrowOnCreateSession = false;
            root.MountCam1 = false;
            root.TriggerRender();
            _ = host.RenderFrame();
            Assert.Equal(0, registry.MountedViewCount);
            Assert.Equal(0, interop.ActiveSessionCount);
            Assert.Equal(0, interop.AttachedPreviewCount);
        }

        // Part C: Multi-CameraView sibling unmount (2 -> 1 -> 0) preserves surviving sibling preview DOM.
        {
            var bridge = new RaviaBridgeServices();
            var dom = new InMemoryWebDomBackend();
            using var interop = new InMemoryWebCameraInterop();
            using var host = new RaviaWebHost(dom, bridge);
            host.UseWebCamera(interop: interop);
            using var registry = new WebCameraAdapterRegistry(host);
            host.RegisterAdapter<CameraView>(registry.RenderCameraView);

            var root = new Tier1ThrowAndMultiCameraRoot { MountCam1 = true, MountCam2 = true };
            _ = host.MountRoot(root, "app");
            Assert.Equal(2, registry.MountedViewCount);
            Assert.Equal(2, interop.ActiveSessionCount);
            Assert.Equal(2, interop.AttachedPreviewCount);

            BrowserCameraSession session2 = Assert.IsType<BrowserCameraSession>(root.Cam2!.Session);

            // Unmount Cam1 only: 2 -> 1; Cam2 must remain mounted and attached.
            root.MountCam1 = false;
            root.TriggerRender();
            _ = host.RenderFrame();
            Assert.Equal(1, registry.MountedViewCount);
            Assert.Equal(1, interop.ActiveSessionCount);
            Assert.Equal(1, interop.AttachedPreviewCount);
            (uint ComponentId, uint SurfaceKey)? cam2Attached = interop.GetAttachedPreview(session2.SessionId);
            Assert.True(cam2Attached.HasValue);
            Assert.Equal(root.Cam2Id.Value, cam2Attached!.Value.ComponentId);

            // Unmount Cam2: 1 -> 0.
            root.MountCam2 = false;
            root.TriggerRender();
            _ = host.RenderFrame();
            Assert.Equal(0, registry.MountedViewCount);
            Assert.Equal(0, interop.ActiveSessionCount);
            Assert.Equal(0, interop.AttachedPreviewCount);
        }

        // Part D: Clear() + remount sweeps stale root records unconditionally and re-arms for new root.
        {
            var bridge = new RaviaBridgeServices();
            var dom = new InMemoryWebDomBackend();
            using var interop = new InMemoryWebCameraInterop();
            using var host = new RaviaWebHost(dom, bridge);
            host.UseWebCamera(interop: interop);
            using var registry = new WebCameraAdapterRegistry(host);
            host.RegisterAdapter<CameraView>(registry.RenderCameraView);

            var rootA = new Tier1ThrowAndMultiCameraRoot { MountCam1 = true };
            _ = host.MountRoot(rootA, "app");
            Assert.Equal(1, registry.MountedViewCount);
            Assert.Equal(1, interop.ActiveSessionCount);
            Assert.Equal(1, interop.AttachedPreviewCount);

            host.Components.Clear();
            var rootB = new Tier1ThrowAndMultiCameraRoot { MountCam1 = true };
            _ = host.MountRoot(rootB, "app");
            Assert.Equal(1, registry.MountedViewCount);
            Assert.Equal(1, interop.ActiveSessionCount);
            Assert.Equal(1, interop.AttachedPreviewCount);

            rootB.MountCam1 = false;
            rootB.TriggerRender();
            _ = host.RenderFrame();
            Assert.Equal(0, registry.MountedViewCount);
            Assert.Equal(0, interop.ActiveSessionCount);
            Assert.Equal(0, interop.AttachedPreviewCount);
        }
    }

    // D8a-MF7 (Web): 0 B steady-state GC for CameraView nested inside fragment under RaviaWebHost.
    [Fact]
    public void D8a_MF7_WebCameraAdapter_SteadyStateRenderAndDispatch_AllocatesZeroBytes()
    {
        var bridge = new RaviaBridgeServices();
        var dom = new InMemoryWebDomBackend();
        using var interop = new InMemoryWebCameraInterop();
        using var host = new RaviaWebHost(dom, bridge);
        host.UpdateViewport(640f, 480f);
        host.UseWebCamera(interop: interop);

        var root = new FragmentWithNestedCameraRoot();
        ComponentId rootId = host.MountRoot(root, "app");
        Assert.Equal(1, interop.ActiveSessionCount);
        Assert.Equal(1, interop.AttachedPreviewCount);

        var clickEv = new WebInputEvent(
            rootId.Value,
            FragmentWithNestedCameraRoot.FragBeforeResolvedKey,
            ElementNode.SimpleEventSlot,
            UiEventKind.Click);

        // Warm up caches, diff buffers, and post-prune callback scratch buffers.
        for (int i = 0; i < 6; i++)
        {
            Assert.True(host.DispatchWebEvent(in clickEv));
            _ = host.RenderFrame();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 15; i++)
        {
            Assert.True(host.DispatchWebEvent(in clickEv));
            _ = host.RenderFrame();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
        Assert.Equal(21, root.FragBeforeClicks);
    }

    // Regression test for Wave 8C review P2 #1:
    // TrackMuted throw -> recovery render while still Paused -> TrackUnmuted must re-attach the existing session's preview DOM.
    [Fact]
    public void D8a_Review_TrackMutedThrow_PausedRecoveryRender_ThenTrackUnmuted_ReattachesPreview()
    {
        var bridge = new RaviaBridgeServices();
        var dom = new InMemoryWebDomBackend();
        using var interop = new InMemoryWebCameraInterop();
        using var host = new RaviaWebHost(dom, bridge);
        host.UseWebCamera(interop: interop);
        using var registry = new WebCameraAdapterRegistry(host);
        host.RegisterAdapter<CameraView>(registry.RenderCameraView);

        var root = new Tier1ThrowAndMultiCameraRoot { MountCam1 = true, CatchCameraThrows = true };
        _ = host.MountRoot(root, "app");
        Assert.Equal(1, registry.MountedViewCount);
        Assert.Equal(1, interop.ActiveSessionCount);
        Assert.Equal(1, interop.AttachedPreviewCount);

        BrowserCameraSession session = Assert.IsType<BrowserCameraSession>(root.Cam1!.Session);
        (uint ComponentId, uint SurfaceKey)? initialBinding = interop.GetAttachedPreview(session.SessionId);
        Assert.NotNull(initialBinding);

        // Frame 2: TrackMuted -> Paused + throw in OnStateChanged detaches preview DOM.
        root.ThrowOnStateChanged = true;
        interop.SimulateTrackEvent(session.SessionId, WebCameraEvents.TrackMuted);
        Assert.Equal(CameraState.Paused, session.State);
        _ = host.RenderFrame();
        Assert.NotNull(root.CaughtException);
        Assert.Equal(0, interop.AttachedPreviewCount);

        // Frame 3: render succeeds while session is STILL Paused (records pending DOM binding without attaching yet).
        root.ThrowOnStateChanged = false;
        root.TriggerRender();
        _ = host.RenderFrame();
        Assert.Null(root.CaughtException);
        Assert.Equal(CameraState.Paused, session.State);
        Assert.Equal(0, interop.AttachedPreviewCount);

        // TrackUnmuted -> Running MUST restore preview DOM on the existing session (even before another render, and preserved on Frame 4).
        interop.SimulateTrackEvent(session.SessionId, WebCameraEvents.TrackUnmuted);
        Assert.Equal(CameraState.Running, session.State);
        Assert.Equal(1, interop.AttachedPreviewCount);
        Assert.Equal(initialBinding, interop.GetAttachedPreview(session.SessionId));

        root.TriggerRender();
        _ = host.RenderFrame();
        Assert.Same(session, root.Cam1.Session);
        Assert.Equal(1, interop.ActiveSessionCount);
        Assert.Equal(1, interop.AttachedPreviewCount);
        Assert.Equal(initialBinding, interop.GetAttachedPreview(session.SessionId));
    }

    // Regression test for Wave 8C Round 2 review P2 #1:
    // External browser-initiated StopSession (e.g. disposeAll()) clears _previewAttached so restarting the same
    // managed BrowserCameraSession re-attaches its preview DOM cleanly.
    [Fact]
    public async Task D8a_Review2_ExternalStopSession_ThenRestartManagedSession_ReattachesPreview()
    {
        var bridge = new RaviaBridgeServices();
        var dom = new InMemoryWebDomBackend();
        using var interop = new InMemoryWebCameraInterop();
        using var host = new RaviaWebHost(dom, bridge);
        host.UseWebCamera(interop: interop);
        using var registry = new WebCameraAdapterRegistry(host);
        host.RegisterAdapter<CameraView>(registry.RenderCameraView);

        var root = new Tier1ThrowAndMultiCameraRoot { MountCam1 = true };
        _ = host.MountRoot(root, "app");
        Assert.Equal(1, interop.ActiveSessionCount);
        Assert.Equal(1, interop.AttachedPreviewCount);

        BrowserCameraSession session = Assert.IsType<BrowserCameraSession>(root.Cam1!.Session);
        (uint ComponentId, uint SurfaceKey)? initialBinding = interop.GetAttachedPreview(session.SessionId);
        Assert.NotNull(initialBinding);

        // Simulate browser-side disposeAll()/stopSession() tearing down the session and emitting Idle.
        interop.StopSession(session.SessionId);
        Assert.Equal(CameraState.Idle, session.State);
        Assert.Equal(0, interop.ActiveSessionCount);
        Assert.Equal(0, interop.AttachedPreviewCount);

        // Restarting the same managed BrowserCameraSession MUST re-attach its bound preview DOM.
        await session.StartAsync();
        Assert.Equal(CameraState.Running, session.State);
        Assert.Equal(1, interop.ActiveSessionCount);
        Assert.Equal(1, interop.AttachedPreviewCount);
        Assert.Equal(initialBinding, interop.GetAttachedPreview(session.SessionId));
    }

    private static void AssertClickDispatches(
        InMemoryWebDomBackend dom,
        RaviaWebHost host,
        string testId,
        uint expectedCompId,
        uint expectedKey)
    {
        Assert.True(dom.TryFindNodeByTestId(testId, out uint compId, out uint stableKey, out ushort slotId));
        Assert.Equal(expectedCompId, compId);
        Assert.Equal(expectedKey, stableKey);
        Assert.Equal(ElementNode.SimpleEventSlot, slotId);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(compId, stableKey, slotId, UiEventKind.Click)));
    }
}
