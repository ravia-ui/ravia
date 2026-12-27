using System.Collections.Concurrent;
using Acme.Controls;
using Ravia.Host;
using Xunit;

namespace Ravia.Portable.Tests;

/// <summary>
/// Portable <c>ManagedOnly</c> <c>D9a</c> (<c>M16d.1</c>) live appearance switching verification
/// covering builder configuration (<c>MF1</c>), the 6-step Window Experiment (<c>MF2</c>),
/// batched coalescing &amp; revert-to-same no-ops (<c>MF3</c>), cross-thread marshaling &amp;
/// <c>_flushPosted</c> latch safety (<c>MF4</c>), provider palette overrides (<c>MF5</c>),
/// and <c>0 B</c> steady-state GC (<c>MF8</c>).
/// </summary>
public sealed class LaneDM16LiveAppearancePortableTests
{
    [Fact]
    public void MF1_BuilderAppearanceRegistrationValidationFluentOrderAndZeroOverheadDefaults()
    {
        // Default unconfigured builder keeps zero providers and preserves legacy dark default.
        RaviaAppConfiguration emptyConfig = RaviaAppBuilder.Create().BuildConfiguration();
        Assert.False(emptyConfig.HasAppearanceConfiguration);
        Assert.Empty(emptyConfig.StyleProviders);
        Assert.Equal(DesignSystemId.None, emptyConfig.InitialDesignSystemId);
        Assert.Null(emptyConfig.InitialColorScheme);
        Assert.Equal(ColorScheme.Dark, emptyConfig.ResolveInitialColorScheme());

        // UseTheme(followMode: System) infers ColorScheme.System; initialDark: false infers Light.
        RaviaAppConfiguration sysFollowConfig = RaviaAppBuilder.Create()
            .UseTheme(followMode: ThemeFollowMode.System)
            .BuildConfiguration();
        Assert.False(sysFollowConfig.HasAppearanceConfiguration);
        Assert.Equal(ColorScheme.System, sysFollowConfig.ResolveInitialColorScheme());

        RaviaAppConfiguration lightThemeConfig = RaviaAppBuilder.Create()
            .UseTheme(initialDark: false)
            .BuildConfiguration();
        Assert.Equal(ColorScheme.Light, lightThemeConfig.ResolveInitialColorScheme());

        RaviaAppConfiguration lightPaletteConfig = RaviaAppBuilder.Create()
            .UseTheme(initialPalette: ThemePalettes.Light)
            .BuildConfiguration();
        Assert.Equal(ColorScheme.Light, lightPaletteConfig.ResolveInitialColorScheme());

        // Explicit UseColorScheme alone (0 style providers) is valid and enables palette-only switching.
        RaviaAppConfiguration schemeOnly = RaviaAppBuilder.Create()
            .UseColorScheme(ColorScheme.Light)
            .BuildConfiguration();
        Assert.True(schemeOnly.HasAppearanceConfiguration);
        Assert.Empty(schemeOnly.StyleProviders);
        Assert.Equal(DesignSystemId.None, schemeOnly.InitialDesignSystemId);
        Assert.Equal(ColorScheme.Light, schemeOnly.InitialColorScheme);
        Assert.Equal(ColorScheme.Light, schemeOnly.ResolveInitialColorScheme());

        // Fluent-order independence: UseDesignSystem BEFORE UseStyleProviders validates cleanly at BuildConfiguration.
        RaviaAppConfiguration reversedOrder = RaviaAppBuilder.Create()
            .UseDesignSystem(M16FakeStyleProviders.GlassId)
            .UseColorScheme(ColorScheme.System)
            .UseStyleProviders(M16FakeStyleProviders.Default, M16FakeStyleProviders.Glass, M16FakeStyleProviders.Compact)
            .BuildConfiguration();
        Assert.True(reversedOrder.HasAppearanceConfiguration);
        Assert.Equal(3, reversedOrder.StyleProviders.Count);
        Assert.Equal(M16FakeStyleProviders.GlassId, reversedOrder.InitialDesignSystemId);
        Assert.Equal(ColorScheme.System, reversedOrder.ResolveInitialColorScheme());

        // Omitting initialSystem picks DesignSystemId.Default if registered, else providers[0].Id.
        RaviaAppConfiguration defaultPicked = RaviaAppBuilder.Create()
            .UseAppearance([M16FakeStyleProviders.Glass, M16FakeStyleProviders.Default, M16FakeStyleProviders.Compact])
            .BuildConfiguration();
        Assert.Equal(M16FakeStyleProviders.DefaultId, defaultPicked.InitialDesignSystemId);

        RaviaAppConfiguration firstPicked = RaviaAppBuilder.Create()
            .UseAppearance([M16FakeStyleProviders.Glass, M16FakeStyleProviders.Compact])
            .BuildConfiguration();
        Assert.Equal(M16FakeStyleProviders.GlassId, firstPicked.InitialDesignSystemId);

        // Eager validation failures.
        Assert.Throws<ArgumentNullException>(() => RaviaAppBuilder.Create().UseStyleProvider(null!));
        Assert.Throws<ArgumentException>(() => RaviaAppBuilder.Create().UseStyleProvider(new InvalidIdProvider()));
        Assert.Throws<ArgumentException>(() => RaviaAppBuilder.Create().UseStyleProviders(ReadOnlySpan<IStyleProvider>.Empty));
        Assert.Throws<ArgumentException>(() => RaviaAppBuilder.Create().UseAppearance(ReadOnlySpan<IStyleProvider>.Empty));
        Assert.Throws<ArgumentException>(() => RaviaAppBuilder.Create()
            .UseStyleProvider(M16FakeStyleProviders.Glass)
            .UseStyleProvider(M16FakeStyleProviders.Glass));
        Assert.Throws<ArgumentException>(() => RaviaAppBuilder.Create().UseDesignSystem(DesignSystemId.None));
        Assert.Throws<ArgumentOutOfRangeException>(() => RaviaAppBuilder.Create().UseColorScheme((ColorScheme)99));

        // Deferred BuildConfiguration validation failures.
        Assert.Throws<InvalidOperationException>(() => RaviaAppBuilder.Create()
            .UseDesignSystem(M16FakeStyleProviders.GlassId)
            .BuildConfiguration());
        Assert.Throws<ArgumentException>(() => RaviaAppBuilder.Create()
            .UseStyleProviders(M16FakeStyleProviders.Default, M16FakeStyleProviders.Glass)
            .UseDesignSystem(M16FakeStyleProviders.CompactId)
            .BuildConfiguration());
    }

