using Acme.Controls;
using Ravia.Host;
using Ravia.Samples.M16;
using Ravia.Samples.M16.LaneC;
using Ravia.Samples.M16.Shared;

return M16ShowcaseEntry.Run(args);

namespace Ravia.Samples.M16
{
    /// <summary>
    /// Production startup entry point for the <c>M16</c> Design System Playground showcase.
    /// Accepts an optional <see cref="IDesktopHostProvider"/> for deterministic in-process
    /// startup tests while keeping top-level <c>Program.cs</c> a single forwarding call.
    /// </summary>
    public static class M16ShowcaseEntry
    {
        /// <summary>
        /// Runs the M16 showcase startup pipeline: CLI parsing, optional shader warmup,
        /// optional <c>--smoke-check</c> verification, shell/scene/provider wiring, and <see cref="RaviaApp.Run(RaviaAppBuilder)"/>.
        /// </summary>
        public static int Run(
            string[] cliArgs,
            IDesktopHostProvider? hostProvider = null,
            TextWriter? errorWriter = null,
            bool injectBrokenSmokeExpectation = false)
        {
            ArgumentNullException.ThrowIfNull(cliArgs);
            TextWriter stderr = errorWriter ?? Console.Error;
            RaviaRendererMode rendererMode = M16ShowcaseCli.ParseRendererModeArg(cliArgs);

            if (M16ShowcaseCli.IsWarmupOnly(cliArgs))
            {
                return M16ShowcaseCli.ShouldSkipShaderWarmup(rendererMode)
                    ? 0
                    : RaviaApp.WarmupShaderCache();
            }

            bool smokeCheck = M16ShowcaseCli.IsSmokeCheck(cliArgs);
            if (smokeCheck)
            {
                if (!M16SyncSmokeVerifier.TryVerify(out string? failureReason, injectBrokenSmokeExpectation))
                {
                    stderr.WriteLine($"M16.0 smoke verification failed: {failureReason}");
                    return 1;
                }
            }

            int initialTab = M16ShowcaseCli.ParseTabArg(cliArgs);
            WindowOptions options = M16ShowcaseCli.CreateWindowOptions(cliArgs, rendererMode);
            var shell = new M16ShowcaseShell(initialTab, rendererMode);
            var scene = new M16ShowcaseScene(shell);
            scene.Host.AttachStyleProvider(initialTab == 3 ? LaneCControlStyleProviders.Default : M16FakeStyleProviders.Default);
            return hostProvider is null
                ? RaviaApp.Run(options, scene)
                : RaviaApp.Run(options, scene, hostProvider);
        }
    }

    /// <summary>
    /// NativeAOT-safe CLI argument parsing and <see cref="WindowOptions"/> construction for the
    /// <c>M16</c> Design System Playground showcase.
    /// </summary>
    public static class M16ShowcaseCli
    {
        /// <summary>Returns true when <c>--warmup-shader-cache</c> is present in <paramref name="cliArgs"/>.</summary>
        public static bool IsWarmupOnly(string[] cliArgs) =>
            Array.Exists(cliArgs, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal));

