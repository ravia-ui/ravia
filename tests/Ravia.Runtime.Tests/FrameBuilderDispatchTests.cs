using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Ravia.Bridge;
using Xunit;

namespace Ravia.Runtime.Tests;

public sealed class FrameBuilderDispatchTests
{
    [Fact]
    public void FirstFrameAfterCollectibleUnload_ReusesChildAndBindingsWithoutAllocating()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new Parent();
        ComponentId id = host.MountRoot(root);

        void Frame()
        {
            host.BeginRenderFrame();
            FrameBuilder builder = arena.BeginFrame(320f, 200f, 1f);
            builder.AttachContext(default, host);
            host.RenderRoot(ref builder, id);
            host.PruneUnvisitedChildren();
        }

        for (int i = 0; i < 5; i++)
        {
            Frame();
        }

        Child? original = root.Current;
        Assert.NotNull(original);
        // Even unloading an empty collectible context can invalidate CoreCLR's
        // generic virtual dispatch cache. Measure the first frame without rewarming.
        WeakReference context = UnloadCollectibleContext();
        for (int i = 0; i < 10 && context.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(context.IsAlive);
        long start = GC.GetAllocatedBytesForCurrentThread();
        Frame();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;

        Assert.Equal(0L, allocated);
        Assert.Same(original, root.Current);
        Assert.Equal(6, root.Value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference UnloadCollectibleContext()
    {
        var context = new AssemblyLoadContext(null, isCollectible: true);
        var reference = new WeakReference(context, trackResurrection: true);
        context.Unload();
        return reference;
    }

    [Fact]
    public void CustomHost_ForwardsGenericChildCascadeAndKeyedEventCalls()
    {
        using var arena = new FrameArena();
        var inner = new ComponentHost();
        var host = new ForwardingHost(inner);
        var parent = new Parent();
        ComponentId owner = inner.MountRoot(parent);
        inner.BeginRenderFrame();
        var child = new Child();
        ComponentId id = inner.MountChild(owner, 11u, 12u, child);

        inner.BeginRenderFrame();
        FrameBuilder builder = arena.BeginFrame(320f, 200f, 1f);
        builder.AttachContext(default, host);
        Assert.True(builder.TryGetChild(owner, 11u, 12u, out Child? found, out ComponentId foundId));
        Assert.Same(child, found);
        Assert.Equal(id, foundId);

        int value = 42;
        using (builder.PushCascadingValue(owner, 21u, 22u, in value, "count", isFixed: true))
        {
            Assert.Equal((owner, 21u, 22u, "count", true), host.LastPush);
            Assert.True(builder.TryReadCascadingValue("count", out int actual));
            Assert.Equal(value, actual);
        }

        Assert.False(inner.TryReadCascadingValue("count", out int _));
        builder.BindKeyedEvent(owner, 31u, 32, UiEventKind.Click, value,
            static (object target, int arg, in UiEvent e) => ((Parent)target).Clicked = arg);
        var click = new UiEvent(UiEventKind.Click, stableKey: 31u);
        Assert.True(inner.TryInvokeKeyedEvent(owner, parent, 32, in click));
        Assert.Equal(value, parent.Clicked);
    }

    private sealed class ForwardingHost(ComponentHost inner) : IComponentHost
    {
        public (ComponentId Owner, uint Site, uint Key, string? Name, bool Fixed) LastPush { get; private set; }

        public bool TryGetChild<TChild>(ComponentId parentId, uint callSiteId, uint stableKey,
            [NotNullWhen(true)] out TChild? child, out ComponentId childId) where TChild : RaviaComponent =>
            inner.TryGetChild(parentId, callSiteId, stableKey, out child, out childId);

        public CascadingValueScope<T> PushCascadingValue<T>(ComponentId ownerId, uint callSiteId,
            uint stableKey, in T value, string? name, bool isFixed)
        {
            LastPush = (ownerId, callSiteId, stableKey, name, isFixed);
            return inner.PushCascadingValue(ownerId, callSiteId, stableKey, in value, name, isFixed);
        }

        public bool TryReadCascadingValue<T>(string? name, out T value) =>
            inner.TryReadCascadingValue(name, out value);

        public void BindKeyedEvent<TArg>(ComponentId ownerId, uint stableKey, ushort slotId,
            UiEventKind kind, TArg arg, KeyedEventThunk<TArg> thunk) =>
            inner.BindKeyedEvent(ownerId, stableKey, slotId, kind, arg, thunk);

        public AnimationPool Animations => inner.Animations;
        public ScrollStateTable ScrollStates => inner.ScrollStates;
        public VirtualizeStateTable VirtualizeStates => inner.VirtualizeStates;
        public TextInputStateTable TextInputStates => inner.TextInputStates;
        public ImageSlotTable ImageSlots => inner.ImageSlots;
        public GpuViewportSlotTable ViewportSlots => inner.ViewportSlots;
        public VideoSlotTable VideoSlots => inner.VideoSlots;
        public NativeHostSlotTable NativeHostSlots => inner.NativeHostSlots;
        public AccessibilityMetadataTable AccessibilityMetadata => inner.AccessibilityMetadata;
        public ImageCacheManager? Images => inner.Images;
        public ITextMetricsProvider? TextMetrics => inner.TextMetrics;
        public IClipboard? Clipboard => inner.Clipboard;
        public IRaviaBridge Bridge => inner.Bridge;
        public uint CurrentFrame => inner.CurrentFrame;
        public void TrimImageCache(bool aggressive = false) => inner.TrimImageCache(aggressive);
        public void MarkComponentDirty(ComponentId id) => inner.MarkComponentDirty(id);
        public ComponentId MountChild(ComponentId parentId, uint callSiteId, uint stableKey, RaviaComponent instance) =>
            inner.MountChild(parentId, callSiteId, stableKey, instance);
        public void RenderChild(scoped ref FrameBuilder builder, RaviaComponent child, ComponentId childId,
            bool paramsChanged, bool forceRender = false) =>
            inner.RenderChild(ref builder, child, childId, paramsChanged, forceRender);
    }

    private sealed class Parent : RaviaComponent
    {
        public Child? Current { get; private set; }
        public int Value { get; private set; }
        public int Clicked { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId owner = b.OwnerId;
            if (!b.TryGetChild(owner, 1u, 0u, out Child? child, out ComponentId id))
            {
                child = new Child();
                id = b.MountChild(owner, 1u, 0u, child);
            }

            Current = child;
            int next = Value + 1;
            using var scope = b.PushCascadingValue(owner, 2u, 0u, in next);
            b.TryReadCascadingValue(null, out int value);
            Value = value;
            b.BindKeyedEvent(owner, 3u, 1, UiEventKind.Click, value, OnClick);
            b.RenderChild(child, id, paramsChanged: false);
        }

        private static void OnClick(object owner, int value, in UiEvent e) { }
    }

    private sealed class Child : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b) => b.Text(Style.Default, "Child"u8);
    }
}
