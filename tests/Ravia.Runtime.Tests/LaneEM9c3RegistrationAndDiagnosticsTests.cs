using Ravia.Bridge;
using Xunit;
using static Ravia.Tests.LaneEM9c3RegistrationAndDiagnosticsTestsSupport;

namespace Ravia.Runtime.Tests;

/// <summary>
/// <c>M9c.3</c> unit &amp; integration proofs (<c>MF2</c>–<c>MF5</c>, <c>MF7</c>, <c>MF8</c>):
/// generated static plugin registration, pure <c>BuildConfiguration()</c>, direct <c>RaviaApp.Run</c>
/// factory preservation, <c>RAVPLG003</c> duplicate/conflict/cycle enforcement, <c>RAVPLG006</c>
/// pure-BCL <c>System.Reflection.Metadata</c> verification, renderer-gated WebHost exposure,
/// runtime diagnostics RPC &amp; MCP <c>get_plugins</c>, and <c>dotnet new raviaplugin --kind</c> archetypes.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneEM9c3RegistrationAndDiagnosticsTests
{
    [Fact]
    public void M6_TwoAliasedManualPlugins_SharingService_DoNotCrashWhenUnrelatedGeneratedPluginInstalled()
    {
        RaviaGeneratedPluginRegistry.ResetForTesting();
        try
        {
            // 1. Without any generated plugin: two anonymous manual plugins sharing ISamplePluginService succeed, last wins.
            using (var bridge = new RaviaBridgeServices())
            using (var extTex = new ExternalTextureHost())
            {
                RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
                    .UsePlugin(new AlphaGeneratedPlugin())
                    .UsePlugin(new BetaCompetingPlugin())
                    .BuildConfiguration();
                _ = cfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>());
                Assert.Equal("beta", bridge.GetService<ISamplePluginService>()!.Source);
            }

            // 2. With an unrelated generated plugin installed (which causes RegisterManualPluginAlias to be emitted
            //    for manualRegistration: true plugins A and B): A and B STILL coexist and last manual wins, zero RAVPLG003!
            RaviaGeneratedPluginRegistry.SetDefaultRegistrar(
                "M6UnrelatedGen.Head",
                static b =>
                {
                    b.RegisterManualPluginAlias("Acme.ManualA", typeof(AlphaGeneratedPlugin).FullName!);
                    b.RegisterManualPluginAlias("Acme.ManualB", typeof(BetaCompetingPlugin).FullName!);
                    b.UseGeneratedPlugin("Acme.UnrelatedC", new DeltaDistinctViewPlugin());
                });

            using (var bridge = new RaviaBridgeServices())
            using (var extTex = new ExternalTextureHost())
            {
                RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
                    .UsePlugin(new AlphaGeneratedPlugin())
                    .UsePlugin(new BetaCompetingPlugin())
                    .BuildConfiguration();
                _ = cfg.ApplyToHost(new MinimalHostContext(), bridge, extTex, new List<IDisposable>());
                Assert.Equal("beta", bridge.GetService<ISamplePluginService>()!.Source);
                Assert.True(bridge.TryGetService<INativeViewRegistry>(out INativeViewRegistry? reg));
                Assert.True(reg!.Contains<SampleViewProps>("Sample.DistinctView"));
            }
        }
        finally
        {
            RaviaGeneratedPluginRegistry.ResetForTesting();
        }
    }
}