    [Fact]
    public void MF2_SixStepWindowExperimentIndependentInheritanceLateWindowAndDisposedCancellation()
    {
        var queue = new Queue<Action>();
        int uiThreadId = Environment.CurrentManagedThreadId;

        using var coordinator = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.System,
            initialOsScheme: SystemColorScheme.Light,
            postToUiThread: action =>
            {
                queue.Enqueue(action);
                return true;
            },
            isUiThread: () => Environment.CurrentManagedThreadId == uiThreadId,
            coalesceNotifications: true);

        // App-level IAppearanceService invariants.
        Assert.False(coordinator.Current.InheritsSystem);
        Assert.False(coordinator.Current.InheritsColorScheme);
        Assert.False(coordinator.ClearDesignSystemOverride());
        Assert.False(coordinator.ClearColorSchemeOverride());
        Assert.Empty(queue);

        var invA = new FakeStyleInvalidationTarget();
        var invB = new FakeStyleInvalidationTarget();
        using IWindowAppearanceHandle winA = coordinator.AttachWindow(invA);
        using IWindowAppearanceHandle winB = coordinator.AttachWindow(invB);

        // Step 1: Both open under Glass / Light (both inherit; 0 invalidations).
        Assert.Equal(M16FakeStyleProviders.GlassId, winA.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Light, winA.Current.EffectiveColorScheme);
        Assert.True(winA.Current.InheritsSystem);
        Assert.True(winA.Current.InheritsColorScheme);
        Assert.Same(M16FakeStyleProviders.Glass, winA.ActiveProvider);
        Assert.Equal(M16FakeStyleProviders.GlassId, winB.Current.EffectiveSystemId);
        Assert.True(winB.Current.InheritsSystem);
        Assert.True(winB.Current.InheritsColorScheme);
        Assert.Equal(0, invA.CallCount);
        Assert.Equal(0, invB.CallCount);
        Assert.Empty(queue);

        // Step 2: Pin B to Glass (equal-value override -> flips InheritsSystem=false, 0 frames/invalidations/wakeups)
        // and Dark (PaletteOnly in B only).
        Assert.True(winB.SetDesignSystem(M16FakeStyleProviders.GlassId));
        Assert.False(winB.Current.InheritsSystem);
        Assert.Equal(0, invB.CallCount);
        Assert.Empty(queue);

        Assert.True(winB.SetColorScheme(ColorScheme.Dark));
        Assert.Single(queue);
        queue.Dequeue()();
        Assert.Equal(0, invA.CallCount);
        Assert.Equal(1, invB.CallCount);
        Assert.Equal(StyleImpact.PaletteOnly, invB.LastImpact);
        Assert.Equal(SystemColorScheme.Dark, winB.Current.EffectiveColorScheme);
        Assert.Equal(ColorScheme.Dark, winB.Current.RequestedColorScheme);
        Assert.False(winB.Current.InheritsColorScheme);

        // Step 3: Application selects Compact -> remeasure/invalidation in A only; B keeps Glass / Dark.
        Assert.True(coordinator.SetDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Single(queue);

        // Step 4 (pre-flush late window check!): Open C BEFORE flush -> C snapshots desired Compact / Light immediately!
        var invC = new FakeStyleInvalidationTarget();
        IWindowAppearanceHandle winC = coordinator.AttachWindow(invC);
        Assert.Equal(M16FakeStyleProviders.CompactId, winC.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Light, winC.Current.EffectiveColorScheme);
        Assert.True(winC.Current.InheritsSystem);
        Assert.True(winC.Current.InheritsColorScheme);
        Assert.Same(M16FakeStyleProviders.Compact, winC.ActiveProvider);
        Assert.Equal(0, invC.CallCount);

        // Flush step 3 -> notifies A only (C already started Compact / Light, B pinned to Glass / Dark).
        queue.Dequeue()();
        Assert.Equal(1, invA.CallCount);
        Assert.True((invA.LastImpact & StyleImpact.Layout) != 0);
        Assert.Equal(M16FakeStyleProviders.CompactId, winA.Current.EffectiveSystemId);
        Assert.Same(M16FakeStyleProviders.Compact, winA.ActiveProvider);
        Assert.Equal(1, invB.CallCount);
        Assert.Equal(M16FakeStyleProviders.GlassId, winB.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Dark, winB.Current.EffectiveColorScheme);
        Assert.Equal(0, invC.CallCount);

        // Step 5: Clear B's system override -> B adopts Compact while retaining explicit Dark (InheritsColorScheme=false).
        Assert.True(winB.ClearDesignSystemOverride());
        Assert.Single(queue);
        queue.Dequeue()();
        Assert.True(winB.Current.InheritsSystem);
        Assert.False(winB.Current.InheritsColorScheme);
        Assert.Equal(M16FakeStyleProviders.CompactId, winB.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Dark, winB.Current.EffectiveColorScheme);
        Assert.Equal(2, invB.CallCount);
        Assert.True((invB.LastImpact & StyleImpact.Layout) != 0);
        Assert.Equal(1, invA.CallCount);
        Assert.Equal(0, invC.CallCount);

        // Step 6: Queue OS scheme change (Light -> Dark) affecting A and C, then close C before flush -> 0 callbacks on C; A & B live.
        coordinator.SetOsColorScheme(SystemColorScheme.Dark);
        Assert.Single(queue);
        winC.Dispose();
        Assert.True(winC.IsDisposed);
        winC.FlushPendingNotifications();
        queue.Dequeue()();

        Assert.Equal(0, invC.CallCount);
        Assert.Equal(2, invA.CallCount);
        Assert.Equal(StyleImpact.PaletteOnly, invA.LastImpact);
        Assert.Equal(SystemColorScheme.Dark, winA.Current.EffectiveColorScheme);
        Assert.Equal(2, invB.CallCount); // B pinned to Dark -> untouched by OS flip.
        Assert.Equal(2, coordinator.ActiveWindowCount);

        // Disposing C again is idempotent; mutating disposed C returns false with zero wakeups.
        winC.Dispose();
        Assert.False(winC.SetDesignSystem(M16FakeStyleProviders.DefaultId));
        Assert.False(winC.SetColorScheme(ColorScheme.Light));
        Assert.False(winC.ClearDesignSystemOverride());
        Assert.False(winC.ClearColorSchemeOverride());
        Assert.Empty(queue);
    }

