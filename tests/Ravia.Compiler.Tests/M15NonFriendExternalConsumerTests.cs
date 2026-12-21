using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Xunit;

namespace Ravia.Compiler.Tests;

/// <summary>
/// True non-friend external consumer tests (<c>Ravia.Compiler.Tests</c> has no
/// <c>InternalsVisibleTo</c> on <c>Ravia</c>) verifying <c>M15.0</c> public <see cref="CanvasBudget"/>,
/// <see cref="CanvasDrawContext.RemainingBudget"/>, <see cref="CanvasDrawContext.IsOpen"/>,
/// <see cref="FrameBuilder.Canvas"/> compilation + ownerless fail-fast (<c>MT3</c>), and
/// M16 Compatibility Probe #1 for two assemblies declaring identical <c>Shared.Ui.Badge</c> (<c>MT5</c>).
/// </summary>
public sealed class M15NonFriendExternalConsumerTests
{
    private sealed class ExternalCanvasCompileProbe : RaviaComponent
    {
        public bool Executed { get; private set; }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = selfId;
            _ = b.OpenCol(Style.Default);
            try
            {
                Style style = Style.Default with { Width = Dimension.Px(160f), Height = Dimension.Px(64f) };
                var c = b.Canvas(in style, InteractionMode.Click, key: 1u);
                try
                {
                    if (c.IsOpen && c.RemainingBudget.CanFit(commands: 3u, utf8Bytes: 16u))
                    {
                        c.FillRect(0f, 0f, c.Width, c.Height, ColorToken.FromRgba(30, 64, 175, 255));
                        c.DrawText(4f, 4f, c.Width, 12f, ColorToken.FromRgba(255, 255, 255, 255), "Static"u8);
                        c.DrawText(4f, 20f, c.Width, 12f, ColorToken.FromRgba(255, 255, 255, 255), $"W:{(int)c.Width}");
                    }

                    Executed = !c.Truncated;
                }
                finally
                {
                    c.Dispose();
                }
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    [Fact]
    public void MT3_CanvasBudget_ValueSemantics_And_InactiveDefaults()
    {
        var a = new CanvasBudget(10u, 20u, 3u, 100u);
        var b = new CanvasBudget(10u, 20u, 3u, 100u);
        var c = new CanvasBudget(9u, 20u, 3u, 100u);

        Assert.Equal(a, b);
        Assert.True(a == b);
        Assert.False(a != b);
        Assert.True(a.Equals((object)b));
        Assert.False(a.Equals("not-a-budget"));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, c);
        Assert.True(a != c);

        Assert.True(a.CanFit(commands: 10u, points: 20u, gradients: 3u, utf8Bytes: 100u));
        Assert.False(a.CanFit(commands: 11u));
        Assert.False(a.CanFit(points: 21u));
        Assert.False(a.CanFit(gradients: 4u));
        Assert.False(a.CanFit(utf8Bytes: 101u));

        // Default / inactive FrameBuilder and CanvasDrawContext report all-zero budgets and IsOpen == false.
        FrameBuilder uninitialized = default;
        Assert.Equal(default(CanvasBudget), uninitialized.RemainingCanvasBudget);

        CanvasDrawContext closed = default;
        Assert.False(closed.IsOpen);
        Assert.Equal(default(CanvasBudget), closed.RemainingBudget);

        // Stale FrameBuilder (after next BeginFrame) reports default budget.
        using var arena = new FrameArena();
        FrameBuilder stale = arena.BeginFrame(300f, 200f, 1f);
        _ = arena.BeginFrame(300f, 200f, 1f);
        Assert.Equal(default(CanvasBudget), stale.RemainingCanvasBudget);
    }

    [Fact]
    public void MT3_NonFriend_CanvasBudget_TracksAllFourResources_ClipDeduction_ExactFit_AndFallback()
    {
        using var arena = new FrameArena();
        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f);
        _ = b.OpenCol(Style.Default);

        // Earlier sibling writes UTF-8 text into the arena slab.
        _ = b.Text(Style.Default, "Earlier sibling text"u8);
        CanvasBudget pre = b.RemainingCanvasBudget;
        Assert.Equal((uint)FrameArena.MaxCanvasCommands, pre.RemainingCommands);
        Assert.Equal((uint)FrameArena.MaxCanvasPoints, pre.RemainingPoints);
        Assert.Equal((uint)FrameArena.MaxGradients, pre.RemainingGradients);
        Assert.Equal((uint)FrameArena.Utf8CapacityBytes - 20u, pre.RemainingUtf8Bytes);

