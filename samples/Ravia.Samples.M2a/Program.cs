using Ravia.Host;
using Ravia.Samples.M2a;

if (args.Contains("--warmup-shader-cache", StringComparer.Ordinal))
{
    return RaviaApp.WarmupShaderCache();
}

var options = new WindowOptions(
    Title: "Ravia UI — M2a Core Interactive Controls",
    LogicalWidth: 960f,
    LogicalHeight: 620f,
    SmokeCheckMode: args.Contains("--smoke-check", StringComparer.Ordinal));

return RaviaApp.Run(options, new ComponentScene<App>(new App()));