    [Fact]
    public void MF3_BatchedCoalescingRevertToSameNoOpUnknownIdAndReentrantDisposal()
    {
        var queue = new Queue<Action>();
        using var coordinator = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.DefaultId,
            initialColorScheme: ColorScheme.Light,
            initialOsScheme: SystemColorScheme.Light,
            postToUiThread: action =>
            {
                queue.Enqueue(action);
                return true;
            },
            isUiThread: () => true,
            coalesceNotifications: true);

        var invA = new FakeStyleInvalidationTarget();
        using IWindowAppearanceHandle winA = coordinator.AttachWindow(invA);

        // Unknown DesignSystemId fails without mutating or waking.
        Assert.False(coordinator.SetDesignSystem(DesignSystemId.FromName("DoesNotExist")));
        Assert.False(winA.SetDesignSystem(DesignSystemId.FromName("DoesNotExist")));
        Assert.Equal(M16FakeStyleProviders.DefaultId, winA.Current.EffectiveSystemId);
        Assert.True(winA.Current.InheritsSystem);
        Assert.Empty(queue);
        Assert.Equal(0, invA.CallCount);

        // Same-value calls on app & window are strict no-ops.
        Assert.True(coordinator.SetDesignSystem(M16FakeStyleProviders.DefaultId));
        Assert.True(coordinator.SetColorScheme(ColorScheme.Light));
        coordinator.SetOsColorScheme(SystemColorScheme.Light);
        Assert.Empty(queue);
        Assert.Equal(0, invA.CallCount);

        // Revert-to-same before flush: Glass -> Default cancels pending visual work (0 invalidations).
        Assert.True(winA.SetDesignSystem(M16FakeStyleProviders.GlassId));
        Assert.True(winA.SetDesignSystem(M16FakeStyleProviders.DefaultId));
        while (queue.Count > 0)
        {
            queue.Dequeue()();
        }

        Assert.Equal(0, invA.CallCount);
        Assert.Equal(M16FakeStyleProviders.DefaultId, winA.Current.EffectiveSystemId);
        Assert.False(winA.Current.InheritsSystem);

