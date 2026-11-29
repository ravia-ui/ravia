using Ravia.Host;

namespace Ravia.Learn.Snippets;

public static class ProgramSnippets
{
    public static int RunMinimalApp(string[] args)
    {
        #region MinimalProgram
        if (Array.Exists(args, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal)))
        {
            return RaviaApp.WarmupShaderCache();
        }

        bool smokeCheck = Array.Exists(args, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));
        var options = new WindowOptions(
            Title: "My First Ravia App",
            LogicalWidth: 960f,
            LogicalHeight: 620f,
            SmokeCheckMode: smokeCheck);

        var scene = new ComponentScene<CounterCard>(new CounterCard());
        return RaviaApp.Run(options, scene);
        #endregion
    }

    public static WindowOptions CreateHttpImageOptions(bool smokeCheck)
    {
        #region HttpImageOptions
        return new WindowOptions(
            Title: "Ravia Gallery",
            LogicalWidth: 1120f,
            LogicalHeight: 760f,
            SmokeCheckMode: smokeCheck,
            MaxImageCacheBytes: 48UL * 1024 * 1024,
            ImageFetcherFactory: HttpImageFetcher.CreateDefault);
        #endregion
    }

    public static WindowOptions CreateBridgeOptions(bool smokeCheck)
    {
        #region MacOsBridgeOptions
        return new WindowOptions(
            Title: "Ravia Desktop App",
            LogicalWidth: 960f,
            LogicalHeight: 620f,
            SmokeCheckMode: smokeCheck,
            BridgeFactory: MacOsBridge.CreateDefault);
        #endregion
    }
}
