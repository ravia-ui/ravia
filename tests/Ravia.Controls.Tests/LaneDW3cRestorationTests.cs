using System.Text.Json.Serialization;
using Ravia.Bridge;
using Ravia.Navigation;
using Xunit;

namespace Ravia.Controls.Tests;

[JsonSerializable(typeof(LaneDW3cRestorationTests.SampleDraftPayload))]
internal partial class LaneDW3cRestorationJsonContext : JsonSerializerContext;

public sealed class LaneDW3cRestorationTests
{
    public sealed record SampleDraftPayload(string PromoCode, int Quantity);

    private sealed class DummyRouteComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder builder)
        {
            _ = builder;
        }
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

}
