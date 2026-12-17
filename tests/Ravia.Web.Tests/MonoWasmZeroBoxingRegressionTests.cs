using System.Runtime.InteropServices;
using System.Text;
using Ravia.A2Ui;
using Ravia.Navigation;
using Ravia.RichText;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// Regression tests covering zero-boxing parameter/key comparers, ASCII numeric formatters,
/// <see cref="WebGpuGlyphCache"/> chained bucket tables, and <see cref="A2UiCatalogRegistry"/>
/// lookups introduced during the M12p live-browser Mono WASM 0 B GC hardening sweep.
/// </summary>
[Collection("WebZeroGc")]
public sealed class MonoWasmZeroBoxingRegressionTests
{
    private enum SampleKeyEnum : byte
    {
        Alpha = 1,
        Beta = 2,
    }

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private readonly struct PaddedStruct : IEquatable<PaddedStruct>
    {
        [FieldOffset(0)]
        public readonly byte Tag;

        [FieldOffset(8)]
        public readonly long Id;

        public PaddedStruct(byte tag, long id)
        {
            Tag = tag;
            Id = id;
        }

        public bool Equals(PaddedStruct other) => Tag == other.Tag && Id == other.Id;

        public override bool Equals(object? obj) => obj is PaddedStruct other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Tag, Id);
    }

    private readonly struct UnmanagedPair
    {
        public readonly int A;
        public readonly int B;

        public UnmanagedPair(int a, int b)
        {
            A = a;
            B = b;
        }
    }

    private readonly struct RefWrapper : IEquatable<RefWrapper>
    {
        public readonly string Label;

        public RefWrapper(string label) => Label = label;

        public bool Equals(RefWrapper other) => string.Equals(Label, other.Label, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is RefWrapper other && Equals(other);

        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Label);
    }

    [Fact]
    public void RaviaParameterComparer_HandlesAllSpecializations_WithoutBoxing()
    {
        var vp1 = ViewportInfo.Create(600f, 800f, 2f, new SafeAreaInsets(10f, 0f, 20f, 0f, 0f));
        var vp2 = ViewportInfo.Create(600f, 800f, 2f, new SafeAreaInsets(10f, 0f, 20f, 0f, 0f));
        var vp3 = ViewportInfo.Create(1024f, 800f, 2f, SafeAreaInsets.Zero);
        Assert.False(RaviaParameterComparer.For(vp1).HasChanged(vp2, out ViewportInfo vpOut));
        Assert.Equal(vp2, vpOut);
        Assert.True(RaviaParameterComparer.HasChanged(vp1, vp3));

        var a1 = new AccessibilityPreferences(prefersReducedMotion: true, osTextScale: 1.25f);
        var a2 = new AccessibilityPreferences(prefersReducedMotion: true, osTextScale: 1.25f);
        var a3 = new AccessibilityPreferences(prefersHighContrast: true);
        Assert.False(RaviaParameterComparer.HasChanged(a1, a2));
        Assert.True(RaviaParameterComparer.HasChanged(a1, a3, out AccessibilityPreferences aOut));
        Assert.Equal(a3, aOut);

        var owner = new object();
        static void UntypedThunk(object _, scoped ref FrameBuilder __, ComponentId ___, uint ____) { }
        var f1 = new RenderFragment(owner, new ComponentId(1), UntypedThunk, 7u);
        var f2 = new RenderFragment(owner, new ComponentId(1), UntypedThunk, 7u);
        var f3 = new RenderFragment(owner, new ComponentId(2), UntypedThunk, 9u);
        Assert.False(RaviaParameterComparer.For(f1).HasChanged(f2, out _));
        Assert.True(RaviaParameterComparer.For(f1).HasChanged(f3, out _));

        static void TypedThunk(object _, scoped ref FrameBuilder __, ComponentId ___, uint ____, in int _____) { }
        var tf1 = new RenderFragment<int>(owner, new ComponentId(1), TypedThunk, 3u);
        var tf2 = new RenderFragment<int>(owner, new ComponentId(1), TypedThunk, 3u);
        var tf3 = new RenderFragment<int>(owner, new ComponentId(1), TypedThunk, 4u);
        Assert.False(RaviaParameterComparer.For(tf1).HasChanged(tf2, out _));
        Assert.True(RaviaParameterComparer.For(tf1).HasChanged(tf3, out _));

        RenderFragment<int>? ntfNull = null;
        RenderFragment<int>? ntfVal = tf1;
        RenderFragment<int>? ntfOther = tf3;
        Assert.False(RaviaParameterComparer.For(ntfNull).HasChanged(null, out _));
        Assert.True(RaviaParameterComparer.For(ntfNull).HasChanged(ntfVal, out _));
        Assert.True(RaviaParameterComparer.For(ntfVal).HasChanged(null, out _));
        Assert.False(RaviaParameterComparer.For(ntfVal).HasChanged(tf2, out _));
        Assert.True(RaviaParameterComparer.For(ntfVal).HasChanged(ntfOther, out _));

        static void VoidThunk(object _) { }
        static void IntThunk(object _, int __) { }
        var cb1 = new RaviaCallback(owner, VoidThunk);
        var cb2 = new RaviaCallback(owner, VoidThunk);
        var cb3 = new RaviaCallback(new object(), VoidThunk);
        Assert.False(RaviaParameterComparer.For(cb1).HasChanged(cb2, out _));
        Assert.True(RaviaParameterComparer.For(cb1).HasChanged(cb3, out _));

        var tcb1 = new RaviaCallback<int>(owner, IntThunk);
        var tcb2 = new RaviaCallback<int>(owner, IntThunk);
        var tcb3 = new RaviaCallback<int>(new object(), IntThunk);
        Assert.False(RaviaParameterComparer.For(tcb1).HasChanged(tcb2, out _));
        Assert.True(RaviaParameterComparer.For(tcb1).HasChanged(tcb3, out _));

        RaviaCallback<int>? ntcbNull = null;
        RaviaCallback<int>? ntcbVal = tcb1;
        Assert.False(RaviaParameterComparer.For(ntcbNull).HasChanged(null, out _));
        Assert.True(RaviaParameterComparer.For(ntcbNull).HasChanged(ntcbVal, out _));
        Assert.True(RaviaParameterComparer.For(ntcbVal).HasChanged(null, out _));
        Assert.False(RaviaParameterComparer.For(ntcbVal).HasChanged(tcb2, out _));
        Assert.True(RaviaParameterComparer.For(ntcbVal).HasChanged(tcb3, out _));

        var img1 = ImageSource.FromBytes("k1", new byte[] { 1, 2, 3 });
        var img2 = ImageSource.FromBytes("k1", new byte[] { 1, 2, 3 });
        var img3 = ImageSource.FromBytes("k2", new byte[] { 4, 5, 6 });
        Assert.False(RaviaParameterComparer.For(img1).HasChanged(img2, out _));
        Assert.True(RaviaParameterComparer.For(img1).HasChanged(img3, out _));

        // Registered fast equality via [ModuleInitializer] (even for default(RouteTarget) before any ctor runs).
        RouteTarget rtDefault = default;
        RouteTarget rtEmpty = RouteTarget.Empty;
        var rt1 = new RouteTarget("/docs", NavTransitionKind.Auto, replace: false);
        var rt2 = new RouteTarget("/docs", NavTransitionKind.Auto, replace: false);
        var rt3 = new RouteTarget("/settings");
        Assert.False(RaviaParameterComparer.For(rtDefault).HasChanged(rtEmpty, out _));
        Assert.False(RaviaParameterComparer.For(rt1).HasChanged(rt2, out _));
        Assert.True(RaviaParameterComparer.For(rt1).HasChanged(rt3, out _));

        RouteTarget? nrtNull = null;
        RouteTarget? nrtVal = rt1;
        Assert.False(RaviaParameterComparer.For(nrtNull).HasChanged(null, out _));
        Assert.True(RaviaParameterComparer.For(nrtNull).HasChanged(nrtVal, out _));
        Assert.False(RaviaParameterComparer.For(nrtVal).HasChanged(rt2, out _));

        // Nullable RenderFragment, RaviaCallback, ImageSource specializations.
        RenderFragment? nrf = f1;
        RaviaCallback? ncb = cb1;
        ImageSource? nimg = img1;
        Assert.False(RaviaParameterComparer.HasChanged(nrf, (RenderFragment?)f2));
        Assert.True(RaviaParameterComparer.HasChanged(nrf, (RenderFragment?)null));
        Assert.False(RaviaParameterComparer.HasChanged(ncb, (RaviaCallback?)cb2));
        Assert.True(RaviaParameterComparer.HasChanged(ncb, (RaviaCallback?)null));
        Assert.False(RaviaParameterComparer.HasChanged(nimg, (ImageSource?)img2));
        Assert.True(RaviaParameterComparer.HasChanged(nimg, (ImageSource?)null));

        // Unmanaged struct + reference fallback + primitives
        Assert.False(RaviaParameterComparer.HasChanged(42, 42));
        Assert.False(RaviaParameterComparer.HasChanged(true, true));
        Assert.False(RaviaParameterComparer.HasChanged(-0.0f, 0.0f));
        Assert.False(RaviaParameterComparer.HasChanged(double.NaN, double.NaN));
        Assert.False(RaviaParameterComparer.HasChanged(new UnmanagedPair(1, 2), new UnmanagedPair(1, 2)));
        Assert.True(RaviaParameterComparer.HasChanged(new UnmanagedPair(1, 2), new UnmanagedPair(1, 3)));
        Assert.False(RaviaParameterComparer.HasChanged(new RefWrapper("x"), new RefWrapper("x")));
        Assert.True(RaviaParameterComparer.HasChanged(new RefWrapper("x"), new RefWrapper("y")));
        Assert.False(RaviaParameterComparer.HasChanged("hello", "hello"));
        Assert.True(RaviaParameterComparer.HasChanged("hello", "world"));

        // Steady-state 0 B GC proof across specialized parameter comparers.
        long before = GC.GetAllocatedBytesForCurrentThread();
        bool sink = false;
        for (int i = 0; i < 100; i++)
        {
            sink ^= RaviaParameterComparer.For(vp1).HasChanged(vp2, out _);
            sink ^= RaviaParameterComparer.For(a1).HasChanged(a2, out _);
            sink ^= RaviaParameterComparer.For(f1).HasChanged(f2, out _);
            sink ^= RaviaParameterComparer.For(tf1).HasChanged(tf2, out _);
            sink ^= RaviaParameterComparer.For(ntfVal).HasChanged(tf2, out _);
            sink ^= RaviaParameterComparer.For(cb1).HasChanged(cb2, out _);
            sink ^= RaviaParameterComparer.For(tcb1).HasChanged(tcb2, out _);
            sink ^= RaviaParameterComparer.For(ntcbVal).HasChanged(tcb2, out _);
            sink ^= RaviaParameterComparer.For(img1).HasChanged(img2, out _);
            sink ^= RaviaParameterComparer.For(rt1).HasChanged(rt2, out _);
            sink ^= RaviaParameterComparer.HasChanged(nrf, (RenderFragment?)f2);
            sink ^= RaviaParameterComparer.HasChanged(ncb, (RaviaCallback?)cb2);
            sink ^= RaviaParameterComparer.HasChanged(nimg, (ImageSource?)img2);
        }

        long gcBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.False(sink);
        Assert.Equal(0L, gcBytes);
    }

    [Fact]
    public void RecordStructExplicitEquality_AndRaviaKeysCombine_AreDeterministicAndZeroGc()
    {
        var sa1 = new SafeAreaInsets(1f, 2f, 3f, 4f, 5f);
        var sa2 = new SafeAreaInsets(1f, 2f, 3f, 4f, 5f);
        var sa3 = new SafeAreaInsets(1f, 2f, 3f, 4f, 6f);
        Assert.True(sa1.Equals(sa2));
        Assert.Equal(sa1.GetHashCode(), sa2.GetHashCode());
        Assert.False(sa1.Equals(sa3));

        var tc1 = new AccessibilityTableCellInfo(1, 2, 10, 5, 1, 2, IsHeader: true);
        var tc2 = new AccessibilityTableCellInfo(1, 2, 10, 5, 1, 2, IsHeader: true);
        var tc3 = new AccessibilityTableCellInfo(1, 2, 10, 5, 1, 2, IsHeader: false);
        Assert.True(tc1.Equals(tc2));
        Assert.Equal(tc1.GetHashCode(), tc2.GetHashCode());
        Assert.False(tc1.Equals(tc3));

        var p1 = new RichDocumentPosition(2, 14);
        var p2 = new RichDocumentPosition(2, 14);
        var p3 = new RichDocumentPosition(2, 15);
        Assert.True(p1.Equals(p2));
        Assert.Equal(p1.GetHashCode(), p2.GetHashCode());
        Assert.False(p1.Equals(p3));

        var sel1 = new RichDocumentSelection(p1, p2);
        var sel2 = new RichDocumentSelection(p1, p2);
        var sel3 = new RichDocumentSelection(p1, p3);
        Assert.True(sel1.IsCollapsed);
        Assert.False(sel3.IsCollapsed);
        Assert.True(sel1.Equals(sel2));
        Assert.Equal(sel1.GetHashCode(), sel2.GetHashCode());
        Assert.False(sel1.Equals(sel3));

        var run1 = new RichSpanRun(0, 5, RichInlineMarks.Bold, ColorToken.FromHexRgba(0xFFFFFFFFu), "https://example.com");
        var run2 = new RichSpanRun(0, 5, RichInlineMarks.Bold, ColorToken.FromHexRgba(0xFFFFFFFFu), "https://example.com");
        var run3 = new RichSpanRun(0, 5, RichInlineMarks.Italic, default, null);
        Assert.True(run1.Equals(run2));
        Assert.Equal(run1.GetHashCode(), run2.GetHashCode());
        Assert.False(run1.Equals(run3));
        Assert.NotEqual(run1.GetHashCode(), run3.GetHashCode());

        // RaviaKeys.Combine<T> across null, ref, enums, primitives, canonical floats/decimals/dates, nullable value types, and padded structs.
        Assert.NotEqual(0u, RaviaKeys.Combine<string>(1u, null));
        Assert.Equal(RaviaKeys.Combine<object>(1u, "abc"), RaviaKeys.Combine<object>(1u, "abc"));
        Assert.Equal(RaviaKeys.Combine(1u, -0.0f), RaviaKeys.Combine(1u, +0.0f));
        Assert.Equal(RaviaKeys.Combine(1u, -0.0d), RaviaKeys.Combine(1u, +0.0d));
        Assert.Equal(RaviaKeys.Combine(1u, 1.0m), RaviaKeys.Combine(1u, 1.00m));
        Assert.Equal(
            RaviaKeys.Combine(1u, new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero)),
            RaviaKeys.Combine(1u, new DateTimeOffset(2026, 1, 2, 14, 0, 0, TimeSpan.FromHours(2))));
        Assert.Equal(RaviaKeys.Combine(1u, (int?)42), RaviaKeys.Combine(1u, 42));
        Assert.Equal(RaviaKeys.Combine(1u, (int?)null), RaviaKeys.Combine<string>(1u, null));
        Assert.Equal(RaviaKeys.ToUserKey((int?)42), RaviaKeys.Combine(0u, 42));
        Assert.NotEqual(0u, RaviaKeys.ToUserKey((int?)null));
        Assert.NotEqual(RaviaKeys.Combine(1u, SampleKeyEnum.Alpha), RaviaKeys.Combine(1u, SampleKeyEnum.Beta));

        // Padded struct with deliberately corrupted padding bytes MUST still hash identically.
        Span<byte> rawA = stackalloc byte[System.Runtime.CompilerServices.Unsafe.SizeOf<PaddedStruct>()];
        Span<byte> rawB = stackalloc byte[System.Runtime.CompilerServices.Unsafe.SizeOf<PaddedStruct>()];
        System.Runtime.CompilerServices.Unsafe.WriteUnaligned(ref rawA[0], new PaddedStruct(7, 999L));
        System.Runtime.CompilerServices.Unsafe.WriteUnaligned(ref rawB[0], new PaddedStruct(7, 999L));
        rawA.Slice(1, 7).Fill(0xAA);
        rawB.Slice(1, 7).Fill(0x55);
        Assert.False(rawA.SequenceEqual(rawB));
        PaddedStruct psA = System.Runtime.CompilerServices.Unsafe.ReadUnaligned<PaddedStruct>(ref rawA[0]);
        PaddedStruct psB = System.Runtime.CompilerServices.Unsafe.ReadUnaligned<PaddedStruct>(ref rawB[0]);
        Assert.Equal(psA, psB);
        Assert.Equal(RaviaKeys.Combine(1u, psA), RaviaKeys.Combine(1u, psB));

        Assert.Equal(
            RaviaKeys.Combine(1u, new UnmanagedPair(4, 9)),
            RaviaKeys.Combine(1u, new UnmanagedPair(4, 9)));
        Assert.NotEqual(
            RaviaKeys.Combine(1u, new UnmanagedPair(4, 9)),
            RaviaKeys.Combine(1u, new UnmanagedPair(4, 10)));
        Assert.Equal(
            RaviaKeys.Combine(1u, new RefWrapper("k")),
            RaviaKeys.Combine(1u, new RefWrapper("k")));

        // Steady-state 0 B GC proof for RaviaKeys primitive/enum/nullable overloads + record-struct equality.
        long before = GC.GetAllocatedBytesForCurrentThread();
        uint keySink = 0u;
        for (int i = 0; i < 100; i++)
        {
            keySink ^= RaviaKeys.Combine(1u, SampleKeyEnum.Alpha);
            keySink ^= RaviaKeys.Combine(1u, (int?)42);
            keySink ^= RaviaKeys.Combine(1u, 1.5f);
            keySink ^= RaviaKeys.Combine(1u, 2.5d);
            keySink ^= RaviaKeys.Combine(1u, 1.0m);
            keySink ^= sa1.Equals(sa2) ? 1u : 0u;
            keySink ^= tc1.Equals(tc2) ? 1u : 0u;
            keySink ^= sel1.Equals(sel2) ? 1u : 0u;
            keySink ^= run1.Equals(run2) ? 1u : 0u;
        }

        long gcBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.NotEqual(0u, keySink | 1u);
        Assert.Equal(0L, gcBytes);
    }

    [Fact]
    public void InterpolatedHandlers_FormatAllNumericOverloads_WithExpectedUtf8()
    {
        using var arena = new FrameArena();
        InteractionSnapshot inter = default;
        SafeAreaInsets safe = default;
        FrameBuilder fb = arena.BeginFrame(400f, 300f, 1f, in inter, null, in safe, InputModality.Pointer);
        _ = fb.OpenBox(Style.Default);
        int neg = -42;
        int minI = int.MinValue;
        uint u = 99u;
        long l = -1234567890123L;
        ulong ul = 9876543210987UL;
        float f = 1.5f;
        double d = 2.75;
        fb.Text(Style.Default, $"i={neg} min={minI} hex={255:X} u={u} ux={15u:X} l={l} lx={16L:X} ul={ul} ulx={16UL:X} f={f} d={d}");
        fb.CloseBox();

        string arenaText = Encoding.UTF8.GetString(arena.ActiveUtf8Bytes);
        Assert.Contains("i=-42 min=-2147483648 hex=FF u=99 ux=F l=-1234567890123 lx=10 ul=9876543210987 ulx=10 f=1.5 d=2.75", arenaText, StringComparison.Ordinal);

        var domBackend = new InMemoryWebDomBackend();
        using var webHost = new RaviaWebHost(domBackend);
        webHost.UpdateViewport(400f, 300f, 1f);
        webHost.MountRoot(new NumericWebRenderable(), "num-root");
        string html = domBackend.RenderHtmlSnapshot();
        Assert.Contains("i=-42 min=-2147483648 hex=FF u=99 ux=F l=-1234567890123 lx=10 ul=9876543210987 ulx=10 f=1.5 d=2.75", html, StringComparison.Ordinal);
        Assert.Contains("padding:12.34px 7px 3.5px 0px;", html, StringComparison.Ordinal);
    }

    private sealed class NumericWebRenderable : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId self)
        {
            Style s = Style.Default with
            {
                Padding = new Edges(12.34f, 7f, 3.5f, 0f),
            };
            _ = b.OpenBox(s);
            b.CloseBox();
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            int neg = -42;
            int minI = int.MinValue;
            uint u = 99u;
            long l = -1234567890123L;
            ulong ul = 9876543210987UL;
            float f = 1.5f;
            double d = 2.75;
            b.Text(selfId.Value, 1u, ""u8, $"i={neg} min={minI} hex={255:X} u={u} ux={15u:X} l={l} lx={16L:X} ul={ul} ulx={16UL:X} f={f} d={d}");

            // Also exercise WebFrameArenaStyleEmitter.AppendFloatUtf8 via FrameArena fallback child.
            if (!b.TryGetChild<FloatStyleChild>(selfId, 1u, 1u, out FloatStyleChild? child, out ComponentId cid))
            {
                child = new FloatStyleChild();
                cid = b.MountChild(selfId, 1u, 1u, child);
            }

            b.RenderChild(child, cid, paramsChanged: false);
        }
    }

    private sealed class FloatStyleChild : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId self)
        {
            Style s = Style.Default with
            {
                Padding = new Edges(12.34f, 7f, 3.5f, 0f),
                Margin = new Edges(-3.5f, 0f, 0f, 0f),
            };
            _ = b.OpenBox(s);
            b.CloseBox();
        }
    }

    [Fact]
    public void WebGpuGlyphCache_ChainedBucketTable_HandlesHitsEvictionAndClear()
    {
        var backend = new MockWebGpuBackend();
        var opts = new WebGpuAtlasOptions { MaxCachedGlyphEntries = 16 };
        var cache = new WebGpuGlyphCache(backend, opts);
        int cap = opts.MaxCachedGlyphEntries;

        Span<byte> buf = stackalloc byte[8];
        for (int i = 0; i < cap; i++)
        {
            int len = Encoding.UTF8.GetBytes($"g{i}", buf);
            Assert.True(cache.TryGetOrRasterizeCluster(buf.Slice(0, len), 0, 14f, 400, WebGpuGlyphFlags.None, 2f, 1u, out _, out _));
        }

        Assert.Equal(cap, cache.EntryCount);
        int rastsBeforeHit = cache.TotalRasterizations;
        int hitLen = Encoding.UTF8.GetBytes("g1", buf);
        Assert.True(cache.TryGetOrRasterizeCluster(buf.Slice(0, hitLen), 0, 14f, 400, WebGpuGlyphFlags.None, 2f, 2u, out _, out _));
        Assert.Equal(rastsBeforeHit, cache.TotalRasterizations);

        // Insert 2 more to exercise LRU unlink + re-link across bucket chains.
        int e1 = Encoding.UTF8.GetBytes("evict1", buf);
        int e2 = Encoding.UTF8.GetBytes("evict2", buf);
        Assert.True(cache.TryGetOrRasterizeCluster(buf.Slice(0, e1), 0, 14f, 400, WebGpuGlyphFlags.None, 2f, 2u, out _, out _));
        Assert.True(cache.TryGetOrRasterizeCluster(buf.Slice(0, e2), 0, 14f, 400, WebGpuGlyphFlags.None, 2f, 3u, out _, out _));
        Assert.Equal(cap, cache.EntryCount);

        cache.Clear();
        Assert.Equal(0, cache.EntryCount);
    }

    [Fact]
    public void A2UiCatalogRegistry_NestedLookup_ResolvesAndEnumeratesDeterministically()
    {
        A2UiCatalogRegistry reg = A2UiCatalogRegistry.BasicDefault;
        Assert.True(reg.TryResolveComponent(A2UiConstants.BasicCatalogId, "Button", out IA2UiComponentBinder? btn));
        Assert.NotNull(btn);
        Assert.False(reg.TryResolveComponent(A2UiConstants.BasicCatalogId, "NoSuchWidget", out _));
        Assert.False(reg.TryResolveComponent("urn:unknown", "Button", out _));

        IReadOnlyList<IA2UiComponentBinder> comps = reg.GetComponentsForCatalog(A2UiConstants.BasicCatalogId);
        Assert.Equal(18, comps.Count);
        Assert.Empty(reg.GetComponentsForCatalog("urn:unknown"));
    }
}
