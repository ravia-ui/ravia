using Ravia;
using Ravia.Host;
using Ravia.Samples.M14;

RaviaRendererMode rendererMode = M14ShowcaseCli.ParseRendererModeArg(args);

if (M14ShowcaseCli.IsWarmupOnly(args))
{
    return M14ShowcaseCli.ShouldSkipShaderWarmup(rendererMode)
        ? 0
        : RaviaApp.WarmupShaderCache();
}

int initialTab = M14ShowcaseCli.ParseTabArg(args);
WindowOptions options = M14ShowcaseCli.CreateWindowOptions(args, rendererMode);
var scene = new ComponentScene<M14ShowcaseShell>(new M14ShowcaseShell(initialTab, rendererMode));
return RaviaApp.Run(options, scene);

namespace Ravia.Samples.M14
{
    /// <summary>
    /// NativeAOT-safe CLI argument parsing and <see cref="WindowOptions"/> construction for the
    /// <c>M14</c> software-rendering showcase.
    /// </summary>
    public static class M14ShowcaseCli
    {
        /// <summary>Returns true when <c>--warmup-shader-cache</c> is present in <paramref name="cliArgs"/>.</summary>
        public static bool IsWarmupOnly(string[] cliArgs) =>
            Array.Exists(cliArgs, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal));

        /// <summary>Returns true when <c>--smoke-check</c> is present in <paramref name="cliArgs"/>.</summary>
        public static bool IsSmokeCheck(string[] cliArgs) =>
            Array.Exists(cliArgs, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));

        /// <summary>
        /// Returns true when shader warmup should be skipped because effective mode resolves to
        /// <see cref="RaviaRendererMode.SoftwareOnly"/> (<c>SW1</c>).
        /// </summary>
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
                Title: "Ravia UI — M14 Software Rendering Showcase",
                LogicalWidth: 960f,
                LogicalHeight: 620f,
                SmokeCheckMode: smokeCheck,
                SmokeCheckOptions: smokeCheck
                    ? new SmokeCheckOptions(
                        AwaitInitialImages: true,
                        MaxExpectedDrawCalls: 32,
                        MaxIdleFootprintMiB: 72.0,
                        MaxActiveFootprintMiB: 80.0,
                        VerifyAggressiveImageTrim: true)
                    : null,
                RendererMode: rendererMode);
        }

        /// <summary>Parses <c>--tab=&lt;shared|a|c|d|e&gt;</c> into a shell tab index (<c>0..=4</c>).</summary>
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
                "c" or "lane-c" => 2,
                "d" or "lane-d" => 3,
                "e" or "lane-e" => 4,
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
}