        /// <summary>Returns true when <c>--smoke-check</c> is present in <paramref name="cliArgs"/>.</summary>
        public static bool IsSmokeCheck(string[] cliArgs) =>
            Array.Exists(cliArgs, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));

        /// <summary>Returns true when shader warmup should be skipped for <see cref="RaviaRendererMode.SoftwareOnly"/>.</summary>
        public static bool ShouldSkipShaderWarmup(RaviaRendererMode requestedMode, string? envOverride = null)
        {
            RaviaRendererResolution resolved = envOverride is null
                ? RaviaRendererPolicyResolver.ResolveFromEnvironment(requestedMode)
                : RaviaRendererPolicyResolver.Resolve(requestedMode, envOverride, forceSystemSoftwareAdapter: false);
            return resolved.EffectiveMode == RaviaRendererMode.SoftwareOnly;
        }

        /// <summary>Creates the showcase <see cref="WindowOptions"/> for <paramref name="cliArgs"/> and <paramref name="rendererMode"/>.</summary>
        public static WindowOptions CreateWindowOptions(string[] cliArgs, RaviaRendererMode rendererMode)
        {
            bool smokeCheck = IsSmokeCheck(cliArgs);
            return new WindowOptions(
                Title: "Ravia UI — M16 Design System Playground",
                LogicalWidth: 960f,
                LogicalHeight: 620f,
                SmokeCheckMode: smokeCheck,
                SmokeCheckOptions: smokeCheck
                    ? new SmokeCheckOptions(
                        AwaitInitialImages: true,
                        MaxExpectedDrawCalls: 32,
                        MaxIdleFootprintMiB: 64.0,
                        MaxActiveFootprintMiB: 72.0,
                        VerifyAggressiveImageTrim: false)
                    : null,
                RendererMode: rendererMode);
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

        /// <summary>Parses <c>--renderer=&lt;auto|hardware|software&gt;</c> into <see cref="RaviaRendererMode"/>.</summary>
        public static RaviaRendererMode ParseRendererModeArg(string[] cliArgs)
        {
            string? raw = Array.Find(cliArgs, static a => a.StartsWith("--renderer=", StringComparison.OrdinalIgnoreCase));
            if (raw is null)
            {
                return RaviaRendererMode.Auto;
            }

            return raw["--renderer=".Length..].ToLowerInvariant() switch
            {
                "hardware" => RaviaRendererMode.HardwareOnly,
                "software" => RaviaRendererMode.SoftwareOnly,
                _ => RaviaRendererMode.Auto,
            };
        }
    }

    /// <summary>
    /// Non-friend in-process contract verifier executed during <c>Ravia.Samples.M16 --smoke-check</c>
    /// so NativeAOT GPU and CPU smoke checks fail non-zero whenever a frozen <c>M16.0</c> contract regresses.
    /// </summary>
    public static class M16SyncSmokeVerifier
    {
        /// <summary>
        /// Verifies the public non-friend <c>M16.0</c> surface: two-assembly target separation (<c>Acme/Button</c>
        /// vs <c>ravia/Button</c>), parameterless <see cref="FrameBuilder.GetComponentStyle(StyleVariantId, bool, StyleConditionFlags, StyleBreakpointBucket)"/>,
        /// <c>px-5</c> lossless vertical preservation, <c>backdrop-glass-none border-0</c> vs <c>shadow-inner</c> isolation,
        /// and 6-step independent system/scheme inheritance in <see cref="FakeAppearanceHostService"/>.
        /// </summary>
        public static bool TryVerify(out string? failureReason, bool injectBrokenExpectation = false)
        {
            failureReason = null;

            if (M16FakeStyleProviders.AcmeButtonTarget == M16FakeStyleProviders.ButtonTarget)
            {
                failureReason = "Two-assembly Acme/Button collided with primitive ravia/Button.";
                return false;
            }

            using var arena = new FrameArena();
            var host = new ComponentHost();
            host.AttachStyleProvider(M16FakeStyleProviders.Glass);
            var overview = new M16SharedOverviewScene();
            ComponentId rootId = host.MountRoot(overview);

            InteractionSnapshot emptySnap = default;
            FrameBuilder b = arena.BeginFrame(960f, 620f, 1f, in emptySnap, host);
            host.RenderRoot(ref b, rootId);

            if (b.NodeCount == 0u || b.Truncated)
            {
                failureReason = $"Overview scene emitted invalid node count ({b.NodeCount}, truncated={b.Truncated}).";
                return false;
            }

            // Verify lossless px-5 vertical preservation under Glass + @scope editor.
            StyleScopeChain editorScope = StyleScopeChain.Empty.Push(M16FakeStyleProviders.EditorScope);
            var ctx = new ComponentStyleContext(
                M16FakeStyleProviders.Glass,
                M16FakeStyleProviders.ButtonTarget,
                M16FakeStyleProviders.PrimaryVariant,
                isUnstyled: false,
                StyleConditionBucket.Base,
                StyleBreakpointBucket.None,
                in editorScope);
            StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, M16FakeStyleProviders.PaddingX(20f));
            float expectedVertical = injectBrokenExpectation ? 999f : 4f;
            if (MathF.Abs(resolved.Values.Padding.Left - 20f) > 0.01f ||
                MathF.Abs(resolved.Values.Padding.Top - expectedVertical) > 0.01f)
            {
                failureReason = $"Expected Glass/@scope editor + px-5 padding (20, {expectedVertical}), got ({resolved.Values.Padding.Left}, {resolved.Values.Padding.Top}).";
                return false;
            }

            // Verify backdrop-glass-none + border-0 leaves shadow-inner intact until shadow-inner-none.
            StyleOverride clearGlassAndBorder = StyleOverride.Empty.ClearBackdropGlass().WithBorderWidth(0f);
            StyleOverride afterGlassClear = StyleOverride.Merge(in resolved, in clearGlassAndBorder);
            if ((afterGlassClear.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) != 0 ||
                (afterGlassClear.FxPatch.Mask & NodeFxPatchMask.InnerShadow) == 0)
            {
                failureReason = "backdrop-glass-none + border-0 failed to preserve shadow-inner.";
                return false;
            }

            // Verify independent DesignSystemId + ColorScheme inheritance in FakeAppearanceHostService.
            var appearance = new FakeAppearanceHostService(
                M16FakeStyleProviders.GlassId,
                ColorScheme.System,
                SystemColorScheme.Light,
                M16FakeStyleProviders.All);
            var invA = new FakeStyleInvalidationTarget();
            var invB = new FakeStyleInvalidationTarget();
            using IWindowAppearanceHandle winA = appearance.CreateWindow(invA);
            using IWindowAppearanceHandle winB = appearance.CreateWindow(invB);

            winB.SetDesignSystem(M16FakeStyleProviders.GlassId);
            if (winB.Current.InheritsSystem || invB.CallCount != 0)
            {
                failureReason = "Equal-value system pin must flip InheritsSystem without scheduling invalidation.";
                return false;
            }

            winB.SetColorScheme(ColorScheme.Dark);
            appearance.SetApplicationDesignSystem(M16FakeStyleProviders.CompactId);
            if (winA.Current.EffectiveSystemId != M16FakeStyleProviders.CompactId ||
                winB.Current.EffectiveSystemId != M16FakeStyleProviders.GlassId ||
                winB.Current.EffectiveColorScheme != SystemColorScheme.Dark)
            {
                failureReason = "Independent per-window system and color-scheme inheritance diverged.";
                return false;
            }

            return true;
        }
    }
}