        // Batched updates: Glass + Dark + Compact -> ONE dispatch, ONE snapshot (Compact + Dark), ONE invalidation!
        Assert.True(winA.SetDesignSystem(M16FakeStyleProviders.GlassId));
        Assert.True(winA.SetColorScheme(ColorScheme.Dark));
        Assert.True(winA.SetDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Single(queue);
        Assert.Equal(0, invA.CallCount);
        Assert.Equal(M16FakeStyleProviders.DefaultId, winA.Current.EffectiveSystemId); // Path A: published hasn't changed yet.

        queue.Dequeue()();
        Assert.Equal(1, invA.CallCount);
        Assert.Equal(M16FakeStyleProviders.CompactId, winA.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Dark, winA.Current.EffectiveColorScheme);
        Assert.True((invA.LastImpact & (StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint | StyleImpact.PaletteOnly)) ==
                    (StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint | StyleImpact.PaletteOnly));

        // Setting Compact twice does zero extra work.
        Assert.True(winA.SetDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.True(winA.SetColorScheme(ColorScheme.Dark));
        Assert.Empty(queue);
        Assert.Equal(1, invA.CallCount);

        // Reentrant disposal of peer Window C inside Window B's invalidation callback delivers 0 callbacks to C.
        IWindowAppearanceHandle? winPeerC = null;
        var invPeerC = new FakeStyleInvalidationTarget();
        var reentrantB = new CallbackInvalidationTarget(() => winPeerC?.Dispose());
        using IWindowAppearanceHandle winPeerB = coordinator.AttachWindow(reentrantB);
        winPeerC = coordinator.AttachWindow(invPeerC);
        Assert.True(coordinator.SetDesignSystem(M16FakeStyleProviders.GlassId));
        Assert.Single(queue);
        queue.Dequeue()();
        Assert.True(winPeerC.IsDisposed);
        Assert.Equal(0, invPeerC.CallCount);
        Assert.Equal(1, reentrantB.CallCount);

        // Provider palette overrides are detected across design-system switches even at constant EffectiveColorScheme.
        ThemePalette customLight = ThemePalettes.Light;
        customLight.SetColor(ThemeColorId.Accent, new ThemeColorRgba(0.9f, 0.2f, 0.1f, 1f));
        var paletteProvider = new CustomPaletteProvider(DesignSystemId.FromName("Branded"), customLight, darkOverride: null);
        using var paletteCoord = new HostAppearanceCoordinator(
            [M16FakeStyleProviders.Default, paletteProvider],
            initialSystem: M16FakeStyleProviders.DefaultId,
            initialColorScheme: ColorScheme.Light,
            initialOsScheme: SystemColorScheme.Light,
            coalesceNotifications: false);
        var invPal = new FakeStyleInvalidationTarget();
        using IWindowAppearanceHandle winPal = paletteCoord.AttachWindow(invPal);
        Assert.True(HostAppearanceCoordinator.ThemePalettesEqual(ThemePalettes.Light, paletteCoord.ResolvePalette(winPal.ActiveProvider, SystemColorScheme.Light)));
        Assert.True(winPal.SetDesignSystem(paletteProvider.Id));
        Assert.Equal(1, invPal.CallCount);
        Assert.True((invPal.LastImpact & StyleImpact.PaletteOnly) != 0);
        Assert.True(HostAppearanceCoordinator.ThemePalettesEqual(customLight, paletteCoord.ResolvePalette(winPal.ActiveProvider, SystemColorScheme.Light)));
    }

    [Fact]
    public void MF4_ReentrantProviderReloadWithSameSystemIdStillHitsUiConvergenceGuard()
    {
        DesignSystemId id = DesignSystemId.FromName("Reload");
        uint version = 1;
        using var coordinator = new HostAppearanceCoordinator(
            [new CustomPaletteProvider(id, ThemePalettes.Light, null)],
            initialSystem: id,
            initialColorScheme: ColorScheme.Light,
            coalesceNotifications: true);

        void Reload()
        {
            version++;
            ThemePalette palette = version % 2 == 0 ? ThemePalettes.Dark : ThemePalettes.Light;
            Assert.True(coordinator.TryReloadProvider(new CustomPaletteProvider(id, palette, null, version)));
        }

        var target = new CallbackInvalidationTarget(Reload);
        using var window = coordinator.AttachWindow(target);
        Reload();
        Assert.Throws<InvalidOperationException>(coordinator.FlushPendingNotifications);
        Assert.Equal(32, target.CallCount);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void MF4_WorkerUpdatesAtEveryCallbackYieldAndRepostWithoutLosingTheLastChange(
        bool alternateWindows, bool inlineUi, bool supersedeUi)
    {
        int uiThread = Environment.CurrentManagedThreadId;
        var posts = new ConcurrentQueue<Action>();
        using var posted = new AutoResetEvent(false);
        int delivered = 0;
        int depth = 0;
        int maxDepth = 0;
        using var coordinator = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.Light,
            postToUiThread: action =>
            {
                if (inlineUi && delivered > 0 && Environment.CurrentManagedThreadId == uiThread)
                {
                    maxDepth = Math.Max(maxDepth, ++depth);
                    action();
                    depth--;
                }
                else
                {
                    posts.Enqueue(action);
                    posted.Set();
                }

                return true;
            },
            isUiThread: () => Environment.CurrentManagedThreadId == uiThread);

        // Force one fresh worker mutation during each delivery. Changing the same window stresses
        // the per-window loop. Alternating windows stresses the coordinator's outer loop.
        using var request = new AutoResetEvent(false);
        using var completed = new AutoResetEvent(false);
        IWindowAppearanceHandle? pinned = null;
        var target = new CallbackInvalidationTarget(() =>
        {
            Assert.Equal(uiThread, Environment.CurrentManagedThreadId);
            if (++delivered <= 64)
            {
                if (supersedeUi)
                {
                    Assert.True(pinned!.SetDesignSystem(M16FakeStyleProviders.CompactId));
                }

                request.Set();
                Assert.True(completed.WaitOne(TimeSpan.FromSeconds(10)));
                // Neither a same-value pin nor an unrelated app change originates the pending work.
                Assert.True(pinned!.SetDesignSystem(M16FakeStyleProviders.GlassId));
                Assert.True(coordinator.SetDesignSystem((delivered & 1) == 0
                    ? M16FakeStyleProviders.DefaultId
                    : M16FakeStyleProviders.CompactId));
            }
        });
        using IWindowAppearanceHandle first = coordinator.AttachWindow(target);
        using IWindowAppearanceHandle second = coordinator.AttachWindow(target);
        pinned = first;
        Assert.True(first.SetDesignSystem(M16FakeStyleProviders.GlassId));
        Assert.True(second.SetDesignSystem(M16FakeStyleProviders.GlassId));
        bool stop = false;
        var producer = new Thread(() =>
        {
            while (request.WaitOne() && !Volatile.Read(ref stop))
            {
                var window = alternateWindows && (delivered & 1) != 0 ? second : first;
                _ = window.SetColorScheme(window.Current.EffectiveColorScheme == SystemColorScheme.Light
                    ? ColorScheme.Dark
                    : ColorScheme.Light);
                if (supersedeUi)
                {
                    _ = first.SetDesignSystem(M16FakeStyleProviders.GlassId);
                }

                completed.Set();
            }
        })
        {
            IsBackground = true,
        };
        producer.Start();
        try
        {
            Assert.True(first.SetColorScheme(ColorScheme.Dark));
            foreach (int count in new[] { 32, 64, 65 })
            {
                Assert.True(posted.WaitOne(TimeSpan.FromSeconds(10)));
                Assert.Single(posts);
                Assert.True(posts.TryDequeue(out Action? flush));
                flush();
                Assert.Equal(count, delivered);
                Assert.Equal(count != 65, coordinator.HasPendingNotifications);
            }

            Assert.Empty(posts);
            Assert.Equal(inlineUi ? 1 : 0, maxDepth);
            Assert.Equal(SystemColorScheme.Dark, first.Current.EffectiveColorScheme);
            Assert.Equal(SystemColorScheme.Light, second.Current.EffectiveColorScheme);
        }
        finally
        {
            Volatile.Write(ref stop, true);
            request.Set();
            producer.Join();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MF4_NestedPumpDuringStandaloneFlushRearmsWorkerUpdate(bool throwDuringRepost)
    {
        int uiThread = Environment.CurrentManagedThreadId;
        var posts = new ConcurrentQueue<Action>();
        using var coordinator = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialColorScheme: ColorScheme.Light,
            postToUiThread: action =>
            {
                if (throwDuringRepost && Environment.CurrentManagedThreadId == uiThread)
                {
                    throw new InvalidOperationException("dispatcher failure");
                }

                posts.Enqueue(action);
                return true;
            },
            isUiThread: () => Environment.CurrentManagedThreadId == uiThread,
            coalesceNotifications: false);

        int callbacks = 0;
        IWindowAppearanceHandle? changing = null;
        var target = new CallbackInvalidationTarget(() =>
        {
            if (++callbacks == 1)
            {
                var worker = new Thread(() => changing!.SetColorScheme(ColorScheme.Light));
                worker.Start();
                worker.Join();
                Assert.True(posts.TryDequeue(out Action? nested));
                nested();
                if (throwDuringRepost)
                {
                    throw new InvalidOperationException("invalidation failure");
                }
            }
        });
        using IWindowAppearanceHandle window = coordinator.AttachWindow(target);
        changing = window;
        if (throwDuringRepost)
        {
            var fault = Assert.Throws<InvalidOperationException>(() => window.SetColorScheme(ColorScheme.Dark));
            Assert.Equal("invalidation failure", fault.Message);
            Assert.True(coordinator.HasPendingNotifications);
            coordinator.FlushPendingNotifications();
        }
        else
        {
            Assert.True(window.SetColorScheme(ColorScheme.Dark));
            Assert.Single(posts);
            Assert.True(posts.TryDequeue(out Action? pending));
            pending();
        }

        Assert.Equal(2, callbacks);
        Assert.Equal(SystemColorScheme.Light, window.Current.EffectiveColorScheme);
        Assert.False(coordinator.HasPendingNotifications);
    }

    [Fact]
    public void MF4_CrossThreadMarshalingCoalescedBurstNoLostWakeupAndDisposedShutdown()
    {
        int uiThreadId = Environment.CurrentManagedThreadId;
        var postedQueue = new ConcurrentQueue<Action>();
        int postCount = 0;

        using var coordinator = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.System,
            initialOsScheme: SystemColorScheme.Light,
            postToUiThread: action =>
            {
                Interlocked.Increment(ref postCount);
                postedQueue.Enqueue(action);
                return true;
            },
            isUiThread: () => Environment.CurrentManagedThreadId == uiThreadId,
            coalesceNotifications: true);

        int callbackThreadId = -1;
        int callbackCount = 0;
        var target = new CallbackInvalidationTarget(() =>
        {
            callbackThreadId = Environment.CurrentManagedThreadId;
            callbackCount++;
        });
        using IWindowAppearanceHandle win = coordinator.AttachWindow(target);

        // Mutate repeatedly from a background worker thread -> must NOT tear Current or invoke target off UI thread,
        // and must coalesce into a single queued UI dispatch action.
        int workerThreadId = -1;
        Exception? workerError = null;
        var worker = new Thread(() =>
        {
            try
            {
                workerThreadId = Environment.CurrentManagedThreadId;
                for (int i = 0; i < 64; i++)
                {
                    Assert.True(coordinator.SetDesignSystem(i % 2 == 0 ? M16FakeStyleProviders.CompactId : M16FakeStyleProviders.DefaultId));
                }

                Assert.True(coordinator.SetDesignSystem(M16FakeStyleProviders.CompactId));
                Assert.True(coordinator.SetColorScheme(ColorScheme.Dark));
            }
            catch (Exception ex)
            {
                workerError = ex;
            }
        })
        {
            IsBackground = true,
        };
        worker.Start();
        worker.Join();
        Assert.Null(workerError);

        Assert.NotEqual(uiThreadId, workerThreadId);
        Assert.Equal(0, callbackCount);
        Assert.Equal(M16FakeStyleProviders.GlassId, win.Current.EffectiveSystemId); // Still tear-free published Glass!
        Assert.Equal(1, Volatile.Read(ref postCount)); // Single coalesced post (zero queue growth).

        // Drain on UI thread -> executes on UI thread with final Compact / Dark state.
        while (postedQueue.TryDequeue(out Action? action))
        {
            action();
        }

        Assert.Equal(1, callbackCount);
        Assert.Equal(uiThreadId, callbackThreadId);
        Assert.Equal(M16FakeStyleProviders.CompactId, win.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Dark, win.Current.EffectiveColorScheme);

        // Concurrent burst while draining on UI thread: never drops final state (zero lost wakeups).
        var workerDone = new ManualResetEventSlim(false);
        var producer = new Thread(() =>
        {
            for (int i = 0; i < 200; i++)
            {
                _ = coordinator.SetDesignSystem(i % 2 == 0 ? M16FakeStyleProviders.GlassId : M16FakeStyleProviders.DefaultId);
                if ((i & 7) == 0)
                {
                    Thread.Yield();
                }
            }

            _ = coordinator.SetDesignSystem(M16FakeStyleProviders.CompactId);
            _ = coordinator.SetColorScheme(ColorScheme.Light);
            workerDone.Set();
        })
        {
            IsBackground = true,
        };
        producer.Start();

        while (!workerDone.IsSet || !postedQueue.IsEmpty)
        {
            if (postedQueue.TryDequeue(out Action? next))
            {
                next();
            }
            else
            {
                Thread.Yield();
            }
        }

        producer.Join();
        while (postedQueue.TryDequeue(out Action? remaining))
        {
            remaining();
        }

        Assert.Equal(M16FakeStyleProviders.CompactId, win.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Light, win.Current.EffectiveColorScheme);

        // Post failure (shutting down host returning false) resets _flushPosted cleanly without throwing.
        bool allowPosts = false;
        using var flakyCoord = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            postToUiThread: _ => allowPosts,
            isUiThread: () => true,
            coalesceNotifications: true);
        var flakyTarget = new FakeStyleInvalidationTarget();
        using IWindowAppearanceHandle flakyWin = flakyCoord.AttachWindow(flakyTarget);
        Assert.True(flakyWin.SetDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Equal(0, flakyTarget.CallCount);
        flakyWin.FlushPendingNotifications();
        Assert.Equal(1, flakyTarget.CallCount);

        // Disposing coordinator stops all future notifications and rejects new AttachWindow calls.
        coordinator.Dispose();
        Assert.True(coordinator.IsDisposed);
        Assert.True(win.IsDisposed);
        Assert.False(coordinator.SetDesignSystem(M16FakeStyleProviders.GlassId));
        Assert.False(coordinator.SetColorScheme(ColorScheme.Dark));
        coordinator.SetOsColorScheme(SystemColorScheme.Dark);
        Assert.Throws<ObjectDisposedException>(() => coordinator.AttachWindow(new FakeStyleInvalidationTarget()));
    }

    [Fact]
    public void R1_NonCoalescingAppSwitchesMixedCoalescingReentrantOrderAndExceptionRecovery()
    {
        // 1. Non-coalescing coordinator (coalesceNotifications: false): app-level SetDesignSystem, SetColorScheme,
        //    and SetOsColorScheme flush immediately without dropping notifications.
        var nonCoalescedQueue = new Queue<Action>();
        using var immCoord = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.System,
            initialOsScheme: SystemColorScheme.Light,
            postToUiThread: action =>
            {
                nonCoalescedQueue.Enqueue(action);
                return true;
            },
            isUiThread: () => true,
            coalesceNotifications: false);

        var immTarget = new FakeStyleInvalidationTarget();
        using IWindowAppearanceHandle immWin = immCoord.AttachWindow(immTarget);
        var coalTarget = new FakeStyleInvalidationTarget();
        using IWindowAppearanceHandle coalWin = immCoord.AttachWindow(coalTarget, coalesceNotifications: true);

        // App-level switch flushes immediate window right away while preserving coalescing sibling's deferred queue.
        Assert.True(immCoord.SetDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Equal(1, immTarget.CallCount);
        Assert.Equal(M16FakeStyleProviders.CompactId, immWin.Current.EffectiveSystemId);
        Assert.Equal(0, coalTarget.CallCount);
        Assert.Single(nonCoalescedQueue);

        Assert.True(immCoord.SetColorScheme(ColorScheme.Dark));
        Assert.Equal(2, immTarget.CallCount);
        Assert.Equal(SystemColorScheme.Dark, immWin.Current.EffectiveColorScheme);
        Assert.Equal(0, coalTarget.CallCount);
        Assert.Single(nonCoalescedQueue); // Still coalesced into a single posted action.

        Assert.True(immCoord.SetColorScheme(ColorScheme.System));
        Assert.Equal(3, immTarget.CallCount);
        immCoord.SetOsColorScheme(SystemColorScheme.Dark);
        Assert.Equal(4, immTarget.CallCount);
        Assert.Equal(SystemColorScheme.Dark, immWin.Current.EffectiveColorScheme);

        // Now flush the coalesced sibling -> receives ONE atomic update (Compact + Dark).
        nonCoalescedQueue.Dequeue()();
        Assert.Equal(1, coalTarget.CallCount);
        Assert.Equal(M16FakeStyleProviders.CompactId, coalWin.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Dark, coalWin.Current.EffectiveColorScheme);

        // 2. Reentrant SetColorScheme inside a non-coalescing window's primary target delivers strict monotonic
        //    version order without unbounded stack recursion; oscillating callbacks throw InvalidOperationException.
        var versions = new List<uint>();
        IWindowAppearanceHandle? reentrantHandle = null;
        bool triggeredOnce = false;
        var orderedTarget = new VersionRecordingTarget(v =>
        {
            versions.Add(v);
            if (!triggeredOnce)
            {
                triggeredOnce = true;
                _ = reentrantHandle!.SetColorScheme(ColorScheme.Light);
            }
        });
        reentrantHandle = immCoord.AttachWindow(orderedTarget, coalesceNotifications: false);
        Assert.True(reentrantHandle.SetDesignSystem(M16FakeStyleProviders.DefaultId));
        Assert.Equal(2, versions.Count);
        Assert.True(versions[0] < versions[1], "Reentrant per-window flush must preserve strict monotonic version order.");
        reentrantHandle.Dispose();

        IWindowAppearanceHandle? oscillatingHandle = null;
        bool flip = true;
        var oscillatingTarget = new CallbackInvalidationTarget(() =>
        {
            flip = !flip;
            _ = oscillatingHandle!.SetColorScheme(flip ? ColorScheme.Light : ColorScheme.Dark);
        });
        oscillatingHandle = immCoord.AttachWindow(oscillatingTarget, coalesceNotifications: false);
        Assert.Throws<InvalidOperationException>(() => oscillatingHandle.SetColorScheme(ColorScheme.Light));
        oscillatingHandle.Dispose();

        // 3. Throwing callback during FlushPendingNotifications must NOT wedge _flushPosted; peer window
        //    and subsequent mutations still flush cleanly. Also throwing dispatcher resets _flushPosted cleanly.
        var recoveryQueue = new Queue<Action>();
        bool failDispatcher = false;
        using var recCoord = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.Light,
            postToUiThread: action =>
            {
                if (failDispatcher)
                {
                    throw new InvalidOperationException("Simulated dispatcher fault.");
                }

                recoveryQueue.Enqueue(action);
                return true;
            },
            isUiThread: () => true,
            coalesceNotifications: true);

        bool shouldThrow = true;
        var throwingTarget = new CallbackInvalidationTarget(() =>
        {
            if (shouldThrow)
            {
                shouldThrow = false;
                throw new InvalidOperationException("Simulated callback fault.");
            }
        });
        var peerTarget = new FakeStyleInvalidationTarget();
        using IWindowAppearanceHandle winThrow = recCoord.AttachWindow(throwingTarget);
        using IWindowAppearanceHandle winPeer = recCoord.AttachWindow(peerTarget);

        Assert.True(recCoord.SetDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Single(recoveryQueue);
        Assert.Throws<InvalidOperationException>(() => recoveryQueue.Dequeue()());

        // Best-effort repost must have re-queued a flush for the remaining dirty peer window!
        Assert.Single(recoveryQueue);
        recoveryQueue.Dequeue()();
        Assert.Equal(1, peerTarget.CallCount);
        Assert.Equal(M16FakeStyleProviders.CompactId, winPeer.Current.EffectiveSystemId);

        // Dispatcher exception resets _flushPosted so subsequent switches post cleanly once dispatcher recovers.
        failDispatcher = true;
        Assert.Throws<InvalidOperationException>(() => recCoord.SetDesignSystem(M16FakeStyleProviders.DefaultId));
        failDispatcher = false;
        Assert.True(recCoord.SetColorScheme(ColorScheme.Dark));
        Assert.Single(recoveryQueue);
        recoveryQueue.Dequeue()();
        Assert.Equal(2, peerTarget.CallCount);
        Assert.Equal(M16FakeStyleProviders.DefaultId, winPeer.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Dark, winPeer.Current.EffectiveColorScheme);

        // 4. Reentrant app-level coordinator switch inside a non-coalescing handle's InvalidateStyles must NOT
        //    spin 32 no-op passes or throw; outer FlushSingleOnUiThread drains cleanly in monotonic order.
        bool appMutatedOnce = false;
        var reentrantAppVersions = new List<uint>();
        var reentrantAppTarget = new VersionRecordingTarget(v =>
        {
            reentrantAppVersions.Add(v);
            if (!appMutatedOnce)
            {
                appMutatedOnce = true;
                Assert.True(immCoord.SetColorScheme(ColorScheme.Light));
            }
        });
        using IWindowAppearanceHandle reentrantAppWin = immCoord.AttachWindow(reentrantAppTarget, coalesceNotifications: false);
        Assert.True(reentrantAppWin.SetDesignSystem(M16FakeStyleProviders.GlassId));
        Assert.Equal(2, reentrantAppVersions.Count);
        Assert.True(reentrantAppVersions[0] < reentrantAppVersions[1]);
        Assert.Equal(M16FakeStyleProviders.GlassId, reentrantAppWin.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Light, reentrantAppWin.Current.EffectiveColorScheme);

        // 5. Mixed immediate + coalesced coordinator with synchronous postToUiThread: reentrant
        //    FlushPendingNotifications during FlushImmediateWindowsOnUiThread must NOT wedge _flushPosted.
        using var syncMixedCoord = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.Light,
            postToUiThread: action =>
            {
                action();
                return true;
            },
            isUiThread: () => true,
            coalesceNotifications: true);

        var syncImmTarget = new CallbackInvalidationTarget(() =>
        {
            _ = syncMixedCoord.SetColorScheme(ColorScheme.Dark);
        });
        var syncCoalTarget = new FakeStyleInvalidationTarget();
        using IWindowAppearanceHandle syncImmWin = syncMixedCoord.AttachWindow(syncImmTarget, coalesceNotifications: false);
        using IWindowAppearanceHandle syncCoalWin = syncMixedCoord.AttachWindow(syncCoalTarget, coalesceNotifications: true);

        Assert.True(syncMixedCoord.SetDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Equal(M16FakeStyleProviders.CompactId, syncCoalWin.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Dark, syncCoalWin.Current.EffectiveColorScheme);
        Assert.True(syncCoalTarget.CallCount >= 1);

        // Subsequent coalesced switch still delivers (proving _flushPosted was not wedged).
        int beforeNextSwitch = syncCoalTarget.CallCount;
        Assert.True(syncMixedCoord.SetDesignSystem(M16FakeStyleProviders.DefaultId));
        Assert.True(syncCoalTarget.CallCount > beforeNextSwitch);
        Assert.Equal(M16FakeStyleProviders.DefaultId, syncCoalWin.Current.EffectiveSystemId);

        // 6. Inline flush that reentrantly dirties itself and throws keeps HasPendingNotifications == true
        //    so a subsequent FlushPendingNotifications() drains the remaining dirty state cleanly.
        bool faultOnce = true;
        IWindowAppearanceHandle? faultInlineWin = null;
        var faultInlineTarget = new CallbackInvalidationTarget(() =>
        {
            if (faultOnce)
            {
                faultOnce = false;
                _ = faultInlineWin!.SetColorScheme(ColorScheme.Light);
                throw new InvalidOperationException("Inline reentrant fault.");
            }
        });
        using var inlineFaultCoord = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.Dark,
            coalesceNotifications: false);
        faultInlineWin = inlineFaultCoord.AttachWindow(faultInlineTarget, coalesceNotifications: false);
        Assert.Throws<InvalidOperationException>(() => faultInlineWin.SetDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.True(inlineFaultCoord.HasPendingNotifications);
        inlineFaultCoord.FlushPendingNotifications();
        Assert.False(inlineFaultCoord.HasPendingNotifications);
        Assert.Equal(SystemColorScheme.Light, faultInlineWin.Current.EffectiveColorScheme);
        faultInlineWin.Dispose();
    }

    [Fact]
    public void D9a_ReviewR10_SuppressedCoalescedFlushDrainedAfterImmediateWindowReentrantSwitch()
    {
        HostAppearanceCoordinator? coord = null;
        bool switched = false;
        var immediateTarget = new CallbackInvalidationTarget(() =>
        {
            if (!switched)
            {
                switched = true;
                _ = coord!.SetColorScheme(ColorScheme.Dark);
            }
        });
        var coalescedTarget = new FakeStyleInvalidationTarget();

        // Synchronous dispatcher: postToUiThread invokes immediately on the UI thread.
        coord = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.Light,
            initialOsScheme: SystemColorScheme.Light,
            postToUiThread: static action =>
            {
                action();
                return true;
            },
            isUiThread: static () => true,
            coalesceNotifications: true);

        using (coord)
        {
            using IWindowAppearanceHandle immediateWin = coord.AttachWindow(immediateTarget, coalesceNotifications: false);
            using IWindowAppearanceHandle coalescedWin = coord.AttachWindow(coalescedTarget, coalesceNotifications: true);

            // Triggering immediateWin fires its callback which calls app-level SetColorScheme(Dark) while
            // _inlineImmediateFlushDepth > 0 suppresses the nested full flush; the drain after finally MUST flush coalescedWin!
            Assert.True(immediateWin.SetDesignSystem(M16FakeStyleProviders.CompactId));

            Assert.False(coord.HasPendingNotifications);
            Assert.Equal(SystemColorScheme.Dark, immediateWin.Current.EffectiveColorScheme);
            Assert.Equal(SystemColorScheme.Dark, coalescedWin.Current.EffectiveColorScheme);
            Assert.Equal(1, coalescedTarget.CallCount);
        }
    }