        Style canvasStyle = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f) };
        CanvasDrawContext ctx = b.BeginCanvas(in canvasStyle, out uint canvasNode, out float w, out float h);
        Assert.True(ctx.IsOpen);
        Assert.Equal(pre, ctx.RemainingBudget);

        // 1. Active clip & transform each consume 1 push slot + 1 reserved auto-balance pop slot (= 2 command slots).
        ctx.PushClipRect(0f, 0f, w, h);
        Assert.Equal(pre.RemainingCommands - 2u, ctx.RemainingBudget.RemainingCommands);
        ctx.PushTransform(CanvasTransform.Translate(4f, 4f));
        Assert.Equal(pre.RemainingCommands - 4u, ctx.RemainingBudget.RemainingCommands);
        ctx.PopTransform();
        Assert.Equal(pre.RemainingCommands - 4u, ctx.RemainingBudget.RemainingCommands);
        ctx.PopClip();
        Assert.Equal(pre.RemainingCommands - 4u, ctx.RemainingBudget.RemainingCommands);

        // 2. Gradient exact-fit & one-short check + pre-checked fallback (Truncated stays false).
        GradientSpec grad = GradientSpec.Linear(90f, ColorToken.FromRgba(255, 0, 0, 255), ColorToken.FromRgba(0, 0, 255, 255));
        for (int i = 0; i < FrameArena.MaxGradients - 1; i++)
        {
            ctx.FillRectGradient(0f, 0f, 10f, 10f, in grad);
        }

        CanvasBudget oneGradLeft = ctx.RemainingBudget;
        Assert.Equal(1u, oneGradLeft.RemainingGradients);
        Assert.True(oneGradLeft.CanFit(commands: 1u, gradients: 1u));
        Assert.False(oneGradLeft.CanFit(commands: 1u, gradients: 2u));

        // Pre-checked fallback: request needs 2 gradients -> skip oversized, draw 1-gradient exact fit -> Truncated == false.
        if (!oneGradLeft.CanFit(commands: 2u, gradients: 2u) && oneGradLeft.CanFit(commands: 1u, gradients: 1u))
        {
            ctx.FillRectGradient(0f, 0f, 10f, 10f, in grad);
        }

        Assert.Equal(0u, ctx.RemainingBudget.RemainingGradients);
        Assert.False(ctx.Truncated);

        // Post-rejection fallback: 1 extra gradient fails (Truncated == true), leaving room for solid FillRect.
        uint cmdsBeforeReject = ctx.EmittedCommandCount;
        ctx.FillRectGradient(0f, 0f, 10f, 10f, in grad);
        Assert.True(ctx.Truncated);
        Assert.Equal(cmdsBeforeReject, ctx.EmittedCommandCount);
        ctx.FillRect(0f, 0f, 10f, 10f, ColorToken.FromRgba(0, 255, 0, 255));
        Assert.Equal(cmdsBeforeReject + 1u, ctx.EmittedCommandCount);

        b.CommitCanvasCommands(canvasNode, ctx);
        b.EndCanvas();

        // 3. Points exact-fit & one-short check on a second canvas.
        CanvasDrawContext ptCtx = b.BeginCanvas(in canvasStyle, out uint ptNode, out _, out _);
        Assert.True(ptCtx.IsOpen);
        CanvasPoint[] chunk = new CanvasPoint[64];
        for (int i = 0; i < chunk.Length; i++)
        {
            chunk[i] = new CanvasPoint(i, i);
        }

        // Fill up to 8192 - 2 = 8190 points (127 * 64 = 8128, then 62 points).
        for (int i = 0; i < 127; i++)
        {
            ptCtx.DrawPolyline(chunk, 1f, ColorToken.FromRgba(255, 255, 255, 255));
        }

        ptCtx.DrawPolyline(chunk.AsSpan(0, 62), 1f, ColorToken.FromRgba(255, 255, 255, 255));
        Assert.Equal(2u, ptCtx.RemainingBudget.RemainingPoints);
        Assert.True(ptCtx.RemainingBudget.CanFit(commands: 1u, points: 2u));
        Assert.False(ptCtx.RemainingBudget.CanFit(commands: 1u, points: 3u));
        ptCtx.DrawPolyline(chunk.AsSpan(0, 2), 1f, ColorToken.FromRgba(255, 255, 255, 255));
        Assert.Equal(0u, ptCtx.RemainingBudget.RemainingPoints);
        Assert.False(ptCtx.Truncated);

        b.CommitCanvasCommands(ptNode, ptCtx);
        b.EndCanvas();

        // 4. UTF-8 exact-fit & one-short check on a third canvas (and rejected oversized text -> smaller fallback).
        CanvasDrawContext txtCtx = b.BeginCanvas(in canvasStyle, out uint txtNode, out _, out _);
        Assert.True(txtCtx.IsOpen);
        uint remUtf8 = txtCtx.RemainingBudget.RemainingUtf8Bytes;
        byte[] bigBlock = new byte[4096];
        Array.Fill(bigBlock, (byte)'A');
        while (txtCtx.RemainingBudget.RemainingUtf8Bytes > 4096u + 16u)
        {
            txtCtx.DrawText(0f, 0f, 100f, 12f, ColorToken.FromRgba(255, 255, 255, 255), bigBlock);
        }

        uint tailBytes = txtCtx.RemainingBudget.RemainingUtf8Bytes;
        Assert.True(tailBytes < remUtf8);
        Assert.True(tailBytes > 8u);
        byte[] exactTail = new byte[tailBytes];
        Array.Fill(exactTail, (byte)'B');
        byte[] oneOver = new byte[tailBytes + 1u];
        Array.Fill(oneOver, (byte)'C');

        Assert.True(txtCtx.RemainingBudget.CanFit(commands: 1u, utf8Bytes: tailBytes));
        Assert.False(txtCtx.RemainingBudget.CanFit(commands: 1u, utf8Bytes: tailBytes + 1u));

        // Rejected oversized batch leaves UTF-8 cursor intact for smaller fallback!
        uint utf8BeforeReject = txtCtx.RemainingBudget.RemainingUtf8Bytes;
        txtCtx.DrawText(0f, 0f, 100f, 12f, ColorToken.FromRgba(255, 255, 255, 255), oneOver);
        Assert.True(txtCtx.Truncated);
        Assert.Equal(utf8BeforeReject, txtCtx.RemainingBudget.RemainingUtf8Bytes);

        // Smaller fallback fits exactly into remaining bytes.
        txtCtx.DrawText(0f, 0f, 100f, 12f, ColorToken.FromRgba(255, 255, 255, 255), exactTail);
        Assert.Equal(0u, txtCtx.RemainingBudget.RemainingUtf8Bytes);

        b.CommitCanvasCommands(txtNode, txtCtx);
        b.EndCanvas();

        // 5. Command exact-fit & one-short check on a fourth canvas.
        CanvasDrawContext cmdCtx = b.BeginCanvas(in canvasStyle, out uint cmdNode, out _, out _);
        Assert.True(cmdCtx.IsOpen);
        while (cmdCtx.RemainingBudget.RemainingCommands > 3u)
        {
            cmdCtx.FillRect(0f, 0f, 4f, 4f, ColorToken.FromRgba(255, 255, 255, 255));
        }

        // Exact-fit 3-command probe check (matching ExternalCanvasCompileProbe's 3 draw calls):
        Assert.Equal(3u, cmdCtx.RemainingBudget.RemainingCommands);
        Assert.True(cmdCtx.RemainingBudget.CanFit(commands: 3u));
        cmdCtx.FillRect(0f, 0f, 4f, 4f, ColorToken.FromRgba(255, 255, 255, 255));
        Assert.Equal(2u, cmdCtx.RemainingBudget.RemainingCommands);
        Assert.False(cmdCtx.RemainingBudget.CanFit(commands: 3u));

        cmdCtx.FillRect(0f, 0f, 4f, 4f, ColorToken.FromRgba(255, 255, 255, 255));
        Assert.Equal(1u, cmdCtx.RemainingBudget.RemainingCommands);
        Assert.True(cmdCtx.RemainingBudget.CanFit(commands: 1u));
        Assert.False(cmdCtx.RemainingBudget.CanFit(commands: 2u));
        cmdCtx.FillRect(0f, 0f, 4f, 4f, ColorToken.FromRgba(255, 255, 255, 255));
        Assert.Equal(0u, cmdCtx.RemainingBudget.RemainingCommands);
        Assert.False(cmdCtx.Truncated);
        cmdCtx.FillRect(0f, 0f, 4f, 4f, ColorToken.FromRgba(255, 255, 255, 255));
        Assert.True(cmdCtx.Truncated);

        b.CommitCanvasCommands(cmdNode, cmdCtx);
        b.EndCanvas();
        b.CloseCol();
    }

    [Fact]
    public void MT3_NonFriend_OwnerlessCanvasScope_ThrowsBeforeWritingNode()
    {
        using var arena = new FrameArena();
        FrameBuilder b = arena.BeginFrame(300f, 200f, 1f);
        var probe = new ExternalCanvasCompileProbe();
        uint nodesBefore = b.NodeCount;

        InvalidOperationException? caught = null;
        try
        {
            probe.Render(ref b, new ComponentId(1u));
        }
        catch (InvalidOperationException ex)
        {
            caught = ex;
        }

        Assert.NotNull(caught);
        Assert.False(probe.Executed);
        // OpenCol emitted 1 node (root container); b.Canvas threw BEFORE emitting a Canvas node!
        Assert.Equal(nodesBefore + 1u, b.NodeCount);
    }

    [Fact]
    public void MT5_M16Probe1_TwoSameNamedAssemblies_DistinctTypeIdentity_And_RemountStaleIdRejection()
    {
        const string badgeMarkup = """
            @namespace Shared.Ui
            @using Ravia
            <Button OnClick="@HandleClick" Class="px-3 py-1">Badge @ClickCount</Button>
            @code {
                public int ClickCount { get; private set; }
                private void HandleClick()
                {
                    ClickCount++;
                    StateHasChanged();
                }
            }
            """;

        byte[] acmeBytes = CompileRazorComponentAssembly("Acme.Ui", "Badge.ravia", badgeMarkup);
        byte[] contosoBytes = CompileRazorComponentAssembly("Contoso.Ui", "Badge.ravia", badgeMarkup);

        var alc = new AssemblyLoadContext("M15M16Probe1", isCollectible: true);
        try
        {
            using var msAcme = new MemoryStream(acmeBytes);
            using var msContoso = new MemoryStream(contosoBytes);
            Assembly acmeAsm = alc.LoadFromStream(msAcme);
            Assembly contosoAsm = alc.LoadFromStream(msContoso);

            Type acmeBadgeType = acmeAsm.GetType("Shared.Ui.Badge", throwOnError: true)!;
            Type contosoBadgeType = contosoAsm.GetType("Shared.Ui.Badge", throwOnError: true)!;

            // Identical namespace and class name, distinct assembly-qualified type identity.
            Assert.Equal("Shared.Ui.Badge", acmeBadgeType.FullName);
            Assert.Equal("Shared.Ui.Badge", contosoBadgeType.FullName);
            Assert.Equal("Acme.Ui", acmeBadgeType.Assembly.GetName().Name);
            Assert.Equal("Contoso.Ui", contosoBadgeType.Assembly.GetName().Name);
            Assert.NotEqual(acmeBadgeType, contosoBadgeType);
            Assert.NotEqual(acmeBadgeType.AssemblyQualifiedName, contosoBadgeType.AssemblyQualifiedName);

            // Mount, dispatch, unmount/remount Acme.Ui's Shared.Ui.Badge and assert type stability + stale ID rejection.
            var firstInstance = (RaviaComponent)Activator.CreateInstance(acmeBadgeType)!;
            var secondInstance = (RaviaComponent)Activator.CreateInstance(acmeBadgeType)!;
            PropertyInfo clickProp = acmeBadgeType.GetProperty("ClickCount")!;

            var host = new ComponentHost();
            using var arena = new FrameArena();

            ComponentId firstId = host.MountRoot(firstInstance);
            InteractionSnapshot emptySnap = default;
            FrameBuilder f1 = arena.BeginFrame(400f, 200f, 1f, in emptySnap, host);
            host.RenderRoot(ref f1, firstId);

            var click = new UiEvent(UiEventKind.Click, stableKey: 1u);
            Assert.True(host.DispatchEvent(firstId, slotId: 1, in click));
            Assert.Equal(1, (int)clickProp.GetValue(firstInstance)!);

            // Unmount and remount a fresh instance of the same assembly-qualified component type.
            host.Clear();
            ComponentId secondId = host.MountRoot(secondInstance);
            Assert.NotEqual(firstId, secondId);
            Assert.Equal(acmeBadgeType, secondInstance.GetType());

            // Stale generational ComponentId stops receiving events.
            Assert.False(host.DispatchEvent(firstId, slotId: 1, in click));
            Assert.Equal(1, (int)clickProp.GetValue(firstInstance)!);
            Assert.Equal(0, (int)clickProp.GetValue(secondInstance)!);

            // New mounted instance receives events normally.
            Assert.True(host.DispatchEvent(secondId, slotId: 1, in click));
            Assert.Equal(1, (int)clickProp.GetValue(secondInstance)!);
        }
        finally
        {
            alc.Unload();
        }
    }

    private static byte[] CompileRazorComponentAssembly(string assemblyName, string fileName, string markup)
    {
        CSharpCompilation baseCompilation = RazorParserTests.CreateBaseCompilation();
        CSharpCompilation namedCompilation = CSharpCompilation.Create(
            assemblyName: assemblyName,
            syntaxTrees: Array.Empty<SyntaxTree>(),
            references: baseCompilation.References,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: [new RazorParserTests.InMemoryAdditionalText(fileName, markup)],
            parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview),
            optionsProvider: new RazorParserTests.TestAnalyzerConfigOptionsProvider("Shared.Ui", "/proj"));

        driver.RunGeneratorsAndUpdateCompilation(namedCompilation, out Compilation outputCompilation, out var genDiags);
        Assert.Empty(genDiags.Where(d => d.Severity == DiagnosticSeverity.Error));

        using var peStream = new MemoryStream();
        EmitResult emitResult = outputCompilation.Emit(peStream);
        Assert.True(
            emitResult.Success,
            string.Join(Environment.NewLine, emitResult.Diagnostics.Select(d => d.ToString())));
        return peStream.ToArray();
    }
}
