using Ravia.Three.Addons.Components;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

/// <summary>Plan m10c F3a-4, row 2: changes at every stage of a load never show a late model and leave nothing behind.</summary>
public sealed class GltfSlotTests
{
    public enum Stage
    {
        Queued,
        Reading,
        Finished,
    }

    public enum Change
    {
        Swap,
        SwapBack,
        Reload,
        Remove,
        Unmount,
        HotReload,
    }

    public static TheoryData<Stage, Change, bool> Cases()
    {
        var cases = new TheoryData<Stage, Change, bool>();
        foreach (Stage stage in Enum.GetValues<Stage>())
            foreach (Change change in Enum.GetValues<Change>())
                foreach (bool inline in (bool[])[false, true])
                    cases.Add(stage, change, inline);
        return cases;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void AChangeDuringALoadWins(Stage stage, Change change, bool inline)
    {
        using var files = new GltfFiles();
        int taken = 0;
        while (stage == Stage.Queued && AssetWorker.Requests.Wait(0)) taken++;
        try
        {
            files.Hold();
            var page = new GltfPage { Src = GltfFiles.Scene, Open = files.Open };
            using var rig = new GltfRig<GltfPage>(page, inline);
            rig.Until(() => stage == Stage.Queued ? GltfLoadQueue.Count == 1 : files.IsReading);
            if (stage == Stage.Finished)
            {
                // The worker is done and its post waits: nobody steps.
                while (rig.HasPosts) rig.Step();
                files.Go();
                Assert.True(SpinWait.SpinUntil(() => rig.HasPosts && AssetWorker.Worker.CurrentCount == 1, 10_000));
            }

            switch (change)
            {
                case Change.Swap:
                    page.Set(p => p.Src = GltfFiles.Other);
                    break;
                case Change.SwapBack:
                    page.Set(p => p.Src = GltfFiles.Other);
                    _ = rig.Canvas.Frame();
                    page.Set(p => p.Src = GltfFiles.Scene);
                    break;
                case Change.Reload:
                    page.Model!.Reload();
                    page.Model.Reload();
                    break;
                case Change.Remove:
                    page.Set(p => p.Show = false);
                    break;
                case Change.Unmount:
                    rig.Unmount();
                    break;
                case Change.HotReload:
                    RaviaHotReloadRegistry.NotifyHotReload([typeof(string)]);
                    break;
            }

            _ = rig.Canvas.Frame();
            files.Go();
            for (; taken > 0; taken--) AssetWorker.Requests.Release();
            GltfLoadQueue.Signal();
            if (change is Change.Remove or Change.Unmount)
            {
                rig.Settle(100);
                Assert.Empty(page.Models);
            }
            else
            {
                rig.Until(() => page.Model!.Asset is not null && rig.Canvas.IsIdle);
                rig.Settle();
                Assert.Same(Assert.Single(page.Models), page.Model!.Asset);
                Assert.Equal(change == Change.Swap, HasTexture(page.Models[0]));
                Assert.Equal(0, page.BadFrames);
            }

            Assert.Empty(page.Errors);
            rig.AssertClean();
        }
        finally
        {
            for (; taken > 0; taken--) AssetWorker.Requests.Release();
        }
    }

    [Theory]
    [InlineData("throw", false)]
    [InlineData("throw", true)]
    [InlineData("reload", false)]
    [InlineData("reload", true)]
    [InlineData("swap", false)]
    [InlineData("swap", true)]
    [InlineData("unmount", false)]
    [InlineData("unmount", true)]
    public void OnLoadMayDoAnything(string what, bool inline)
    {
        using var files = new GltfFiles();
        var page = new GltfPage { Src = GltfFiles.Scene, Open = files.Open };
        using var rig = new GltfRig<GltfPage>(page, inline);
        page.WhenLoaded = _ =>
        {
            page.WhenLoaded = null;
            switch (what)
            {
                case "throw": throw new InvalidOperationException("app code");
                case "reload": page.Model!.Reload(); break;
                case "swap": page.Set(p => p.Src = GltfFiles.Other); break;
                default: rig.Unmount(); break;
            }
        };
        if (what == "throw")
        {
            // The host's handler sees it, and the model is there all the same.
            Assert.Equal("app code", Assert.Throws<InvalidOperationException>(() => rig.Until(() => false)).Message);
            rig.Until(() => page.Model!.Asset?.Scene.Parent is not null);
            Assert.Single(page.Models);
        }
        else if (what == "unmount")
        {
            rig.Until(() => page.Models.Count == 1);
            Assert.Null(page.Model!.Asset);
        }
        else
        {
            rig.Until(() => page.Models.Count == 2 && page.Model!.Asset?.Scene.Parent is not null);
            Assert.Same(page.Models[1], page.Model!.Asset);
            Assert.Null(page.Models[0].Scene.Parent);
            Assert.Equal(0, page.BadFrames);
        }

        rig.AssertClean();
    }

    [Fact]
    public void OneCallbackThatThrowsDoesNotKeepTheOthersFromTheirModel()
    {
        using var files = new GltfFiles();
        files.Hold();
        var page = new GltfPage { Src = GltfFiles.Scene, Open = files.Open, Many = [GltfFiles.Scene, GltfFiles.Scene] };
        using var rig = new GltfRig<GltfPage>(page);
        rig.Until(() => files.IsReading);
        rig.Settle();
        page.WhenLoaded = _ => throw new InvalidOperationException("app code");
        files.Go();
        Assert.Throws<InvalidOperationException>(() => rig.Until(() => false));
        rig.Until(() => page.ManyModels.Count == 2 && page.Model!.Asset is not null);
        Assert.Equal(1, files.Opens);
        rig.AssertClean();
    }

    [Fact]
    public void AFinishedModelStaysDuringAHotReloadAndIsReplacedByReload()
    {
        using var files = new GltfFiles();
        var page = new GltfPage { Src = GltfFiles.Scene, Open = files.Open };
        using var rig = new GltfRig<GltfPage>(page);
        rig.Until(() => page.Model!.Asset is not null);
        GltfAsset first = page.Model!.Asset!;
        RaviaHotReloadRegistry.NotifyHotReload([typeof(string)]);
        rig.Settle();
        Assert.Same(first, page.Model.Asset);
        long loaded = rig.Leaked;

        page.Model.Reload();
        Assert.True(page.Model.IsLoading);
        rig.Until(() => page.Models.Count == 2 && !page.Model.IsLoading);
        rig.Settle();
        Assert.NotSame(first, page.Model.Asset);
        Assert.Null(first.Scene.Parent);
        Assert.Equal(loaded, rig.Leaked);
        Assert.Equal(0, page.BadFrames);
        rig.AssertClean();
    }

    [Fact]
    public void TheHookLoadsForAComponentOfYourOwn()
    {
        using var loop = new DocumentTests.Loop();
        using var files = new GltfFiles();
        long assets = F3Admission.Assets.Used;
        int changed = 0;
        var loader = new GLTFLoader(files.Open, loop.Manager);
        using (var slot = new GltfSlot(() => changed++))
        {
            slot.Reload();
            Assert.False(slot.IsLoading);
            Assert.Same(slot, GltfHooks.UseGltf(slot, loader, GltfFiles.Scene));
            Assert.True(slot.IsLoading);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) _ = GltfHooks.UseGltf(slot, loader, GltfFiles.Scene);
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
            loop.Wait(() => changed == 1);
            Assert.Same(slot.Asset!.Scene, slot.Scene);
            Assert.False(slot.IsLoading);

            // A second loader, whose manager ends while it reads: no error and no endless wait.
            LoadingManager other = loop.NewManager();
            files.Hold();
            _ = GltfHooks.UseGltf(slot, new GLTFLoader(files.Open, other), GltfFiles.Scene);
            Assert.Null(slot.Scene);
            loop.Wait(() => files.IsReading);
            other.Dispose();
            files.Go();
            Assert.False(slot.IsLoading);
            Assert.Null(slot.Error);

            // Back on the living one: the lost end of the old load does not block it.
            _ = GltfHooks.UseGltf(slot, loader, GltfFiles.Missing);
            loop.Wait(() => slot.Error is not null);
            Assert.Equal("MissingAsset", slot.Error!.Code);
        }

        loop.Wait(() => F3Admission.Assets.Used == assets && AssetWorker.Requests.CurrentCount == 5);
        Assert.Equal(2, changed);
    }