    [Fact]
    public void D9a_ReviewR12_Portable_OffUiThreadFlushPostsToUiThread()
    {
        bool onUiThread = true;
        int callbackThreadId = -1;
        var uiQueue = new Queue<Action>();
        var target = new CallbackInvalidationTarget(() => callbackThreadId = Environment.CurrentManagedThreadId);

        using var coord = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.Light,
            initialOsScheme: SystemColorScheme.Light,
            postToUiThread: action =>
            {
                uiQueue.Enqueue(action);
                return true;
            },
            isUiThread: () => onUiThread,
            coalesceNotifications: true);

        using IWindowAppearanceHandle handle = coord.AttachWindow(target);
        int mainThreadId = Environment.CurrentManagedThreadId;

        // Simulate worker thread calling SetColorScheme + FlushPendingNotifications on both handle and coordinator.
        onUiThread = false;
        int workerThreadId = -1;
        var worker = new Thread(() =>
        {
            workerThreadId = Environment.CurrentManagedThreadId;
            _ = handle.SetColorScheme(ColorScheme.Dark);
            handle.FlushPendingNotifications();
            coord.FlushPendingNotifications();
        });
        worker.Start();
        worker.Join();

        // Must NOT have invoked InvalidateStyles on the worker thread!
        Assert.Equal(-1, callbackThreadId);
        Assert.True(uiQueue.Count > 0);
        Assert.NotEqual(mainThreadId, workerThreadId);

