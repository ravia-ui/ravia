using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;
using static Ravia.Tests.LaneDM15HostOwnershipTestsSupport;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Blocking Wave 8C (<c>M15e / D8a</c>) host ownership isolation verification covering:
/// <c>D8a-MF4</c> (multi-window <see cref="ComponentScene{TRoot}"/> + <see cref="ComponentSceneFactory.CreateForSecondaryComponent"/>
/// + mobile <see cref="ComponentSceneFactory.CreateDeferred"/> unscoped/scoped roots),
/// <c>D8a-MF5</c> (dual <see cref="RaviaEmbeddedRuntime"/> isolation),
/// <c>D8a-MF6</c> (<see cref="RaviaOffscreenRenderer"/> CPU/GPU/shared ownership, ownerless fail-fast, and leaked-<see cref="CanvasScope"/> recovery),
/// and <c>D8a-MF8</c> (Roslyn static audit of <c>src/Ravia.Host*</c> + <c>src/Ravia.Gpu/</c>).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed unsafe partial class LaneDM15HostOwnershipTests
{
    private sealed class LeakingCanvasThrowComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            Style canvasStyle = Style.Default with
            {
                Width = Dimension.Px(80f),
                Height = Dimension.Px(40f),
            };
            // Deliberately open CanvasScope, draw, and throw without disposing to verify recovery.
            CanvasScope leaked = b.Canvas(in canvasStyle, InteractionMode.Click, key: 1u);
            leaked.FillRect(0f, 0f, 40f, 20f, ColorToken.FromRgba(239, 68, 68, 255));
            throw new InvalidOperationException("Offscreen leaked CanvasScope sentinel");
        }
    }

    private sealed class StubBridgeHostContext : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "D8aHostTest";
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 400f; height = 300f; }
    }

    // D8a-MF5: Dual RaviaEmbeddedRuntime isolation (OwnerId, dispatch, pause/resume, 5-stage Dispose).
    [Fact]
    public void D8a_MF5_DualRaviaEmbeddedRuntime_IsolatesOwnershipDispatchAndPauseResumeLifecycle()
    {
        var compA = new IsolatedWindowComponent();
        var compB = new IsolatedWindowComponent();
        var rendererA = new CountingNoOpRenderer();
        var rendererB = new CountingNoOpRenderer();

        RaviaAppConfiguration configA = RaviaAppBuilder.Create().UseRoot(_ => compA).BuildConfiguration();
        RaviaAppConfiguration configB = RaviaAppBuilder.Create().UseRoot(_ => compB).BuildConfiguration();

        ViewportMetrics metrics = ViewportMetrics.FromLogical(360f, 240f, 2f);
        using var runtimeA = new RaviaEmbeddedRuntime(configA, new StubBridgeHostContext(), initialRenderer: rendererA, initialMetrics: metrics);
        using var runtimeB = new RaviaEmbeddedRuntime(configB, new StubBridgeHostContext(), initialRenderer: rendererB, initialMetrics: metrics);

        Assert.Equal(FrameStepKind.FullRender, runtimeA.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, runtimeB.StepIfDirty().Kind);

        var sceneA = Assert.IsType<ComponentScene<RaviaComponent>>(runtimeA.Scene);
        var sceneB = Assert.IsType<ComponentScene<RaviaComponent>>(runtimeB.Scene);
        Assert.NotSame(sceneA.Host, sceneB.Host);
        Assert.Equal(sceneA.RootId, compA.ObservedOwner);
        Assert.Equal(sceneB.RootId, compB.ObservedOwner);

        // Dispatch local Key2 on Runtime B only.
        var clickKey2 = new UiEvent(UiEventKind.Click, stableKey: IsolatedWindowComponent.Key2);
        Assert.True(sceneB.DispatchEvent(sceneB.RootId, ElementNode.SimpleEventSlot, in clickKey2));
        Assert.Equal(1, compB.Key2Clicks);
        Assert.Equal(0, compA.Key2Clicks);
        Assert.Equal(FrameStepKind.Idle, runtimeA.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, runtimeB.StepIfDirty().Kind);

        // Pause Runtime A -> dirtying Runtime A produces Idle while Runtime B remains fully active.
        runtimeA.SetPaused(true);
        Assert.Equal(RaviaEmbeddedState.Paused, runtimeA.State);
        Assert.Equal(RaviaEmbeddedState.Attached, runtimeB.State);

        var clickCanvas = new UiEvent(UiEventKind.Click, stableKey: IsolatedWindowComponent.CanvasKey);
        Assert.True(sceneA.DispatchEvent(sceneA.RootId, ElementNode.SimpleEventSlot, in clickCanvas));
        Assert.True(sceneB.DispatchEvent(sceneB.RootId, ElementNode.SimpleEventSlot, in clickCanvas));
        Assert.Equal(FrameStepKind.Idle, runtimeA.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, runtimeB.StepIfDirty().Kind);

        // Resuming Runtime A renders its pending dirty frame cleanly without disturbing Runtime B.
        int bRendersBeforeResume = rendererB.RenderCount;
        runtimeA.SetPaused(false);
        Assert.Equal(RaviaEmbeddedState.Attached, runtimeA.State);
        Assert.Equal(FrameStepKind.FullRender, runtimeA.StepIfDirty().Kind);
        Assert.Equal(bRendersBeforeResume, rendererB.RenderCount);

        runtimeA.Dispose();
        Assert.True(runtimeA.IsDisposed);
        Assert.Equal(1, compA.UnmountCount);
        Assert.False(runtimeB.IsDisposed);
        Assert.Equal(0, compB.UnmountCount);

        // Runtime B continues rendering after Runtime A is disposed.
        compB.TriggerRender();
        Assert.Equal(FrameStepKind.FullRender, runtimeB.StepIfDirty().Kind);
    }

    // D8a-MF6: RaviaOffscreenRenderer (SoftwareOnly, Auto, CreateShared guard + macOS GPU gated live CreateShared),
    // ownerless RenderToRgba8 fail-fast, leaked-CanvasScope recovery, and live ComponentScene isolation.
    [Fact]
    public void D8a_MF6_RaviaOffscreenRenderer_OwnershipOwnerlessFailFastLeakedCanvasRecoveryAndSharedSurface()
    {
        // 1. CreateShared rejects SoftwareOnly unconditionally.
        using (var dummySurface = new RaviaGpuSurface(0))
        {
            var swOpts = new OffscreenRenderOptions(width: 160u, height: 120u, dpiScale: 1f, theme: ThemePalettes.Dark, rendererMode: RaviaRendererMode.SoftwareOnly);
            _ = Assert.Throws<ArgumentException>(() => RaviaOffscreenRenderer.CreateShared(dummySurface, swOpts));
        }

        // 2. Live ComponentScene running concurrently to verify offscreen throws never bleed into a live scene.
        var liveComp = new IsolatedWindowComponent();
        var liveScene = new ComponentScene<IsolatedWindowComponent>(liveComp);
        using var liveArena = new FrameArena();
        var liveLoop = new FrameLoopController(liveScene, liveArena, new CountingNoOpRenderer(), ViewportMetrics.FromLogical(320f, 220f, 1f));
        Assert.Equal(FrameStepKind.FullRender, liveLoop.StepIfDirty().Kind);
        Assert.Equal(liveScene.RootId, liveComp.ObservedOwner);

        // 3. SoftwareOnly offscreen renderer (unconditional across all CI runners).
        using (var swOffscreen = RaviaOffscreenRenderer.CreateStandalone(
            new OffscreenRenderOptions(width: 320u, height: 220u, dpiScale: 1f, theme: ThemePalettes.Dark, rendererMode: RaviaRendererMode.SoftwareOnly)))
        {
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, swOffscreen.RendererInfo.ActiveBackend);
            VerifyOffscreenOwnershipAndRecovery(swOffscreen, liveComp, liveScene, liveLoop);
        }

        // 4. Auto offscreen renderer (proves resolved hardware GPU or CPU fallback backend).
        bool hasHardwareGpu = false;
        using (var autoOffscreen = RaviaOffscreenRenderer.CreateStandalone(
            new OffscreenRenderOptions(width: 320u, height: 220u, dpiScale: 1f, theme: ThemePalettes.Light, rendererMode: RaviaRendererMode.Auto)))
        {
            hasHardwareGpu = autoOffscreen.RendererInfo.ActiveBackend == RaviaRendererBackendKind.HardwareGpu;
            VerifyOffscreenOwnershipAndRecovery(autoOffscreen, liveComp, liveScene, liveLoop);
        }

        // 5. macOS arm64 hardware GPU gated live CAMetalLayer CreateShared verification.
        if (OperatingSystem.IsMacOS() &&
            RuntimeInformation.ProcessArchitecture == Architecture.Arm64 &&
            hasHardwareGpu)
        {
            _ = NativeLibrary.Load("/System/Library/Frameworks/QuartzCore.framework/QuartzCore");
            nint pool = ObjcAutoreleasePoolPush();
            try
            {
                nint layerCls = ObjcGetClass("CAMetalLayer"u8);
                Assert.NotEqual(0, layerCls);
                nint layer = ObjcMsgSend(layerCls, SelRegisterName("layer"u8));
                Assert.NotEqual(0, layer);

                var desc = new RaviaSurfaceDesc
                {
                    NativeHandlePrimary = layer,
                    NativeHandleSecondary = 0,
                    Kind = RaviaSurfaceKind.CoreAnimationLayer,
                    PresentMode = RaviaPresentMode.FifoVsync,
                    PhysicalWidth = 320u,
                    PhysicalHeight = 220u,
                    DpiScale = 1f,
                    Flags = RaviaSurfaceFlags.None,
                };

                using var liveSurface = new RaviaGpuSurface(in desc);
                using var sharedOffscreen = RaviaOffscreenRenderer.CreateShared(
                    liveSurface,
                    new OffscreenRenderOptions(width: 320u, height: 220u, dpiScale: 1f, theme: ThemePalettes.Dark, rendererMode: RaviaRendererMode.Auto));
                Assert.Equal(RaviaRendererBackendKind.HardwareGpu, sharedOffscreen.RendererInfo.ActiveBackend);
                VerifyOffscreenOwnershipAndRecovery(sharedOffscreen, liveComp, liveScene, liveLoop);
            }
            finally
            {
                ObjcAutoreleasePoolPop(pool);
            }
        }
    }

    // D8a-MF8: Roslyn static audit across src/Ravia.Host*, src/Ravia.Gpu/ enforcing 0 direct RaviaComponent.Render(
    // calls (allowlisting strictly the 3 legitimate IRaviaScene.Render calls) and 0 Microsoft.Maui.Controls references.
    [Fact]
    public void D8a_MF8_RoslynStaticAudit_ZeroDirectComponentRenderBypassAndZeroMauiControlsReferences()
    {
        string repoRoot = LocateRepoRoot();
        string[] auditedDirectories =
        [
            Path.Combine(repoRoot, "src", "Ravia.Host"),
            Path.Combine(repoRoot, "src", "Ravia.Host.iOS"),
            Path.Combine(repoRoot, "src", "Ravia.Host.Android"),
            Path.Combine(repoRoot, "src", "Ravia.Host.Android.Core"),
            Path.Combine(repoRoot, "src", "Ravia.Video.Android"),
            Path.Combine(repoRoot, "src", "Ravia.Gpu"),
        ];

        var allowlistedSceneRenders = new HashSet<string>(StringComparer.Ordinal)
        {
            "src/Ravia.Host/FrameLoopController.cs:_scene.Render(ref builder, _metrics)",
            "src/Ravia.Host/FrameLoopController.Settle.cs:_scene.Render(ref settleBuilder, _metrics)",
            "src/Ravia.Host/RaviaApp.cs:scene.Render(ref builder, metrics)",
        };

        var observedAllowed = new HashSet<string>(StringComparer.Ordinal);
        var unexpectedRenderCalls = new List<string>();
        var mauiControlsHits = new List<string>();

        foreach (string dir in auditedDirectories)
        {
            Assert.True(Directory.Exists(dir), $"Expected audited directory to exist: {dir}");

            // Parse every .csproj via XML to ensure zero PackageReference/ProjectReference/Reference/UseMaui for Microsoft.Maui.Controls.
            foreach (string csproj in Directory.EnumerateFiles(dir, "*.csproj", SearchOption.AllDirectories))
            {
                if (IsBuildArtifactPath(csproj))
                {
                    continue;
                }

                string relCsproj = NormalizeRelativePath(repoRoot, csproj);
                XDocument doc = XDocument.Load(csproj);
                foreach (XElement el in doc.Descendants())
                {
                    string localName = el.Name.LocalName;
                    if (localName is "PackageReference" or "ProjectReference" or "Reference" or "FrameworkReference")
                    {
                        string? include = el.Attribute("Include")?.Value ?? el.Attribute("Update")?.Value;
                        if (include is not null && include.Contains("Microsoft.Maui.Controls", StringComparison.OrdinalIgnoreCase))
                        {
                            mauiControlsHits.Add($"{relCsproj}:{localName}({include})");
                        }
                    }
                    else if (string.Equals(localName, "UseMaui", StringComparison.OrdinalIgnoreCase) &&
                             string.Equals(el.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase))
                    {
                        mauiControlsHits.Add($"{relCsproj}:<UseMaui>true</UseMaui>");
                    }
                }
            }

            // Roslyn syntax inspection on every .cs source file across all relevant preprocessor symbol sets.
            string[][] symbolSets =
            [
                [],
                ["DEBUG"],
                ["IOS"],
                ["IOS", "RAVIA_BRIDGE_MAUI_ESSENTIALS"],
                ["ANDROID"],
                ["ANDROID", "RAVIA_BRIDGE_MAUI_ESSENTIALS"],
            ];

            var seenMauiHits = new HashSet<string>(StringComparer.Ordinal);
            var seenUnexpectedCalls = new HashSet<string>(StringComparer.Ordinal);

            foreach (string csFile in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                if (IsBuildArtifactPath(csFile))
                {
                    continue;
                }

                string relativePath = NormalizeRelativePath(repoRoot, csFile);
                string source = File.ReadAllText(csFile);

                for (int s = 0; s < symbolSets.Length; s++)
                {
                    CSharpParseOptions parseOptions = CSharpParseOptions.Default.WithPreprocessorSymbols(symbolSets[s]);
                    SyntaxTree tree = CSharpSyntaxTree.ParseText(source, parseOptions, path: csFile);
                    SyntaxNode root = tree.GetRoot();

                    foreach (UsingDirectiveSyntax usingDir in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
                    {
                        string name = usingDir.NamespaceOrType?.ToString() ?? string.Empty;
                        if (name.Contains("Microsoft.Maui.Controls", StringComparison.Ordinal))
                        {
                            string hit = $"{relativePath}:using {name}";
                            if (seenMauiHits.Add(hit))
                            {
                                mauiControlsHits.Add(hit);
                            }
                        }
                    }

                    foreach (QualifiedNameSyntax qName in root.DescendantNodes().OfType<QualifiedNameSyntax>())
                    {
                        if (qName.ToString().Contains("Microsoft.Maui.Controls", StringComparison.Ordinal))
                        {
                            string hit = $"{relativePath}:{qName}";
                            if (seenMauiHits.Add(hit))
                            {
                                mauiControlsHits.Add(hit);
                            }
                        }
                    }

                    foreach (MemberAccessExpressionSyntax memberAccess in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
                    {
                        if (memberAccess.ToString().Contains("Microsoft.Maui.Controls", StringComparison.Ordinal))
                        {
                            string hit = $"{relativePath}:{memberAccess}";
                            if (seenMauiHits.Add(hit))
                            {
                                mauiControlsHits.Add(hit);
                            }
                        }
                    }

                    foreach (AliasQualifiedNameSyntax aliasQualified in root.DescendantNodes().OfType<AliasQualifiedNameSyntax>())
                    {
                        if (aliasQualified.ToString().Contains("Microsoft.Maui.Controls", StringComparison.Ordinal))
                        {
                            string hit = $"{relativePath}:{aliasQualified}";
                            if (seenMauiHits.Add(hit))
                            {
                                mauiControlsHits.Add(hit);
                            }
                        }
                    }

                    foreach (InvocationExpressionSyntax invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
                    {
                        string? methodName = invocation.Expression switch
                        {
                            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
                            IdentifierNameSyntax id => id.Identifier.ValueText,
                            _ => null,
                        };

                        if (!string.Equals(methodName, "Render", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        string normalizedCall = $"{relativePath}:{invocation.ToString().Trim()}";
                        if (allowlistedSceneRenders.Contains(normalizedCall))
                        {
                            _ = observedAllowed.Add(normalizedCall);
                        }
                        else
                        {
                            FileLinePositionSpan span = invocation.GetLocation().GetLineSpan();
                            int line = span.StartLinePosition.Line + 1;
                            string hit = $"{relativePath}:{line} -> {invocation.ToString().Trim()}";
                            if (seenUnexpectedCalls.Add(hit))
                            {
                                unexpectedRenderCalls.Add(hit);
                            }
                        }
                    }
                }
            }
        }

        Assert.Empty(mauiControlsHits);
        Assert.Empty(unexpectedRenderCalls);
        Assert.Equal(allowlistedSceneRenders.Count, observedAllowed.Count);
    }

    private static void VerifyOffscreenOwnershipAndRecovery(
        RaviaOffscreenRenderer offscreen,
        IsolatedWindowComponent liveComp,
        ComponentScene<IsolatedWindowComponent> liveScene,
        FrameLoopController liveLoop)
    {
        byte[] rgba = new byte[offscreen.RequiredRgba8ByteLength];

        // 1. RenderComponentToRgba8 succeeds with OwnerId, Button, GetInteraction, Canvas, and RenderFragment; unmounts after render.
        var comp = new IsolatedWindowComponent();
        RaviaRenderStats stats = offscreen.RenderComponentToRgba8(comp, rgba);
        Assert.True(stats.DrawCalls > 0u);
        Assert.True(comp.ObservedOwner.IsValid);
        Assert.Equal(comp.ObservedOwner, comp.ObservedFragmentOwner);
        Assert.Equal(1, comp.UnmountCount);
        Assert.Contains(rgba, static b => b != 0);

        // 2. Ownerless RenderToRgba8 fails fast with InvalidOperationException BEFORE writing nodes on Button, GetInteraction, and Canvas.
        uint nodesAfterThrow = uint.MaxValue;
        _ = Assert.Throws<InvalidOperationException>(() => offscreen.RenderToRgba8((ref FrameBuilder b) =>
        {
            try
            {
                _ = b.Button("Ownerless"u8, key: 1u);
            }
            finally
            {
                nodesAfterThrow = b.NodeCount;
            }
        }, rgba));
        Assert.Equal(0u, nodesAfterThrow);

        nodesAfterThrow = uint.MaxValue;
        _ = Assert.Throws<InvalidOperationException>(() => offscreen.RenderToRgba8((ref FrameBuilder b) =>
        {
            try
            {
                _ = b.GetInteraction(1u);
            }
            finally
            {
                nodesAfterThrow = b.NodeCount;
            }
        }, rgba));
        Assert.Equal(0u, nodesAfterThrow);

        nodesAfterThrow = uint.MaxValue;
        _ = Assert.Throws<InvalidOperationException>(() => offscreen.RenderToRgba8((ref FrameBuilder b) =>
        {
            try
            {
                Style cs = Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(20f) };
                using CanvasScope scope = b.Canvas(in cs, InteractionMode.Click, key: 1u);
            }
            finally
            {
                nodesAfterThrow = b.NodeCount;
            }
        }, rgba));
        Assert.Equal(0u, nodesAfterThrow);

        // 3. Leaked CanvasScope exception inside RenderComponentToRgba8 propagates cleanly, and BOTH offscreen & live ComponentScene recover.
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => offscreen.RenderComponentToRgba8(new LeakingCanvasThrowComponent(), rgba));
        Assert.Equal("Offscreen leaked CanvasScope sentinel", ex.Message);

        var recoveryComp = new IsolatedWindowComponent();
        RaviaRenderStats recoveryStats = offscreen.RenderComponentToRgba8(recoveryComp, rgba);
        Assert.True(recoveryStats.DrawCalls > 0u);
        Assert.True(recoveryComp.ObservedOwner.IsValid);
        Assert.Equal(1, recoveryComp.UnmountCount);

        liveComp.TriggerRender();
        Assert.Equal(FrameStepKind.FullRender, liveLoop.StepIfDirty().Kind);
        Assert.Equal(liveScene.RootId, liveComp.ObservedOwner);
    }

    private static bool IsBuildArtifactPath(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
        path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeRelativePath(string root, string fullPath) =>
        Path.GetRelativePath(root, fullPath).Replace('\\', '/');

    private static string LocateRepoRoot([CallerFilePath] string callerPath = "")
    {
        string? dir = Path.GetDirectoryName(callerPath);
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        throw new DirectoryNotFoundException("Could not locate RaviaUi repository root from caller file path.");
    }

    private static nint ObjcGetClass(ReadOnlySpan<byte> nulTerminatedAscii)
    {
        fixed (byte* p = nulTerminatedAscii)
        {
            return ObjcGetClassRaw(p);
        }
    }

    private static nint SelRegisterName(ReadOnlySpan<byte> nulTerminatedAscii)
    {
        fixed (byte* p = nulTerminatedAscii)
        {
            return SelRegisterNameRaw(p);
        }
    }

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_autoreleasePoolPush")]
    private static partial nint ObjcAutoreleasePoolPush();

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_autoreleasePoolPop")]
    private static partial void ObjcAutoreleasePoolPop(nint pool);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_getClass")]
    private static partial nint ObjcGetClassRaw(byte* name);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName")]
    private static partial nint SelRegisterNameRaw(byte* name);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial nint ObjcMsgSend(nint receiver, nint selector);
}
