using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using Ravia.Bridge;
using Ravia.Host;
using Ravia.Host.MacOS.Bridge;
using Ravia.Navigation;
using Xunit;

namespace Ravia.Tests;

[JsonSerializable(typeof(LaneDW3cRestorationTests.SampleDraftPayload))]
internal partial class LaneDW3cRestorationJsonContext : JsonSerializerContext;

public sealed class LaneDW3cRestorationTests
{
    public sealed record SampleDraftPayload(string PromoCode, int Quantity);

    private sealed class DummyRouteComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder builder, ComponentId selfId)
        {
            _ = builder;
            _ = selfId;
        }
    }

    private sealed class ObjectParticipant(string key, string value) : IRestorationParticipant
    {
        public void SaveState(IRestorationWriter writer) => _ = writer.TrySetString(key, value);
    }

    private static RouteRegistry CreateTestRoutes() =>
        new RouteRegistry()
            .Map("/catalog", static _ => new DummyRouteComponent(), new RouteOptions(BranchId: "shop"))
            .Map("/item/{id}", static _ => new DummyRouteComponent(), new RouteOptions(ParentPath: "/catalog", BranchId: "shop"))
            .Map("/checkout", static _ => new DummyRouteComponent(), new RouteOptions(ParentPath: "/catalog", BranchId: "shop"))
            .Map("/profile", static _ => new DummyRouteComponent(), new RouteOptions(BranchId: "account"))
            .Map("/settings", static _ => new DummyRouteComponent(), new RouteOptions(ParentPath: "/profile", BranchId: "account"));

    // ---- MF #1 ----

    [Fact]
    public void Restoration_ProcessDeathRoundTrip_OneShotConsume_AndNavPopTransitionPreservation()
    {
        RouteRegistry routes = CreateTestRoutes();
        using var shell = new ShellNavigationController(
            routes,
            [new ShellBranch("shop", "/catalog"), new ShellBranch("account", "/profile")]);

        // Build depth-3 stack on branch 0 ("shop") and depth-2 on branch 1 ("account"), active = "shop".
        shell.GetBranchController(0).Push("/item/42");
        shell.GetBranchController(0).Push("/checkout");
        Assert.True(shell.TrySelectBranchSync(1));
        shell.GetBranchController(1).Push("/settings");
        Assert.True(shell.TrySelectBranchSync(0));

        var scroll = new RaviaScrollController();
        scroll.SyncMetrics(offsetX: 12f, offsetY: 480f, viewportWidth: 390f, viewportHeight: 700f, contentWidth: 390f, contentHeight: 2000f);

        using var restoration = new InMemoryRestorationState();
        int stateSavedEvents = 0;
        restoration.StateSaved += () => stateSavedEvents++;

        using IDisposable reg = restoration.RegisterParticipant("checkout", writer =>
        {
            Assert.Equal(RestorationWriteStatus.Ok, NavigationRestoration.Save(shell, writer, "shell"));
            Assert.Equal(RestorationWriteStatus.Ok, ScrollRestoration.Save(scroll, writer, "feed"));
            Assert.Equal(RestorationWriteStatus.Ok, writer.TrySetString("draft", "Leave at front porch"));
            Assert.Equal(RestorationWriteStatus.Ok, writer.TrySetJson("dto", new SampleDraftPayload("SAVE20", 3), LaneDW3cRestorationJsonContext.Default.SampleDraftPayload));
        });

        byte[] snapshot = restoration.SimulateProcessDeath();
        Assert.Equal(1, stateSavedEvents);
        Assert.True(snapshot.Length > RaviaRestorationCodec.HeaderBytes);
        Assert.True(RaviaRestorationCodec.IsValidSnapshot(snapshot));
        Assert.True(restoration.HasRestoredState);
        Assert.True(restoration.ContainsBucket("checkout"));

        // Non-destructive inspection leaves the bucket available for one-shot consumption.
        Assert.True(restoration.TryGetBucket("checkout", out IRestorationReader? peekReader));
        Assert.True(peekReader.ContainsKey("draft"));
        Assert.True(restoration.ContainsBucket("checkout"));

        // Cold-launch restore via primary one-shot TryConsumeBucket API.
        using var restoredShell = new ShellNavigationController(
            routes,
            [new ShellBranch("shop", "/catalog"), new ShellBranch("account", "/profile")]);
        var restoredScroll = new RaviaScrollController();

        Assert.True(restoration.TryConsumeBucket("checkout", out IRestorationReader? reader));
        Assert.False(restoration.ContainsBucket("checkout"));
        Assert.False(restoration.HasRestoredState);

        // Subsequent remount in the same live session must NOT replay stale cold-boot state.
        Assert.False(restoration.TryConsumeBucket("checkout", out IRestorationReader? secondReader));
        Assert.Null(secondReader);

        Assert.True(NavigationRestoration.TryRestore(restoredShell, reader, "shell"));
        Assert.True(ScrollRestoration.TryRestore(restoredScroll, reader, "feed"));
        Assert.True(reader.TryGetString("draft", out string? restoredDraft));
        Assert.Equal("Leave at front porch", restoredDraft);
        Assert.True(reader.TryGetJson("dto", LaneDW3cRestorationJsonContext.Default.SampleDraftPayload, out SampleDraftPayload? restoredDto));
        Assert.Equal(new SampleDraftPayload("SAVE20", 3), restoredDto);

        Assert.Equal("shop", restoredShell.ActiveBranch.Id);
        NavigationController shopNav = restoredShell.GetBranchController(0);
        Assert.Equal(3, shopNav.Depth);
        Assert.Equal("/catalog", shopNav.Entries[0].Path);
        Assert.Equal("/item/42", shopNav.Entries[1].Path);
        Assert.Equal("/checkout", shopNav.Entries[2].Path);
        Assert.Equal(2, restoredShell.GetBranchController(1).Depth);
        Assert.Equal("/settings", restoredShell.GetBranchController(1).CurrentPath);

        // Verify transition preservation: index 0 is None, indices 1..N-1 are Auto, and no cold-boot entrance transition ran.
        Assert.Equal(NavTransitionKind.None, shopNav.Entries[0].Transition);
        Assert.Equal(NavTransitionKind.Auto, shopNav.Entries[1].Transition);
        Assert.Equal(NavTransitionKind.Auto, shopNav.Entries[2].Transition);
        Assert.Null(shopNav.OutgoingEntry);
        Assert.Equal(NavTransitionDirection.None, shopNav.TransitionDirection);

        // Popping from restored depth-3 stack animates Back cleanly!
        Assert.True(shopNav.Pop());
        Assert.Equal("/item/42", shopNav.CurrentPath);
        Assert.Equal(NavTransitionDirection.Pop, shopNav.TransitionDirection);
        Assert.Equal(NavTransitionKind.Auto, shopNav.ActiveTransitionKind);
        Assert.NotNull(shopNav.OutgoingEntry);

        // Pending scroll command targets restored offset.
        ScrollPendingCommand pending = restoredScroll.PeekPendingCommand();
        Assert.Equal(ScrollCommandKind.ScrollTo, pending.Kind);
        Assert.Equal(12f, pending.X);
        Assert.Equal(480f, pending.Y);

        // Corrupt bytes fail gracefully without throwing.
        Assert.False(restoration.LoadRawSnapshot([0x01, 0x02, 0x03]));
        Assert.False(RaviaRestorationCodec.IsValidSnapshot([0x52, 0x56, 0x52, 0x53, 99, 0, 0, 0, 0])); // bad version
        byte[] truncated = snapshot[..(snapshot.Length - 2)];
        Assert.False(RaviaRestorationCodec.IsValidSnapshot(truncated));

        // Stale/removed routes drop gracefully while preserving valid routes; all-invalid leaves stack intact.
        using var upgradeNav = new NavigationController(routes, initialPath: "/catalog");
        Assert.True(upgradeNav.RestoreStack(["/catalog", "/obsolete/v1/screen", "/item/42"]));
        Assert.Equal(2, upgradeNav.Depth);
        Assert.Equal("/catalog", upgradeNav.Entries[0].Path);
        Assert.Equal("/item/42", upgradeNav.Entries[1].Path);
        Assert.False(upgradeNav.RestoreStack(["/does/not/exist", "/also/gone"]));
        Assert.Equal(2, upgradeNav.Depth);
        Assert.Equal("/item/42", upgradeNav.CurrentPath);
    }

    // ---- MF #2 ----

    [Fact]
    public void Restoration_ByteBudgetQuota_RejectsOversizedWrites_PreventsBinderOverflow()
    {
        // Default options normalize to 128 KiB total / 64 KiB entry cap.
        RestorationOptions defaultNorm = default(RestorationOptions).Normalize();
        Assert.Equal(128 * 1024, defaultNorm.MaxTotalBytes);
        Assert.Equal(64 * 1024, defaultNorm.MaxEntryBytes);

        // Custom small quota (4 KiB total, 1 KiB max entry) enforced live on TrySet*.
        using var restoration = new InMemoryRestorationState(new RestorationOptions(MaxTotalBytes: 4 * 1024, MaxEntryBytes: 1024));
        Assert.Equal(4 * 1024, restoration.MaxTotalBytes);

        RestorationWriteStatus oversizedEntryStatus = RestorationWriteStatus.Ok;
        RestorationWriteStatus quotaExceededStatus = RestorationWriteStatus.Ok;
        RestorationWriteStatus invalidKeyStatus = RestorationWriteStatus.Ok;
        int okWrites = 0;

        using IDisposable reg = restoration.RegisterParticipant("quota", writer =>
        {
            invalidKeyStatus = writer.TrySetString("   ", "bad");

            byte[] tooBigEntry = new byte[1025];
            oversizedEntryStatus = writer.TrySetBytes("oversized", tooBigEntry);

            byte[] chunk = new byte[900];
            for (int i = 0; i < 8; i++)
            {
                RestorationWriteStatus st = writer.TrySetBytes($"chunk_{i}", chunk);
                if (st == RestorationWriteStatus.Ok)
                {
                    okWrites++;
                }
                else
                {
                    quotaExceededStatus = st;
                    break;
                }
            }
        });

        byte[] snapshot = restoration.CaptureSnapshot();
        Assert.Equal(RestorationWriteStatus.InvalidKey, invalidKeyStatus);
        Assert.Equal(RestorationWriteStatus.EntryTooLarge, oversizedEntryStatus);
        Assert.Equal(RestorationWriteStatus.QuotaExceeded, quotaExceededStatus);
        Assert.True(okWrites >= 3);
        Assert.True(snapshot.Length <= 4 * 1024);
        Assert.True(RaviaRestorationCodec.IsValidSnapshot(snapshot, 4 * 1024));
    }

    [Fact]
    public void Restoration_AllScalarTypes_OverwriteRemove_FaultIsolation_AndClear()
    {
        using var restoration = new InMemoryRestorationState();
        using IDisposable reg1 = restoration.RegisterParticipant("scalars", writer =>
        {
            Assert.Equal(RestorationWriteStatus.Ok, writer.TrySetInt32("i32", -42));
            Assert.Equal(RestorationWriteStatus.Ok, writer.TrySetInt64("i64", 9_000_000_000L));
            Assert.Equal(RestorationWriteStatus.Ok, writer.TrySetSingle("f32", 3.5f));
            Assert.Equal(RestorationWriteStatus.Ok, writer.TrySetDouble("f64", 123.456));
            Assert.Equal(RestorationWriteStatus.Ok, writer.TrySetBoolean("b", true));
            Assert.Equal(RestorationWriteStatus.Ok, writer.TrySetBytes("raw", [1, 2, 3, 4]));
            Assert.Equal(RestorationWriteStatus.Ok, writer.TrySetStringList("list", ["a", "b", "c"]));
            Assert.Equal(RestorationWriteStatus.Ok, writer.TrySetString("temp", "remove-me"));
            Assert.Equal(RestorationWriteStatus.Ok, writer.TrySetString("temp", null)); // removes key & reclaims bytes
            Assert.Equal(RestorationWriteStatus.Ok, writer.TrySetString("overwrite", "v1"));
            Assert.Equal(RestorationWriteStatus.Ok, writer.TrySetString("overwrite", "version-2"));
        });
        using IDisposable regThrowing = restoration.RegisterParticipant("faulty", _ => throw new InvalidOperationException("boom"));
        using IDisposable regObj = restoration.RegisterParticipant("obj", new ObjectParticipant("k", "v"));

        byte[] snap = restoration.SimulateProcessDeath();
        Assert.True(RaviaRestorationCodec.IsValidSnapshot(snap));

        Assert.True(restoration.TryConsumeBucket("scalars", out IRestorationReader? reader));
        Assert.True(reader.TryGetInt32("i32", out int i32) && i32 == -42);
        Assert.True(reader.TryGetInt64("i64", out long i64) && i64 == 9_000_000_000L);
        Assert.True(reader.TryGetSingle("f32", out float f32) && MathF.Abs(f32 - 3.5f) < 0.0001f);
        Assert.True(reader.TryGetDouble("f64", out double f64) && Math.Abs(f64 - 123.456) < 0.0001);
        Assert.True(reader.TryGetBoolean("b", out bool b) && b);
        Assert.True(reader.TryGetBytes("raw", out byte[]? raw) && raw.AsSpan().SequenceEqual([(byte)1, (byte)2, (byte)3, (byte)4]));
        Assert.True(reader.TryGetStringList("list", out string[]? list) && list.SequenceEqual(["a", "b", "c"]));
        Assert.False(reader.ContainsKey("temp"));
        Assert.True(reader.TryGetString("overwrite", out string? ov) && ov == "version-2");

        Assert.True(restoration.TryConsumeBucket("obj", out IRestorationReader? objReader));
        Assert.True(objReader.TryGetString("k", out string? val) && val == "v");

        // Clear clears buckets and notifies host source.
        _ = restoration.SimulateProcessDeath();
        Assert.True(restoration.HasRestoredState);
        restoration.Clear();
        Assert.False(restoration.HasRestoredState);
        Assert.Equal(1, restoration.ClearCount);

        // Unsupported fallback returns safe defaults without allocating.
        IRestorationState unsupported = UnsupportedRestorationState.Instance;
        Assert.False(unsupported.IsSupported);
        Assert.False(unsupported.HasRestoredState);
        Assert.False(unsupported.ContainsBucket("any"));
        Assert.False(unsupported.TryConsumeBucket("any", out IRestorationReader? none));
        Assert.Null(none);
        Assert.True(unsupported.CaptureSnapshot().Length == RaviaRestorationCodec.HeaderBytes);
        unsupported.Clear();
    }

    [Fact]
    public void ScrollRestoration_TryReadOffsets_SupportsAsyncVirtualizeDeferral()
    {
        var scroll = new RaviaScrollController();
        scroll.SyncMetrics(offsetX: 0f, offsetY: 640f, viewportWidth: 400f, viewportHeight: 800f, contentWidth: 400f, contentHeight: 4000f);

        using var restoration = new InMemoryRestorationState();
        using IDisposable reg = restoration.RegisterParticipant("feed", w => _ = ScrollRestoration.Save(scroll, w, "list"));
        _ = restoration.SimulateProcessDeath();

        Assert.True(restoration.TryConsumeBucket("feed", out IRestorationReader? reader));
        Assert.True(ScrollRestoration.TryReadOffsets(reader, "list", out float x, out float y));
        Assert.Equal(0f, x);
        Assert.Equal(640f, y);
    }

    [Fact]
    public void HostRestorationState_SharedBucketClearedToEmpty_AndMaxBuckets256Guard_WorkCleanly()
    {
        // 1. Shared bucket populated by P1 then cleared to empty by P2 must NOT crash EncodeBuckets.
        using var sharedTest = new InMemoryRestorationState();
        using IDisposable p1 = sharedTest.RegisterParticipant("shared", static w => _ = w.TrySetString("k", "value"));
        using IDisposable p2 = sharedTest.RegisterParticipant("shared", static w => _ = w.TrySetString("k", null));

        byte[] emptySnap = sharedTest.CaptureSnapshot();
        Assert.Equal(RaviaRestorationCodec.HeaderBytes, emptySnap.Length);
        Assert.True(RaviaRestorationCodec.IsValidSnapshot(emptySnap));

        // Adding a third participant after P2 cleared the shared bucket re-charges bucket overhead cleanly.
        using IDisposable p3 = sharedTest.RegisterParticipant("shared", static w => _ = w.TrySetString("k2", "revived"));
        byte[] revivedSnap = sharedTest.SimulateProcessDeath();
        Assert.True(RaviaRestorationCodec.IsValidSnapshot(revivedSnap));
        Assert.True(sharedTest.TryConsumeBucket("shared", out IRestorationReader? revivedReader));
        Assert.True(revivedReader.TryGetString("k2", out string? revivedVal) && revivedVal == "revived");

        // 2. Write-time MaxBuckets (256) guard returns QuotaExceeded on the 257th distinct bucket.
        using var maxBucketTest = new InMemoryRestorationState(new RestorationOptions(MaxTotalBytes: 256 * 1024));
        var regs = new List<IDisposable>(260);
        var statuses = new RestorationWriteStatus[260];
        var remainingOnOverflow = -1;
        try
        {
            for (int i = 0; i < 260; i++)
            {
                int idx = i;
                regs.Add(maxBucketTest.RegisterParticipant($"b{idx}", w =>
                {
                    if (idx == RaviaRestorationCodec.MaxBuckets)
                    {
                        remainingOnOverflow = w.RemainingBytes;
                    }

                    statuses[idx] = w.TrySetInt32("v", idx);
                }));
            }

            byte[] snap = maxBucketTest.CaptureSnapshot();
            Assert.True(RaviaRestorationCodec.IsValidSnapshot(snap, 256 * 1024));
            for (int i = 0; i < RaviaRestorationCodec.MaxBuckets; i++)
            {
                Assert.Equal(RestorationWriteStatus.Ok, statuses[i]);
            }

            Assert.Equal(0, remainingOnOverflow);
            for (int i = RaviaRestorationCodec.MaxBuckets; i < 260; i++)
            {
                Assert.Equal(RestorationWriteStatus.QuotaExceeded, statuses[i]);
            }
        }
        finally
        {
            for (int i = 0; i < regs.Count; i++)
            {
                regs[i].Dispose();
            }
        }
    }

    [Fact]
    public void UseMacOsBridge_PreservesCustomUseRestorationOptionsFromHostSource()
    {
        var customOptions = new RestorationOptions(MaxTotalBytes: 16 * 1024, MaxEntryBytes: 2 * 1024).Normalize();
        using var hostSource = new MacOsRestorationHostSource("ravia-test-budget", customOptions);
        var hostContext = new RestorationStubHostContext(hostSource);

        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseRestoration(customOptions)
            .UseMacOsBridge()
            .BuildConfiguration();

        using var services = new RaviaBridgeServices();
        services.RegisterOrUpdateDefault<IRestorationState>(() => new HostRestorationState(hostSource, customOptions));
        using var extTextures = new ExternalTextureHost(static a => { a(); return true; });
        var pluginDisposables = new List<IDisposable>();
        _ = config.ApplyToHost(hostContext, services, extTextures, pluginDisposables);

        Assert.Equal(16 * 1024, services.Restoration.MaxTotalBytes);
    }

    private sealed class RestorationStubHostContext(IRestorationHostSource source) : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "ravia-test-budget";
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 320f; height = 240f; }

        public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        {
            if (source is TExtension typed)
            {
                extension = typed;
                return true;
            }

            extension = null;
            return false;
        }
    }
}