        // Drain on UI thread -> callback runs on mainThreadId and publishes Dark!
        onUiThread = true;
        while (uiQueue.Count > 0)
        {
            uiQueue.Dequeue()();
        }

        Assert.Equal(mainThreadId, callbackThreadId);
        Assert.Equal(SystemColorScheme.Dark, handle.Current.EffectiveColorScheme);
    }

    [Fact]
    public void MF8_Portable_ZeroGcSteadyStateSwitchesNoOpsAndPaletteComparison()
    {
        var queue = new Queue<Action>();
        using var coordinator = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.System,
            initialOsScheme: SystemColorScheme.Light,
            postToUiThread: action =>
            {
                queue.Enqueue(action);
                return true;
            },
            isUiThread: () => true,
            coalesceNotifications: true);

        var invA = new FakeStyleInvalidationTarget();
        var invB = new FakeStyleInvalidationTarget();
        using IWindowAppearanceHandle winA = coordinator.AttachWindow(invA);
        using IWindowAppearanceHandle winB = coordinator.AttachWindow(invB);
        DesignSystemId unknown = DesignSystemId.FromName("UnknownSystem");

        // Warm up JIT, scratch arrays, and queue internal buffer.
        for (int w = 0; w < 8; w++)
        {
            RunAppearanceCycle(coordinator, winA, winB, unknown, queue);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            RunAppearanceCycle(coordinator, winA, winB, unknown, queue);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
    }

    private static void RunAppearanceCycle(
        HostAppearanceCoordinator coordinator,
        IWindowAppearanceHandle winA,
        IWindowAppearanceHandle winB,
        DesignSystemId unknown,
        Queue<Action> queue)
    {
        _ = winA.SetDesignSystem(unknown);
        _ = winA.SetDesignSystem(M16FakeStyleProviders.CompactId);
        _ = winA.SetColorScheme(ColorScheme.Dark);
        _ = winB.SetDesignSystem(M16FakeStyleProviders.GlassId);
        while (queue.Count > 0)
        {
            queue.Dequeue()();
        }

        _ = coordinator.SetDesignSystem(M16FakeStyleProviders.DefaultId);
        coordinator.SetOsColorScheme(SystemColorScheme.Dark);
        while (queue.Count > 0)
        {
            queue.Dequeue()();
        }

        _ = winA.ClearDesignSystemOverride();
        _ = winA.ClearColorSchemeOverride();
        _ = coordinator.SetDesignSystem(M16FakeStyleProviders.GlassId);
        coordinator.SetOsColorScheme(SystemColorScheme.Light);
        while (queue.Count > 0)
        {
            queue.Dequeue()();
        }

        _ = winA.Current;
        _ = winA.ActiveProvider;
        _ = winA.TryGetProvider(M16FakeStyleProviders.CompactId, out IStyleProvider? found);
        _ = found;
        ThemePalette p1 = coordinator.ResolvePalette(winA.ActiveProvider, SystemColorScheme.Light);
        ThemePalette p2 = coordinator.ResolvePalette(winB.ActiveProvider, SystemColorScheme.Dark);
        _ = HostAppearanceCoordinator.ThemePalettesEqual(in p1, in p2);
    }

    private sealed class InvalidIdProvider : IStyleProvider
    {
        public DesignSystemId Id => DesignSystemId.None;
        public string Name => "Invalid";
        public uint Version => 1u;
        public bool HasTarget(StyleTargetId target) => false;
        public bool HasPublicClass(StyleClassId classId) => false;
        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact) => false;
        public bool TryApplyPublicClass(StyleClassId classId, StyleConditionBucket state, StyleBreakpointBucket breakpoint, ref StyleOverride target, ref StyleImpact impact) => false;
    }

    private sealed class CustomPaletteProvider(DesignSystemId id, ThemePalette? lightOverride, ThemePalette? darkOverride, uint version = 1u) : IStyleProvider
    {
        public DesignSystemId Id => id;
        public string Name => "Custom";
        public uint Version => version;
        public ThemePalette? LightPaletteOverride => lightOverride;
        public ThemePalette? DarkPaletteOverride => darkOverride;
        public bool HasTarget(StyleTargetId target) => false;
        public bool HasPublicClass(StyleClassId classId) => false;
        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact) => false;
        public bool TryApplyPublicClass(StyleClassId classId, StyleConditionBucket state, StyleBreakpointBucket breakpoint, ref StyleOverride target, ref StyleImpact impact) => false;
    }

    private sealed class CallbackInvalidationTarget(Action onInvalidate) : IStyleInvalidationTarget
    {
        public int CallCount { get; private set; }

        public void InvalidateStyles(uint version, StyleImpact impact)
        {
            if (impact == StyleImpact.None)
            {
                return;
            }

            CallCount++;
            onInvalidate();
        }
    }

    private sealed class VersionRecordingTarget(Action<uint> onVersion) : IStyleInvalidationTarget
    {
        public void InvalidateStyles(uint version, StyleImpact impact)
        {
            if (impact == StyleImpact.None)
            {
                return;
            }

            onVersion(version);
        }
    }
}