    [Fact]
    public void AfterARefusedPostReloadTriesAgain()
    {
        using var loop = new DocumentTests.Loop { RejectPosts = true };
        using var files = new GltfFiles();
        GltfSlot? again = null;
        var loader = new GLTFLoader(files.Open, loop.Manager);
        using var slot = again = new GltfSlot(() => GltfHooks.UseGltf(again!, loader, GltfFiles.Scene));
        _ = GltfHooks.UseGltf(slot, loader, GltfFiles.Scene);
        Assert.True(SpinWait.SpinUntil(() => !slot.IsLoading, 5000));
        Assert.Null(slot.Error);
        Assert.Equal(0, files.Opens);
        loop.RejectPosts = false;
        slot.Reload();
        Assert.True(slot.IsLoading);
        loop.Wait(() => slot.Asset is not null);
    }

    /// <summary>The end of a cancelled load gets lost: the slot does not wait for it forever.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AfterALostEndReloadTriesAgain(bool elsewhere)
    {
        using var loop = new DocumentTests.Loop();
        using var files = new GltfFiles();
        GltfSlot? again = null;
        var loader = new GLTFLoader(files.Open, loop.Manager);
        using var slot = again = new GltfSlot(() => GltfHooks.UseGltf(again!, loader, GltfFiles.Scene));
        files.Hold();
        _ = GltfHooks.UseGltf(slot, loader, GltfFiles.Scene);
        loop.Wait(() => files.IsReading);
        loop.RejectPosts = !elsewhere;
        loop.PostElsewhere = elsewhere;
        slot.Reload();
        Assert.True(SpinWait.SpinUntil(() => !slot.IsLoading, 5000));
        files.Go();
        loop.RejectPosts = loop.PostElsewhere = false;
        slot.Reload();
        Assert.True(slot.IsLoading);
        loop.Wait(() => slot.Asset is not null);
        Assert.Null(slot.Error);
    }

