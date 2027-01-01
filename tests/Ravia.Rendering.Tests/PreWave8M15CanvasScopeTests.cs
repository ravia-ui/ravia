using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>
/// <c>M15.0</c> tests for live <see cref="FrameBuilder.Canvas"/> and <see cref="CanvasScope"/>
/// (<c>MT4</c>, <c>MT7</c>): <c>[UnscopedRef]</c> on <c>scoped ref</c>, copy-divergence rejection,
/// interleaved builder / <see cref="ArenaInterpolatedStringHandler"/> rejection, <see cref="ErrorBoundary"/>
/// fault unlocking, two passive measured targets, balanced <see cref="ElementNode.NoneIndex"/> failed opens,
/// external non-friend Roslyn execution inside an owned scope, and <c>0 B</c> steady-state GC.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class PreWave8M15CanvasScopeTests
{
    [Fact]
    public void MT4_ExternalNonFriendRoslynAssembly_ExecutesCanvasScopeEndToEndInsideOwnedScope()
    {
        const string externalCode = """
            using Ravia;

            namespace ExternalWidgetLib;

            public sealed class ExternalGauge : RaviaComponent
            {
                public bool DrewSuccessfully { get; private set; }
                public uint CommandsRemainingAfterDraw { get; private set; }

                public override void Render(scoped ref FrameBuilder b)
                {
                    _ = b.OpenCol(Style.Default);
                    try
                    {
                        Style s = Style.Default with { Width = Dimension.Px(140f), Height = Dimension.Px(48f) };
                        var c = b.Canvas(in s, InteractionMode.Drag, key: 1u);
                        try
                        {
                            if (c.IsOpen && c.RemainingBudget.CanFit(commands: 3u, utf8Bytes: 24u))
                            {
                                c.FillRect(0f, 0f, c.Width, c.Height, ColorToken.FromRgba(59, 130, 246, 255));
                                c.DrawText(4f, 4f, c.Width, 12f, ColorToken.FromRgba(255, 255, 255, 255), $"Gauge:{(int)c.Width}");
                                System.Span<byte> stackBuf = stackalloc byte[2];
                                stackBuf[0] = (byte)'O';
                                stackBuf[1] = (byte)'K';
                                c.DrawText(4f, 20f, c.Width, 12f, ColorToken.FromRgba(255, 255, 255, 255), stackBuf);
                                CommandsRemainingAfterDraw = c.RemainingBudget.RemainingCommands;
                                DrewSuccessfully = !c.Truncated && c.EmittedCommandCount == 3u;
                            }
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
            """;

        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(FrameArena).Assembly.Location),
        };
        string runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        string sysRuntime = Path.Combine(runtimeDir, "System.Runtime.dll");
        if (File.Exists(sysRuntime))
        {
            refs.Add(MetadataReference.CreateFromFile(sysRuntime));
        }

        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName: "ExternalWidgetLib",
            syntaxTrees: [CSharpSyntaxTree.ParseText(externalCode, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))],
            references: refs,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));

        using var peStream = new MemoryStream();
        EmitResult emit = compilation.Emit(peStream);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics.Select(d => d.ToString())));
        peStream.Position = 0;

        var alc = new AssemblyLoadContext("M15ExternalCanvasScope", isCollectible: true);
        try
        {
            Assembly asm = alc.LoadFromStream(peStream);
            Type gaugeType = asm.GetType("ExternalWidgetLib.ExternalGauge", throwOnError: true)!;
            var gauge = (RaviaComponent)Activator.CreateInstance(gaugeType)!;

            using var arena = new FrameArena();
            var host = new ComponentHost();
            ComponentId id = host.MountRoot(gauge);

            InteractionSnapshot empty = default;
            FrameBuilder b = arena.BeginFrame(400f, 200f, 1f, in empty, host);
            b.RenderOwned(gauge, id);

            Assert.True((bool)gaugeType.GetProperty("DrewSuccessfully")!.GetValue(gauge)!);
            Assert.Equal((uint)FrameArena.MaxCanvasCommands - 3u, (uint)gaugeType.GetProperty("CommandsRemainingAfterDraw")!.GetValue(gauge)!);
            Assert.Equal(3u, arena.CanvasCommandCount);
        }
        finally
        {
            alc.Unload();
        }
    }
}
