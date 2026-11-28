using Ravia.Host;
using Ravia.Samples.M1;

if (args.Contains("--warmup-shader-cache", StringComparer.Ordinal))
{
    return RaviaApp.WarmupShaderCache();
}

var options = new WindowOptions(
    Title: "Ravia UI — M1a Compiled Razor Showcase",
    LogicalWidth: 960f,
    LogicalHeight: 620f,
    SmokeCheckMode: args.Contains("--smoke-check", StringComparer.Ordinal));

return RaviaApp.Run(options, new ComponentScene<App>(new App()));
