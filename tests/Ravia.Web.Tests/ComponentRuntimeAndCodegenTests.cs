using System.Text;
using Ravia.Tests.Components;
using Xunit;
using static Ravia.Tests.ComponentRuntimeAndCodegenTestsSupport;

namespace Ravia.Web.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class ComponentRuntimeAndCodegenTests
{
    [Fact]
    public void ComponentHost_KeysAndNullableUtf8Formatting_BehaveDeterministically()
    {
        // RaviaKeys non-zero & deterministic checks across overloads
        Assert.NotEqual(0u, RaviaKeys.Combine(1u, 0));
        Assert.NotEqual(0u, RaviaKeys.Combine(1u, 0u));
        Assert.NotEqual(0u, RaviaKeys.Combine(1u, 0L));
        Assert.NotEqual(0u, RaviaKeys.Combine(1u, 0UL));
        Assert.NotEqual(0u, RaviaKeys.Combine(1u, Guid.Empty));
        Assert.NotEqual(0u, RaviaKeys.Combine(1u, (string?)null));
        Assert.Equal(RaviaKeys.Combine(7u, "row-1"), RaviaKeys.Combine(7u, "row-1".AsSpan()));
        Assert.NotEqual(RaviaKeys.Combine(7u, "row-1"), RaviaKeys.Combine(7u, "row-2"));
        Assert.NotEqual(0u, RaviaKeys.Combine(7u, DayOfWeek.Monday));

        // ComponentId value semantics
        var id1 = new ComponentId(3, 2);
        var id2 = new ComponentId(3, 2);
        var id3 = new ComponentId(3, 3);
        Assert.True(id1.IsValid);
        Assert.Equal((ushort)3, id1.SlotIndex);
        Assert.Equal((ushort)2, id1.Generation);
        Assert.Equal(id1, id2);
        Assert.True(id1 == id2);
        Assert.True(id1 != id3);
        Assert.Equal(id1.GetHashCode(), id2.GetHashCode());
        Assert.Contains("3#2", id1.ToString());
        Assert.False(new ComponentId(0, 1).IsValid);
        Assert.Equal("ComponentId(None)", ComponentId.None.ToString());

        // InteractionSnapshot equality
        var s1 = new InteractionSnapshot(1, 2, 3, 4, 5, 6);
        var s2 = new InteractionSnapshot(1, 2, 3, 4, 5, 6);
        Assert.True(s1 == s2);
        Assert.False(s1 != s2);
        Assert.Equal(s1.GetHashCode(), s2.GetHashCode());
        Assert.True(s1.IsHovered(1, 2));
        Assert.True(s1.IsPressed(3, 4));
        Assert.True(s1.IsFocused(5, 6));
        Assert.False(s1.IsHovered(0, 2));

        // Nullable & bool / bool? ArenaInterpolatedStringHandler formatting
        using var arena = new FrameArena();
        int? nullNum = null;
        int? setNum = 42;
        bool? nullFlag = null;
        bool? trueFlag = true;
        FrameBuilder b = arena.BeginFrame(400f, 200f, 1f);
        b.OpenBox(Style.Default);
        uint tIdx = b.Text(Style.Default, $"Null='{nullNum}' Set={setNum} T={true} F={false} NB='{nullFlag}' TB={trueFlag}");
        b.CloseBox();

        string rendered = Encoding.UTF8.GetString(arena.GetNodeUtf8Text(in arena.ActiveNodes[(int)tIdx]));
        Assert.Equal("Null='' Set=42 T=True F=False NB='' TB=True", rendered);

        // ComponentHost.Clear invokes OnUnmount cleanly
        var host = new ComponentHost();
        var c = new TestCounter();
        ComponentId cid = host.MountRoot(c);
        Assert.True(host.IsMounted(cid));
        host.Clear();
        Assert.Equal(0, host.ActiveCount);
        Assert.Equal(1, c.UnmountCount);
    }

    [Fact]
    public void PruneUnvisitedChildren_ReentrantClearFromFirstPrunedSibling_DoesNotDoubleUnmountOrCorruptFreeList()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new TestCounter();
        ComponentId rootId = host.MountRoot(root);

        host.BeginRenderFrame();
        FrameBuilder b1 = arena.BeginFrame(800f, 600f, 1f);
        b1.AttachContext(default, host);
        host.RenderRoot(ref b1, rootId);
        var sibling1 = new ReentrantUnmountComponent(host);
        var sibling2 = new ReentrantUnmountComponent(host);
        ComponentId c1 = host.MountChild(rootId, 1u, 10u, sibling1);
        ComponentId c2 = host.MountChild(rootId, 2u, 20u, sibling2);
        Assert.Equal(3, host.ActiveCount);

        // Next frame: root runs Render body, visits NEITHER c1 nor c2 -> both are pruned.
        // c1.OnUnmount() calls host.Clear() which unmounts root + c2; pruning must NOT double-unmount c2!
        host.BeginRenderFrame();
        FrameBuilder b2 = arena.BeginFrame(800f, 600f, 1f);
        b2.AttachContext(default, host);
        host.RenderRoot(ref b2, rootId);
        host.PruneUnvisitedChildren();

        Assert.Equal(0, host.ActiveCount);
        Assert.Equal(1, sibling1.UnmountCalls);
        Assert.Equal(1, sibling2.UnmountCalls);
        Assert.False(host.IsMounted(c1));
        Assert.False(host.IsMounted(c2));

        // Verify free list is uncorrupted by mounting three fresh components and verifying distinct slots!
        ComponentId newRoot = host.MountRoot(new TestCounter());
        ComponentId fresh1 = host.MountChild(newRoot, 1u, 1u, new TestCounter());
        ComponentId fresh2 = host.MountChild(newRoot, 2u, 2u, new TestCounter());
        Assert.Equal(3, host.ActiveCount);
        Assert.NotEqual(newRoot.SlotIndex, fresh1.SlotIndex);
        Assert.NotEqual(fresh1.SlotIndex, fresh2.SlotIndex);
        Assert.NotEqual(newRoot.SlotIndex, fresh2.SlotIndex);
    }

    [Fact]
    public void Clear_ReplacementRootMountedInOnUnmount_PreservesDirtyCountWithoutUnderflow()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var replacement = new TestCounter();
        var oldRoot = new RemountOnUnmountComponent(host, replacement);
        _ = host.MountRoot(oldRoot);

        host.Clear();

        Assert.Equal(1, host.ActiveCount);
        Assert.True(host.HasDirtyComponents);
        Assert.True(host.IsMounted(replacement.Id));

        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
        b.AttachContext(default, host);
        host.RenderRoot(ref b, replacement.Id);
        Assert.False(host.HasDirtyComponents);

        // Marking replacement dirty once must still turn HasDirtyComponents true (proving _dirtyCount didn't underflow to -1).
        host.MarkComponentDirty(replacement.Id);
        Assert.True(host.HasDirtyComponents);
    }

    private sealed class RemountOnUnmountComponent : RaviaComponent
    {
        private readonly ComponentHost _host;
        private readonly RaviaComponent _replacement;

        public RemountOnUnmountComponent(ComponentHost host, RaviaComponent replacement)
        {
            _host = host;
            _replacement = replacement;
        }

        public override void Render(scoped ref FrameBuilder b) =>
            b.Box(Style.Default, b.OwnerId.Value, 1u);

        public override void OnUnmount() => _host.MountRoot(_replacement);
    }
}
