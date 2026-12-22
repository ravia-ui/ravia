using Ravia.Diagnostics;
using Ravia.Host;
using Ravia.Testing;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked M14 <c>E7b</c> Learn guide snippets demonstrating live CPU diagnostics telemetry,
/// headless CPU-only <see cref="RaviaPreviewRunner"/> captures, and desktop startup policy configuration.
/// </summary>
public static class LaneEW7bSnippets
{
    #region CpuDiagnosticsTelemetry
    public static async Task InspectCpuDiagnosticsAsync()
    {
        using RaviaTestHost<CpuStatusCard> host = RaviaTestHost.CreateSoftwareOnly(
            new CpuStatusCard(),
            logicalWidth: 960f,
            logicalHeight: 620f);

        var startupSummary = new RaviaDiagnosticsRendererStartupSummary(
            TotalAttempts: host.RendererStartupAttempts.Count,
            WgpuProbed: false,
            Attempts: host.RendererStartupAttempts.ToArray());

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineUiThreadDispatcher(),
            new RaviaDiagnosticsHostOptions(
                ApplicationTitle: "M14 CPU Diagnostics Demo",
                Port: 0,
                RendererStartup: startupSummary));

        await using var driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);
        DiagnosticsServerInfo serverInfo = await driver.GetServerInfoAsync();
        DiagnosticsVramBreakdown memory = await driver.GetVramBreakdownAsync();

        _ = serverInfo.Renderer?.ActiveBackend;     // RaviaRendererBackendKind.BuiltInCpu
        _ = serverInfo.Renderer?.WgpuInitialized;   // false
        _ = memory.TotalGpuEstimatedBytes;          // 0UL in BuiltInCpu mode
        _ = memory.CpuPixelBufferCount;             // >= 1
    }
    #endregion

    #region CpuPreviewRunner
    public static async Task<PreviewRunManifest> RenderSoftwareOnlyPreviewsAsync(string outputDir)
    {
        var descriptor = new RaviaPreviewDescriptor(
            name: "CpuStatusCard",
            group: "M14",
            sourceTypeName: typeof(CpuStatusCard).FullName!,
            sourceMemberName: null,
            viewports: ["desktop"],
            themes: ["dark", "light"],
            factory: static () => new CpuStatusCard());

        return await RaviaPreviewRunner.RenderAllAsync(
            [descriptor],
            new PreviewRunOptions
            {
                OutputDirectory = outputDir,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                EmitRedlines = false,
                RunVisualLinter = true,
            });
    }
    #endregion

    #region DesktopRendererStartupPolicy
    public static RaviaAppBuilder ConfigureDesktopSoftwareFallback(string[] args)
    {
        // Desktop default is Auto (Hardware GPU -> System Software GPU -> Built-In tiny-skia CPU).
        // Pass --renderer=software or set RAVIA_RENDERER=software to force CPU rendering under Auto.
        return RaviaAppBuilder.Create()
            .UseWindowTitle("Ravia Software Fallback App")
            .UseInitialSize(960f, 620f)
            .UseRendererMode(RaviaRendererMode.Auto)
            .UseRendererArgs(args);
    }
    #endregion

    private sealed class InlineUiThreadDispatcher : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => false;
        public bool IsUiThread => true;

        public bool TryPost(Action callback)
        {
            callback();
            return true;
        }
    }

    private sealed class CpuStatusCard : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(24f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            Style heading = Style.Default with
            {
                FontSize = 18f,
                LineHeight = 24f,
                FontWeight = 700,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.OpenCol(in root, selfId.Value, stableKey: 1u);
            _ = b.Text(in heading, "Ravia Built-In CPU Fallback"u8, selfId.Value, stableKey: 2u);
            b.CloseCol();
        }
    }
}