    /// <summary>A hot reload ends the load, and the news arrives on another thread: the component is not called there.</summary>
    [Fact]
    public void AnEndOnAnotherThreadDoesNotCallTheComponent()
    {
        using var loop = new DocumentTests.Loop();
        using var files = new GltfFiles();
        int owner = Environment.CurrentManagedThreadId;
        int elsewhere = 0;
        GltfSlot? again = null;
        var loader = new GLTFLoader(files.Open, loop.Manager);
        using var slot = again = new GltfSlot(() =>
        {
            if (Environment.CurrentManagedThreadId != owner) _ = Interlocked.Increment(ref elsewhere);
            else _ = GltfHooks.UseGltf(again!, loader, GltfFiles.Scene);
        });
        files.Hold();
        _ = GltfHooks.UseGltf(slot, loader, GltfFiles.Scene);
        loop.Wait(() => files.IsReading);
        loop.PostElsewhere = true;
        RaviaHotReloadRegistry.NotifyHotReload([typeof(string)]);
        Assert.True(SpinWait.SpinUntil(() => !slot.IsLoading, 5000));
        Assert.Equal(0, Volatile.Read(ref elsewhere));
        loop.PostElsewhere = false;
        files.Go();
        slot.Reload();
        loop.Wait(() => slot.Asset is not null);
    }

    [Fact]
    public void ALostWakeUpDoesNotHideARunningLoad()
    {
        using var loop = new DocumentTests.Loop();
        using var files = new GltfFiles();
        using var slot = new GltfSlot(static () => { });
        files.Hold();
        _ = GltfHooks.UseGltf(slot, new GLTFLoader(files.Open, loop.Manager), GltfFiles.Scene);
        loop.Wait(() => files.IsReading);
        loop.RejectPosts = true;
        slot.PostStart(); // The queue may wake a slot that has just started.
        loop.RejectPosts = false;
        Assert.True(slot.IsLoading);
        files.Go();
        loop.Wait(() => slot.Asset is not null);
        Assert.False(slot.IsLoading);
    }

    [Fact]
    public void ACancelledTokenIsReportedToTheReceiver()
    {
        using var loop = new DocumentTests.Loop();
        using var files = new GltfFiles();
        var receiver = new CountingReceiver();
        Assert.True(new GLTFLoader(files.Open, loop.Manager).TryReceive(GltfFiles.Scene, receiver, new CancellationToken(true)));
        Assert.Equal((0, 1), (receiver.Received, receiver.Ended));
        Assert.Equal(0, files.Opens);
    }

    private sealed class CountingReceiver : GltfReceiver
    {
        internal int Received;
        internal int Ended;
        internal override void Receive(GltfAsset? asset, GltfLoadException? error) => Received++;
        internal override void Cancelled() => Ended++;
    }

    [Fact]
    public void ADispatcherOfAnotherThreadEndsTheWait()
    {
        using var files = new GltfFiles();
        using var manager = new LoadingManager(CancellationToken.None, static action =>
        {
            _ = Task.Run(action);
            return true;
        }, static _ => true);
        using var slot = new GltfSlot(static () => { });
        _ = GltfHooks.UseGltf(slot, new GLTFLoader(files.Open, manager), GltfFiles.Scene);
        Assert.True(SpinWait.SpinUntil(() => !slot.IsLoading, 5000));
        Assert.Equal(0, files.Opens);
    }

    [Fact]
    public void ADisposedSlotLoadsNothing()
    {
        using var loop = new DocumentTests.Loop();
        using var files = new GltfFiles();
        var slot = new GltfSlot(static () => { });
        slot.Dispose();
        slot.Dispose();
        _ = GltfHooks.UseGltf(slot, new GLTFLoader(files.Open, loop.Manager), GltfFiles.Scene);
        slot.Reload();
        Assert.False(slot.IsLoading);
        Assert.False(loop.HasPendingPost);
    }

    /// <summary>Tells the two models apart: only <see cref="GltfFiles.Other"/> has textures.</summary>
    private static bool HasTexture(GltfAsset asset) => asset.Materials.OfType<MeshStandardMaterial>().Any(m => m.Map is not null);
}
