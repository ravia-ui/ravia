using Ravia.Host;
using Ravia.Samples.M15;
using Ravia.Samples.M15.Shared;

if (M15ShowcaseCli.IsWarmupOnly(args))
{
    return RaviaApp.WarmupShaderCache();
}

bool smokeCheck = M15ShowcaseCli.IsSmokeCheck(args);
if (smokeCheck)
{
    if (!M15SyncSmokeVerifier.TryVerify(out string? failureReason))
    {
        Console.Error.WriteLine($"M15.0 smoke verification failed: {failureReason}");
        return 1;
    }
}

int initialTab = M15ShowcaseCli.ParseTabArg(args);
WindowOptions options = M15ShowcaseCli.CreateWindowOptions(args);
var scene = new ComponentScene<M15ShowcaseShell>(new M15ShowcaseShell(initialTab));
return RaviaApp.Run(options, scene);

namespace Ravia.Samples.M15
{
    /// <summary>
    /// NativeAOT-safe CLI argument parsing and <see cref="WindowOptions"/> construction for the
    /// <c>M15</c> component-authoring showcase.
    /// </summary>
    public static class M15ShowcaseCli
    {
        /// <summary>Returns true when <c>--warmup-shader-cache</c> is present in <paramref name="cliArgs"/>.</summary>
        public static bool IsWarmupOnly(string[] cliArgs) =>
            Array.Exists(cliArgs, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal));

        /// <summary>Returns true when <c>--smoke-check</c> is present in <paramref name="cliArgs"/>.</summary>
        public static bool IsSmokeCheck(string[] cliArgs) =>
            Array.Exists(cliArgs, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));

        /// <summary>Creates the showcase <see cref="WindowOptions"/> for <paramref name="cliArgs"/>.</summary>
        public static WindowOptions CreateWindowOptions(string[] cliArgs)
        {
            bool smokeCheck = IsSmokeCheck(cliArgs);
            return new WindowOptions(
                Title: "Ravia UI — M15 Component-Aware Rendering Showcase",
                LogicalWidth: 960f,
                LogicalHeight: 620f,
                SmokeCheckMode: smokeCheck,
                SmokeCheckOptions: smokeCheck
                    ? new SmokeCheckOptions(
                        AwaitInitialImages: false,
                        MaxExpectedDrawCalls: 32,
                        MaxIdleFootprintMiB: 60.0,
                        MaxActiveFootprintMiB: 68.0,
                        VerifyAggressiveImageTrim: false)
                    : null);
        }

        /// <summary>Parses <c>--tab=&lt;shared|a|b|c|d|e&gt;</c> into a shell tab index (<c>0..=5</c>).</summary>
        public static int ParseTabArg(string[] cliArgs)
        {
            string? raw = Array.Find(cliArgs, static a => a.StartsWith("--tab=", StringComparison.OrdinalIgnoreCase));
            if (raw is null)
            {
                return 0;
            }

            return raw["--tab=".Length..].ToLowerInvariant() switch
            {
                "a" or "lane-a" => 1,
                "b" or "lane-b" => 2,
                "c" or "lane-c" => 3,
                "d" or "lane-d" => 4,
                "e" or "lane-e" => 5,
                _ => 0,
            };
        }
    }

    /// <summary>
    /// Non-friend in-process contract verifier executed during <c>Ravia.Samples.M15 --smoke-check</c>
    /// so NativeAOT smoke checks fail non-zero whenever a public <c>M15.0</c> authoring contract regresses.
    /// </summary>
    public static class M15SyncSmokeVerifier
    {
        /// <summary>
        /// Verifies the public non-friend <c>M15.0</c> surface (<see cref="FrameBuilder.OwnerId"/>,
        /// <see cref="ElementNode.SimpleEventSlot"/> → <see cref="RaviaComponent.OnEvent(in UiEvent)"/>,
        /// <see cref="FrameBuilder.RemainingCanvasBudget"/>, <see cref="CanvasDrawContext.RemainingBudget"/>,
        /// <see cref="CanvasDrawContext.IsOpen"/>, and ownerless <see cref="FrameBuilder.Canvas"/> fail-fast).
        /// </summary>
        public static bool TryVerify(out string? failureReason, bool injectBrokenExpectation = false)
        {
            failureReason = null;
            using var arena = new FrameArena();
            var host = new ComponentHost();
            var overview = new M15SharedOverviewScene();
            ComponentId rootId = host.MountRoot(overview);

            InteractionSnapshot emptySnap = default;
            FrameBuilder b = arena.BeginFrame(960f, 620f, 1f, in emptySnap, host);
            bool observedOwnerlessCanvasThrow = false;
            try
            {
                Style probeStyle = Style.Default with { Width = Dimension.Px(32f), Height = Dimension.Px(16f) };
                var unreachable = b.Canvas(in probeStyle);
                unreachable.Dispose();
            }
            catch (InvalidOperationException)
            {
                observedOwnerlessCanvasThrow = true;
            }

            if (!observedOwnerlessCanvasThrow)
            {
                failureReason = "Ownerless FrameBuilder.Canvas(...) failed to throw InvalidOperationException.";
                return false;
            }

            host.RenderRoot(ref b, rootId);

            // Pre-A8a: ComponentHost.RenderRoot does not yet enter RenderOwned, so OwnerId reads None.
            // A8a upgrades this assertion to `overview.LastObservedOwner == rootId`.
            if (overview.LastObservedOwner != ComponentId.None)
            {
                failureReason = $"Expected pre-A8a OwnerId == None, observed {overview.LastObservedOwner.Value}.";
                return false;
            }

            if (!overview.LastCanvasWasOpen ||
                overview.LastPreCanvasBudget.RemainingCommands != FrameArena.MaxCanvasCommands ||
                overview.LastPostDrawBudget.RemainingCommands != FrameArena.MaxCanvasCommands - 1u)
            {
                failureReason = "CanvasBudget / CanvasDrawContext.IsOpen contract check failed.";
                return false;
            }

            var click = new UiEvent(UiEventKind.Click, stableKey: M15SharedOverviewScene.IncrementKey);
            bool dispatched = host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in click);
            int expectedClicks = injectBrokenExpectation ? 2 : 1;
            if (!dispatched || overview.ClickCount != expectedClicks)
            {
                failureReason = $"SimpleEventSlot -> OnEvent dispatch expected {expectedClicks} click(s), got {overview.ClickCount}.";
                return false;
            }

            return true;
        }
    }
}
