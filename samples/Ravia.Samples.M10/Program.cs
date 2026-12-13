using Ravia.Host;
using Ravia.Samples.M10.Shared;

bool warmupOnly = Array.Exists(args, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal));
if (warmupOnly)
{
    return RaviaApp.WarmupShaderCache();
}

bool smokeCheck = Array.Exists(args, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));
var options = new WindowOptions(
    Title: smokeCheck ? "Ravia UI — M10.0 Ravia.Three pre-wave seams" : "Ravia UI — M10 Ravia.Three samples",
    LogicalWidth: 960f,
    LogicalHeight: 540f,
    SmokeCheckMode: smokeCheck,
    SmokeCheckOptions: smokeCheck
        ? new SmokeCheckOptions(
            AwaitInitialImages: false,
            MaxExpectedDrawCalls: 8,
            MaxIdleFootprintMiB: 90.0,
            MaxActiveFootprintMiB: 96.0,
            VerifyAggressiveImageTrim: false)
        : null);

// The smoke check keeps PrewaveSeams as the rendered root (its MaxExpectedDrawCalls budget is calibrated for it);
// normal runs mount the route switcher (pre-wave seams / projected wireframes).
return smokeCheck
    ? RaviaApp.Run(options, new ComponentScene<PrewaveSeams>(new PrewaveSeams()))
    : RaviaApp.Run(options, new ComponentScene<M10Routes>(new M10Routes()));
