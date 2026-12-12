using Ravia.Bridge;
using Ravia.Maps;
using Ravia.Samples.M7d.Web;
using Ravia.Web.Bridges;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneBW3WebHostTests
{
    // Non-web-compiled native RaviaComponent exercising Tier-3 automatic FrameArena translation fallback.
    private sealed class NativeOnlyBadge : RaviaComponent
    {
        [CascadingParameter]
        public string? AccentLabel { get; set; }

        [Parameter]
        public RenderFragment ChildContent { get; set; }

        protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
        {
            if (b.TryReadCascadingValue(name: null, out string? next) && !string.Equals(next, AccentLabel, StringComparison.Ordinal))
            {
                AccentLabel = next;
                return true;
            }

            return false;
        }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            b.OpenRow(Style.Default, selfId.Value, 10u);
            b.Text(Style.Default, $"Badge:{AccentLabel ?? "none"}", selfId.Value, 11u);
            ChildContent.Invoke(ref b);
            b.CloseRow();
        }
    }

    // Web-compiled component exercising @bind-Value, keyed lambda, WebInterpolatedStringHandler,
    // CascadingValue, RenderFragment, and Tier-3 native-only child fallback.
    private sealed class InteractiveWebFixture : RaviaComponent, IRaviaWebRenderable
    {
        private static readonly KeyedEventThunk<int> s_selectThunk = static (owner, idx, in _) =>
            ((InteractiveWebFixture)owner).SelectRow(idx);

        private static readonly RenderFragmentDelegate s_childNativeThunk = static (object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey) =>
            b.Text(Style.Default, "SlotBody"u8, ownerId.Value, RaviaKeys.Combine(77u, scopeKey));

        private static readonly WebRenderFragmentDelegate s_childWebThunk = static (object owner, scoped ref WebTreeBuilder b, ComponentId ownerId, uint scopeKey) =>
            b.Text(ownerId.Value, RaviaKeys.Combine(77u, scopeKey), "text-sm"u8, "SlotBody"u8);

        public int Counter { get; private set; }
        public int SelectedRow { get; private set; } = -1;
        public string BoundText { get; private set; } = string.Empty;

        public void Increment()
        {
            Counter++;
            StateHasChanged();
        }

        private void SelectRow(int row)
        {
            SelectedRow = row;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            b.Text(Style.Default, $"Count={Counter}", selfId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "flex flex-col p-4 gap-3"u8);

            // Dynamic interpolated text via WebInterpolatedStringHandler (0 B GC).
            b.Text(selfId.Value, 2u, "font-bold"u8, $"Count: {Counter} / Row: {SelectedRow}");

            // @bind-Value TextInput wired to slot 1.
            b.TextInput(selfId.Value, 3u, "ravia-input p-2"u8, BoundText, "Enter note", isMultiLine: false, isPassword: false, isReadOnly: false, eventSlotId: 1, InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput);

            // Keyed lambda buttons wired to slot 2.
            for (int i = 0; i < 3; i++)
            {
                uint rowKey = RaviaKeys.Combine(100u, (uint)i);
                b.BindKeyedEvent(selfId, rowKey, 2, UiEventKind.Click, i, s_selectThunk);
                b.OpenElement(WebNodeKind.Button, selfId.Value, rowKey, "px-3 py-2"u8, eventSlotId: 2, InteractionFlags.Clickable);
                b.TextSpan(selfId.Value, RaviaKeys.Combine(200u, (uint)i), $"Row {i}");
                b.CloseElement();
            }

            // CascadingValue + Tier-3 native-only child with RenderFragment.
            string cascaded = "Pro";
            using var cv = b.PushCascadingValue(selfId, 1u, 0u, in cascaded);
            if (!b.TryGetChild<NativeOnlyBadge>(selfId, 1u, 0u, out NativeOnlyBadge? badge, out ComponentId badgeId))
            {
                badge = new NativeOnlyBadge();
                badgeId = b.MountChild(selfId, 1u, 0u, badge);
            }

            var frag = new RenderFragment(this, selfId, s_childNativeThunk, 0u);
            b.RegisterWebFragment(in frag, s_childWebThunk);
            bool changed = badge.ChildContent != frag;
            if (changed)
            {
                badge.ChildContent = frag;
            }

            b.RenderChild(badge, badgeId, changed, forceRender: true);
            b.CloseElement();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            switch (slotId)
            {
                case 1 when e.Kind == UiEventKind.Input:
                    BoundText = GetInputText(in e);
                    StateHasChanged();
                    break;
                case 2 when e.Kind == UiEventKind.Click:
                    _ = InvokeKeyedEvent(slotId, in e);
                    break;
            }
        }
    }

    [Fact]
    public void WebHost_SemanticHtml_BindInput_KeyedEvents_ZeroGc()
    {
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var fixture = new InteractiveWebFixture();
        ComponentId rootId = host.MountRoot(fixture, "app");

        string html = backend.RenderHtmlSnapshot();
        Assert.Contains("<span class=\"font-bold\">Count: 0 / Row: -1</span>", html, StringComparison.Ordinal);
        Assert.Contains("Badge:Pro", html, StringComparison.Ordinal);
        Assert.Contains("SlotBody", html, StringComparison.Ordinal);

        // @bind-Value sync via TextInputStates.SetTextUtf8.
        Assert.True(backend.TryFindFirstNode(WebNodeKind.TextInput, out uint inpComp, out uint inpKey, out ushort inpSlot));
        Assert.True(host.DispatchTextInputEvent(inpComp, inpKey, inpSlot, "Hello Web"u8));
        Assert.Equal("Hello Web", fixture.BoundText);
        int patchesAfterInput = host.RenderFrame();
        Assert.True(patchesAfterInput > 0);
        Assert.Contains("value=\"Hello Web\"", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        // Keyed lambda click on Row 2.
        Assert.True(backend.TryFindNodeByText(WebNodeKind.Button, "Row 2", out uint btnComp, out uint btnKey, out ushort btnSlot));
        Assert.True(host.DispatchWebEvent(new WebInputEvent(btnComp, btnKey, btnSlot, UiEventKind.Click)));
        Assert.Equal(2, fixture.SelectedRow);
        int patchesAfterClick = host.RenderFrame();
        Assert.Equal(1, patchesAfterClick); // Only the counter text span patched!
        Assert.Contains("Count: 0 / Row: 2", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        // Warmup then verify 0 B steady-state GC even when counter text updates every frame!
        for (int i = 0; i < 4; i++)
        {
            fixture.Increment();
            _ = host.RenderFrame();
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 30; i++)
        {
            fixture.Increment();
            _ = host.RenderFrame();
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        Assert.Equal(0L, gcDelta);
        Assert.True(rootId.IsValid);
    }

    [Fact]
    public void WebHost_PopoverCssAnchor_VideoHtml5_MapLibreDeclarativeSync()
    {
        var interop = new InMemoryBrowserInteropBridge();
        using var services = new RaviaBridgeServices();
        services.RegisterBrowserBridges(interop);

        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend, services);
        RaviaWebMediaAdapters.Register(host);

        var app = new WebShowcaseApp();
        host.MountRoot(app, "app");

        string html = backend.RenderHtmlSnapshot();
        // Tooltip back-patches parent anchor-name and uses CSS Anchor Positioning without JS layout polling.
        Assert.Contains("anchor-name:--ravia-a-", html, StringComparison.Ordinal);
        Assert.Contains("role=\"tooltip\"", html, StringComparison.Ordinal);
        Assert.Contains("position-anchor:--ravia-a-", html, StringComparison.Ordinal);
        Assert.Contains("position-area:bottom span-right", html, StringComparison.Ordinal);

        // Video emits semantic HTML5 <video controls src="media/demo.mp4">.
        Assert.Contains("<video ", html, StringComparison.Ordinal);
        Assert.Contains("src=\"media/demo.mp4\"", html, StringComparison.Ordinal);
        Assert.Contains("controls", html, StringComparison.Ordinal);

        // MapView emits SyncMap once on mount with Warsaw HQ marker.
        Assert.Equal(1, backend.SyncMapCount);
        Assert.Contains("Warsaw HQ", html, StringComparison.Ordinal);

        // Clicking the unrelated counter button MUST NOT re-emit SyncMap (declarative hash unchanged!).
        Assert.True(backend.TryFindNodeByText(WebNodeKind.Button, "Clicks:", out uint cComp, out uint cKey, out ushort cSlot));
        host.DispatchWebEvent(new WebInputEvent(cComp, cKey, cSlot, UiEventKind.Click));
        _ = host.RenderFrame();
        Assert.Equal(1, backend.SyncMapCount);

        // Toggling Popover emits anchored popover="manual" with CSS Anchor Positioning.
        Assert.True(backend.TryFindNodeByText(WebNodeKind.Button, "Toggle Popover", out uint pComp, out uint pKey, out ushort pSlot));
        host.DispatchWebEvent(new WebInputEvent(pComp, pKey, pSlot, UiEventKind.Click));
        _ = host.RenderFrame();
        string htmlWithPopover = backend.RenderHtmlSnapshot();
        Assert.Contains("popover=\"manual\"", htmlWithPopover, StringComparison.Ordinal);
        Assert.Contains("Anchored popover", htmlWithPopover, StringComparison.Ordinal);

        // Moving the MapController camera emits exactly one new SyncMap patch!
        app.MapController.SetView(new GeoPoint(50.0647, 19.9450), zoom: 12.0);
        host.Components.MarkComponentDirty(host.Components.RootId);
        _ = host.RenderFrame();
        Assert.Equal(2, backend.SyncMapCount);
    }

    [Fact]
    public async Task WebHosts_DemandDriven_ZeroIdleCpu_And_HotReloadCleanup()
    {
        // 1. RaviaWebHost idle CPU & Hot Reload lifecycle
        using var domBackend = new InMemoryWebDomBackend();
        int htmlWakeups = 0;
        var htmlHost = new RaviaWebHost(domBackend);
        htmlHost.SetWakeupCallback(() => htmlWakeups++);
        htmlHost.MountRoot(new InteractiveWebFixture(), "app");

        Assert.False(htmlHost.NeedsFrame);
        int batchesBefore = domBackend.TotalPatchBatches;
        Assert.Equal(0, htmlHost.RenderFrame());
        Assert.Equal(0, htmlHost.RenderFrame());
        Assert.Equal(batchesBefore, domBackend.TotalPatchBatches);

        // Hot Reload notification marks host dirty and fires wakeup callback.
        RaviaHotReloadRegistry.NotifyHotReload([typeof(InteractiveWebFixture)]);
        Assert.True(htmlWakeups >= 1);
        Assert.True(htmlHost.NeedsFrame);
        _ = htmlHost.RenderFrame();
        Assert.False(htmlHost.NeedsFrame);

        // Dispose unregisters cleanly from RaviaHotReloadRegistry (no wakeup after Dispose).
        int wakeupsBeforeDispose = htmlWakeups;
        htmlHost.Dispose();
        RaviaHotReloadRegistry.NotifyHotReload([typeof(InteractiveWebFixture)]);
        Assert.Equal(wakeupsBeforeDispose, htmlWakeups);

        // 2. RaviaWebGpuHost idle CPU & Hot Reload lifecycle
        using var gpuBackend = new MockWebGpuBackend();
        int gpuWakeups = 0;
        var gpuHost = new RaviaWebGpuHost(gpuBackend);
        gpuHost.SetWakeupCallback(() => gpuWakeups++);
        await gpuHost.InitializeAsync("canvas", 800f, 600f, 2f);
        gpuHost.MountRoot(new InteractiveWebFixture());

        Assert.False(gpuHost.NeedsFrame);
        int framesBefore = gpuBackend.SubmittedFrameCount;
        Assert.False(gpuHost.RenderFrame());
        Assert.False(gpuHost.RenderFrame());
        Assert.Equal(framesBefore, gpuBackend.SubmittedFrameCount);

        RaviaHotReloadRegistry.NotifyHotReload([typeof(InteractiveWebFixture)]);
        Assert.True(gpuWakeups >= 1);
        Assert.True(gpuHost.NeedsFrame);
        Assert.True(gpuHost.RenderFrame());
        Assert.False(gpuHost.NeedsFrame);

        int gpuWakeupsBeforeDispose = gpuWakeups;
        gpuHost.Dispose();
        RaviaHotReloadRegistry.NotifyHotReload([typeof(InteractiveWebFixture)]);
        Assert.Equal(gpuWakeupsBeforeDispose, gpuWakeups);
    }

    [Fact]
    public void Web_ZeroTrimAotWarnings_CA1416Clean_And_ZeroIjsRuntime()
    {
        // Verify Ravia.Web, Ravia.WebGpu, and Ravia.Samples.M7d.Web assemblies have ZERO references to IJSRuntime or Microsoft.JSInterop.
        var assemblies = new[]
        {
            typeof(RaviaWebHost).Assembly,
            typeof(RaviaWebGpuHost).Assembly,
            typeof(WebShowcaseApp).Assembly,
        };

        foreach (System.Reflection.Assembly asm in assemblies)
        {
            foreach (System.Reflection.AssemblyName refAsm in asm.GetReferencedAssemblies())
            {
                Assert.DoesNotContain("JSInterop", refAsm.Name ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            }
        }

        // Verify browser interop types carry [SupportedOSPlatform("browser")] so desktop/mobile NativeAOT stays CA1416-clean.
        var browserTypes = new[]
        {
            typeof(BrowserWebDomBackend),
            typeof(BrowserJsInteropBridge),
            typeof(BrowserWebGpuBackend),
        };

        foreach (Type t in browserTypes)
        {
            var attrs = t.GetCustomAttributes(typeof(System.Runtime.Versioning.SupportedOSPlatformAttribute), inherit: false)
                .Cast<System.Runtime.Versioning.SupportedOSPlatformAttribute>()
                .ToArray();
            Assert.Contains(attrs, static a => string.Equals(a.PlatformName, "browser", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task M7dWeb_Showcase_SelfCheck_RunsBothHtmlAndWebGpu()
    {
        int exitCode = await Program.RunSelfCheckAsync();
        Assert.Equal(0, exitCode);
    }

    // --- Round-1 Regression Tests ---

    private sealed class BoolAndNullableInterpComponent : RaviaComponent, IRaviaWebRenderable
    {
        public bool Active { get; set; }
        public int? OptionalCount { get; set; } = 7;

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId) =>
            b.Text(Style.Default, "stub"u8, selfId.Value, 1u);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, $"flex flex-col {(Active ? "bg-accent" : "bg-surface")}");
            b.Text(selfId.Value, 2u, "text-sm"u8, $"Active={Active}, Opt={OptionalCount}");
            b.CloseElement();
        }
    }

    [Fact]
    public void WebHost_InterpolatedBoolNullableAndDynamicClass_ZeroGc_And_ExactSlice()
    {
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var comp = new BoolAndNullableInterpComponent();
        ComponentId rootId = host.MountRoot(comp, "app");

        Assert.Contains("<span class=\"text-sm\">Active=False, Opt=7</span>", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        for (int i = 0; i < 4; i++)
        {
            comp.Active = !comp.Active;
            comp.OptionalCount = i % 2 == 0 ? i : null;
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            comp.Active = !comp.Active;
            comp.OptionalCount = i % 2 == 0 ? i : null;
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        Assert.Equal(0L, gcDelta);
    }

    private sealed class MultiRootNativeComponent : RaviaComponent
    {
        [Parameter]
        public string Label { get; set; } = string.Empty;

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            b.Text(Style.Default, $"First:{Label}", selfId.Value, 1u);
            b.Text(Style.Default, $"Second:{Label}", selfId.Value, 2u);
        }
    }

    private sealed class MultiFallbackHostComponent : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId selfId) =>
            b.Box(Style.Default, selfId.Value, 1u);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "flex flex-col"u8);

            if (!b.TryGetChild<MultiRootNativeComponent>(selfId, 1u, 0u, out MultiRootNativeComponent? c1, out ComponentId id1))
            {
                c1 = new MultiRootNativeComponent { Label = "A" };
                id1 = b.MountChild(selfId, 1u, 0u, c1);
            }

            b.RenderChild(c1, id1, false, forceRender: true);

            if (!b.TryGetChild<MultiRootNativeComponent>(selfId, 2u, 0u, out MultiRootNativeComponent? c2, out ComponentId id2))
            {
                c2 = new MultiRootNativeComponent { Label = "B" };
                id2 = b.MountChild(selfId, 2u, 0u, c2);
            }

            b.RenderChild(c2, id2, false, forceRender: true);
            b.CloseElement();
        }
    }

    [Fact]
    public void WebHost_MultipleTier3FallbackChildren_And_MultiRootSubtrees_AllRender()
    {
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        host.MountRoot(new MultiFallbackHostComponent(), "app");

        string html = backend.RenderHtmlSnapshot();
        Assert.Contains("First:A", html, StringComparison.Ordinal);
        Assert.Contains("Second:A", html, StringComparison.Ordinal);
        Assert.Contains("First:B", html, StringComparison.Ordinal);
        Assert.Contains("Second:B", html, StringComparison.Ordinal);
    }

    private sealed class SpringAnimatedComponent : RaviaComponent, IRaviaWebRenderable
    {
        public float Target { get; private set; }
        public float CurrentValue { get; private set; }

        public void TriggerSpring(float target)
        {
            Target = target;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            SpringConfig cfg = SpringConfig.Default;
            CurrentValue = b.UseSpring(selfId, 1u, Target, in cfg);
            b.OpenCol(Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(60f) }, selfId.Value, 1u);
            b.Text(Style.Default, $"V:{(int)CurrentValue}", selfId.Value, 2u);
            b.CloseCol();
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            CurrentValue = b.UseSpring(selfId, 1u, Target);
            b.Text(selfId.Value, 1u, "font-bold"u8, $"V:{(int)CurrentValue}");
        }
    }

    [Fact]
    public async Task WebHosts_ActiveSpringAnimation_StepsToConvergence_UntilIdle()
    {
        // 1. RaviaWebHost
        using var domBackend = new InMemoryWebDomBackend();
        using var htmlHost = new RaviaWebHost(domBackend);
        var htmlComp = new SpringAnimatedComponent();
        htmlHost.MountRoot(htmlComp, "app");
        htmlComp.TriggerSpring(100f);
        Assert.True(htmlHost.NeedsFrame);

        int htmlSteps = 0;
        while (htmlHost.NeedsFrame && htmlSteps < 300)
        {
            _ = htmlHost.RenderFrame(1f / 60f);
            htmlSteps++;
        }

        Assert.False(htmlHost.NeedsFrame);
        Assert.True(htmlSteps > 1 && htmlSteps < 300);
        Assert.InRange(htmlComp.CurrentValue, 99f, 101f);

        // 2. RaviaWebGpuHost
        using var gpuBackend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(gpuBackend);
        await gpuHost.InitializeAsync("canvas", 400f, 300f, 1f);
        var gpuComp = new SpringAnimatedComponent();
        gpuHost.MountRoot(gpuComp);
        gpuComp.TriggerSpring(100f);
        Assert.True(gpuHost.NeedsFrame);

        int gpuSteps = 0;
        while (gpuHost.NeedsFrame && gpuSteps < 300)
        {
            _ = gpuHost.RenderFrame(1f / 60f);
            gpuSteps++;
        }

        Assert.False(gpuHost.NeedsFrame);
        Assert.True(gpuSteps > 1 && gpuSteps < 300);
        Assert.InRange(gpuComp.CurrentValue, 99f, 101f);
    }

    private sealed class OrderedListAndAttrsComponent : RaviaComponent, IRaviaWebRenderable
    {
        public int[] Order { get; set; } = [2, 3];
        public bool InsertFirst { get; set; }
        public string ImgSrc { get; set; } = "a.png";
        public string ImgAlt { get; set; } = "AltA";
        public RaviaIcon CurrentIcon { get; set; } = RaviaIcon.Search;
        public string TestTag { get; set; } = "tag-a";
        public ushort SlotId { get; set; } = 1;
        public int Counter { get; set; }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId) =>
            b.Box(Style.Default, selfId.Value, 1u);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "flex flex-col"u8);

            if (InsertFirst)
            {
                b.Text(selfId.Value, 10u, "item"u8, "Item-0"u8);
            }

            for (int i = 0; i < Order.Length; i++)
            {
                int id = Order[i];
                uint key = RaviaKeys.Combine(100u, (uint)id);
                b.Text(selfId.Value, key, "item"u8, $"Item-{id}");
            }

            b.Image(selfId.Value, 200u, "img"u8, ImgSrc, ImgAlt);
            b.Icon(selfId.Value, 201u, "ico"u8, CurrentIcon);
            b.Text(selfId.Value, 202u, "lbl"u8, $"Tick:{Counter}", eventSlotId: SlotId, testId: TestTag);
            b.CloseElement();
        }
    }

    [Fact]
    public void WebHost_SiblingInsertBefore_ReorderMove_Attrs_And_SlabCompaction_ZeroGc()
    {
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var comp = new OrderedListAndAttrsComponent();
        ComponentId rootId = host.MountRoot(comp, "app");

        string h0 = backend.RenderHtmlSnapshot();
        Assert.True(h0.IndexOf("Item-2", StringComparison.Ordinal) < h0.IndexOf("Item-3", StringComparison.Ordinal));
        Assert.Contains("src=\"a.png\"", h0, StringComparison.Ordinal);
        Assert.Contains("alt=\"AltA\"", h0, StringComparison.Ordinal);
        Assert.Contains($"data-ravia-icon=\"{(ushort)RaviaIcon.Search}\"", h0, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"tag-a\"", h0, StringComparison.Ordinal);

        // Insert sibling before existing siblings.
        comp.InsertFirst = true;
        host.Components.MarkComponentDirty(rootId);
        _ = host.RenderFrame();
        string h1 = backend.RenderHtmlSnapshot();
        int idx0 = h1.IndexOf("Item-0", StringComparison.Ordinal);
        int idx2 = h1.IndexOf("Item-2", StringComparison.Ordinal);
        int idx3 = h1.IndexOf("Item-3", StringComparison.Ordinal);
        Assert.True(idx0 >= 0 && idx0 < idx2 && idx2 < idx3);

        // Reorder keyed siblings ([2, 3] -> [3, 2]) + update Image, Icon, TestId, EventSlotId.
        comp.Order = [3, 2];
        comp.ImgSrc = "b.png";
        comp.ImgAlt = "AltB";
        comp.CurrentIcon = RaviaIcon.Check;
        comp.TestTag = "tag-b";
        comp.SlotId = 5;
        host.Components.MarkComponentDirty(rootId);
        _ = host.RenderFrame();
        string h2 = backend.RenderHtmlSnapshot();
        int rIdx0 = h2.IndexOf("Item-0", StringComparison.Ordinal);
        int rIdx3 = h2.IndexOf("Item-3", StringComparison.Ordinal);
        int rIdx2 = h2.IndexOf("Item-2", StringComparison.Ordinal);
        Assert.True(rIdx0 >= 0 && rIdx0 < rIdx3 && rIdx3 < rIdx2);
        Assert.Contains("src=\"b.png\"", h2, StringComparison.Ordinal);
        Assert.Contains("alt=\"AltB\"", h2, StringComparison.Ordinal);
        Assert.Contains($"data-ravia-icon=\"{(ushort)RaviaIcon.Check}\"", h2, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"tag-b\"", h2, StringComparison.Ordinal);

        // Drive enough updates to trigger InMemoryWebDomBackend dual-slab compaction at 0 B steady-state GC.
        for (int i = 0; i < 4; i++)
        {
            comp.Counter++;
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 40; i++)
        {
            comp.Counter++;
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        Assert.Equal(0L, gcDelta);
    }

    private sealed class AnchoredChildComponent : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId selfId) =>
            b.Box(Style.Default, selfId.Value, 1u);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Box, selfId.Value, 1u, "relative"u8);
            b.OpenOverlay(WebNodeKind.Tooltip, selfId.Value, 2u, "ravia-tooltip"u8, OverlayPlacement.TopCenter, 4, isOpen: true, isTooltip: true);
            b.Text(selfId.Value, 3u, "text-xs"u8, "Tip"u8);
            b.CloseOverlay();
            b.CloseElement();
        }
    }

    private sealed class DualAnchoredParent : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId selfId) =>
            b.Box(Style.Default, selfId.Value, 1u);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Row, selfId.Value, 1u, "flex flex-row"u8);
            for (uint cs = 1u; cs <= 2u; cs++)
            {
                if (!b.TryGetChild<AnchoredChildComponent>(selfId, cs, 0u, out AnchoredChildComponent? c, out ComponentId cid))
                {
                    c = new AnchoredChildComponent();
                    cid = b.MountChild(selfId, cs, 0u, c);
                }

                b.RenderChild(c, cid, false, forceRender: true);
            }

            b.CloseElement();
        }
    }

    [Fact]
    public void WebHost_OverlayAnchorNames_AreUniqueAcrossMountedComponents()
    {
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        host.MountRoot(new DualAnchoredParent(), "app");

        string html = backend.RenderHtmlSnapshot();
        var matches = System.Text.RegularExpressions.Regex.Matches(html, @"anchor-name:--ravia-a-\d+;");
        Assert.Equal(2, matches.Count);
        Assert.NotEqual(matches[0].Value, matches[1].Value);
    }

    private sealed class MapChildTextHostComponent : RaviaComponent, IRaviaWebRenderable
    {
        private static readonly RenderFragmentDelegate s_markerTextNative = static (object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey) =>
            b.Text(Style.Default, "Krakow\nOffice"u8, ownerId.Value, RaviaKeys.Combine(55u, scopeKey));

        private static readonly RenderFragmentDelegate s_mapChildNative = static (object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey) =>
            b.Box(Style.Default, ownerId.Value, scopeKey);

        private static readonly WebRenderFragmentDelegate s_mapChildWeb = static (object owner, scoped ref WebTreeBuilder b, ComponentId ownerId, uint scopeKey) =>
        {
            if (!b.TryGetChild<MapMarker>(ownerId, 1u, scopeKey, out MapMarker? marker, out ComponentId markerId))
            {
                marker = new MapMarker { Latitude = 50.0647, Longitude = 19.9450 };
                markerId = b.MountChild(ownerId, 1u, scopeKey, marker);
            }

            marker.ChildContent = new RenderFragment(owner, ownerId, s_markerTextNative, scopeKey);
            b.RenderChild(marker, markerId, false, forceRender: true);
        };

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId) =>
            b.Box(Style.Default, selfId.Value, 1u);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild<MapView>(selfId, 1u, 0u, out MapView? mv, out ComponentId mvId))
            {
                mv = new MapView();
                mvId = b.MountChild(selfId, 1u, 0u, mv);
            }

            var frag = new RenderFragment(this, selfId, s_mapChildNative, 0u);
            b.RegisterWebFragment(in frag, s_mapChildWeb);
            mv.ChildContent = frag;
            b.RenderChild(mv, mvId, false, forceRender: true);
        }
    }

    [Fact]
    public void WebHost_MapMarker_FallsBackToChildContentText_WhenAriaLabelIsNull()
    {
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        RaviaWebMediaAdapters.Register(host);

        ComponentId rootId = host.MountRoot(new MapChildTextHostComponent(), "app");
        string html = backend.RenderHtmlSnapshot();
        Assert.Contains("Krakow\\nOffice", html, StringComparison.Ordinal);

        for (int i = 0; i < 4; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore);
    }
}
