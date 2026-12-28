using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ravia.Compiler.Styling;
using Xunit;

namespace Ravia.Compiler.Tests;

/// <summary>
/// Wave <c>9E</c> Slice <c>B9e</c> (<c>M16g.2</c> — Debug Hot Reload, <c>ClearCache</c>/<c>UpdateApplication</c>
/// Ordering, <c>ManifestShapeHash</c> Sensitivity, Release AOT Emit, and Stale Generated File Cleanup)
/// blocking Must-Fail verification (<c>B9e-MF5</c>–<c>B9e-MF7</c>).
/// </summary>
public sealed class LaneBM16ReloadAndStaleFilesTests
{
    private sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        private readonly SourceText _text = SourceText.From(content);
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => _text;
    }

    private sealed class DictOptions(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
    }

    private sealed class ProjectOptionsProvider(string rootNamespace, string projectDir, bool emitWeb = false) : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global = new DictOptions(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = rootNamespace,
            ["build_property.ProjectDir"] = projectDir,
            ["build_property.RaviaEmitWeb"] = emitWeb ? "true" : "false",
        });

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;
    }

    private sealed class CollectibleAlc(Dictionary<string, byte[]>? extras = null) : AssemblyLoadContext(isCollectible: true)
    {
        private readonly Dictionary<string, byte[]> _extras = extras ?? new(StringComparer.OrdinalIgnoreCase);

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name is not null && _extras.TryGetValue(assemblyName.Name, out byte[]? bytes))
            {
                using var ms = new MemoryStream(bytes);
                return LoadFromStream(ms);
            }

            return null;
        }
    }

    private sealed class DummyHotReloadComponent : RaviaComponent
    {
        private static readonly Ravia.Style BoxStyle = Ravia.Style.Default;

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenBox(in BoxStyle, componentId: b.OwnerId.Value, stableKey: 1u);
            b.CloseBox();
        }
    }

    private static void ResetStyleReloadRegistryForTests() =>
        typeof(RaviaStyleReloadRegistry)
            .GetMethod("ResetForTests", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, null);

    private static CSharpParseOptions CreateParseOpts(bool isDebug) =>
        CSharpParseOptions.Default
            .WithLanguageVersion(LanguageVersion.Preview)
            .WithPreprocessorSymbols(isDebug ? new[] { "DEBUG" } : Array.Empty<string>());

    private static (CSharpCompilation Updated, ImmutableArray<SyntaxTree> Trees, ImmutableArray<Diagnostic> GenDiags, ImmutableArray<Diagnostic> CompDiags) CompileApp(
        string asmName,
        string rootNs,
        string[] csSources,
        (string Path, string Content)[] additionalFiles,
        IEnumerable<MetadataReference>? extraRefs = null,
        bool isDebug = true,
        bool emitWeb = false)
    {
        CSharpParseOptions parseOpts = CreateParseOpts(isDebug);
        CSharpCompilation baseComp = RazorParserTests.CreateBaseCompilation([]);
        var trees = new List<SyntaxTree>(csSources.Length);
        for (int i = 0; i < csSources.Length; i++)
        {
            trees.Add(CSharpSyntaxTree.ParseText(csSources[i], parseOpts, path: $"/app/Src{i}.cs"));
        }

        IEnumerable<MetadataReference> refs = extraRefs is null ? baseComp.References : baseComp.References.Concat(extraRefs);
        var opts = new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary,
            nullableContextOptions: NullableContextOptions.Enable,
            generalDiagnosticOption: ReportDiagnostic.Error,
            specificDiagnosticOptions: new Dictionary<string, ReportDiagnostic>
            {
                ["CS1591"] = ReportDiagnostic.Suppress,
                ["CS1701"] = ReportDiagnostic.Suppress,
                ["CS1702"] = ReportDiagnostic.Suppress,
            });
        CSharpCompilation comp = CSharpCompilation.Create(asmName, trees, refs, opts);

        ISourceGenerator[] generators =
        [
            new RaviaRazorGenerator().AsSourceGenerator(),
            new RaviaStylesheetGenerator().AsSourceGenerator(),
        ];
        AdditionalText[] addTexts = additionalFiles.Select(f => (AdditionalText)new InMemoryAdditionalText(f.Path, f.Content)).ToArray();

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: generators,
            additionalTexts: addTexts,
            parseOptions: parseOpts,
            optionsProvider: new ProjectOptionsProvider(rootNs, "/app", emitWeb));
        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation updatedComp, out ImmutableArray<Diagnostic> genDiags);
        var updated = (CSharpCompilation)updatedComp;
        return (updated, driver.GetRunResult().GeneratedTrees, genDiags, updated.GetDiagnostics());
    }

    private static byte[] EmitBytes(CSharpCompilation comp)
    {
        using var ms = new MemoryStream();
        Microsoft.CodeAnalysis.Emit.EmitResult emit = comp.Emit(ms);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics.Select(d => d.ToString())));
        return ms.ToArray();
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }

    [Fact]
    public void B9e_MF5_ValidAndFailedDebugHotReload_ClearCacheOrderingAndZeroSpuriousWork()
    {
        ResetStyleReloadRegistryForTests();
        try
        {
            const string themeCss = "@theme { --spacing-control: 10px; --color-brand: #3b82f6; }\n";
            const string defaultCss = ".surface { padding: 8px; }\nButton { padding: var(--spacing-control); }\nBox { padding: 4px; }\n";
            const string reorderedDefaultCss = "Box { padding: 4px; }\nButton { padding: var(--spacing-control); }\n.surface { padding: 8px; }\n";
            const string glassCss = "@theme { --spacing-control: 12px; }\n.surface { padding: 12px; }\nButton { padding: var(--spacing-control); }\n";

            (CSharpCompilation comp1, ImmutableArray<SyntaxTree> trees1, ImmutableArray<Diagnostic> gen1, ImmutableArray<Diagnostic> diags1) = CompileApp(
                "Mf5ReloadApp",
                "Mf5App",
                [],
                [
                    ("/app/ravia.theme.css", themeCss),
                    ("/app/Styles/Default.ravia.css", defaultCss),
                    ("/app/Styles/Glass.ravia.css", glassCss),
                ],
                isDebug: true);
            Assert.Empty(gen1);
            Assert.Empty(diags1);

            string providersSrc1 = trees1.Single(t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal)).ToString();
            Assert.Contains("[assembly: global::System.Reflection.Metadata.MetadataUpdateHandler(typeof(global::Mf5App.RaviaStyleProviders))]", providersSrc1, StringComparison.Ordinal);
            Assert.Contains("public static float Control =>", providersSrc1, StringComparison.Ordinal);
            Assert.Contains("public const float Control =", providersSrc1, StringComparison.Ordinal);
            Assert.DoesNotContain("static readonly global::Ravia.Style", providersSrc1, StringComparison.Ordinal);
            Assert.Contains("Patch_Glass_R_", providersSrc1, StringComparison.Ordinal);
            Assert.Contains("Patch_Glass_C_", providersSrc1, StringComparison.Ordinal);

            // Reordering rules in Default.ravia.css must preserve exact deterministic hash-keyed Patch_* method names!
            (_, ImmutableArray<SyntaxTree> treesReordered, _, ImmutableArray<Diagnostic> diagsReordered) = CompileApp(
                "Mf5ReloadAppReordered",
                "Mf5App",
                [],
                [
                    ("/app/ravia.theme.css", themeCss),
                    ("/app/Styles/Default.ravia.css", reorderedDefaultCss),
                    ("/app/Styles/Glass.ravia.css", glassCss),
                ],
                isDebug: true);
            Assert.Empty(diagsReordered);
            string providersReordered = treesReordered.Single(t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal)).ToString();
            List<string> patchNames1 = ExtractPatchMethodNames(providersSrc1);
            List<string> patchNames2 = ExtractPatchMethodNames(providersReordered);
            Assert.NotEmpty(patchNames1);
            Assert.Equal(patchNames1.OrderBy(static s => s, StringComparer.Ordinal), patchNames2.OrderBy(static s => s, StringComparer.Ordinal));

            // Load Debug assembly in collectible ALC and verify exact CoreCLR ClearCache -> UpdateApplication sequence!
            byte[] bytes = EmitBytes(comp1);
            var alc = new CollectibleAlc();
            try
            {
                using var ms = new MemoryStream(bytes);
                Assembly asm = alc.LoadFromStream(ms);
                Type providersType = asm.GetType("Mf5App.RaviaStyleProviders")!;
                MethodInfo clearCache = providersType.GetMethod("ClearCache", BindingFlags.Static | BindingFlags.NonPublic)!;
                MethodInfo clearCacheCore = providersType.GetMethod("__ClearCacheCore", BindingFlags.Static | BindingFlags.NonPublic)!;
                MethodInfo updateApp = providersType.GetMethod("UpdateApplication", BindingFlags.Static | BindingFlags.NonPublic)!;
                MethodInfo updateAppCore = providersType.GetMethod("__UpdateApplicationCore", BindingFlags.Static | BindingFlags.NonPublic)!;
                MethodInfo tryClearForTest = providersType.GetMethod("__TryReloadForClearCache", BindingFlags.Static | BindingFlags.NonPublic)!;
                MethodInfo hostUpdateAppCore = typeof(RaviaHotReloadHandler).GetMethod("UpdateApplicationCore", BindingFlags.Static | BindingFlags.NonPublic)!;
                Assert.NotNull(clearCache);
                Assert.NotNull(updateApp);
                Assert.Contains("MetadataUpdater.IsSupported", providersSrc1, StringComparison.Ordinal);
                PropertyInfo curVerProp = providersType.GetProperty("CurrentVersion")!;
                PropertyInfo lastErrProp = providersType.GetProperty("LastReloadError")!;
                PropertyInfo lastKindProp = providersType.GetProperty("LastReloadFailureKind")!;
                PropertyInfo glassProp = providersType.GetProperty("Glass")!;

                // Seed v1 provider on a live ComponentHost registered with RaviaHotReloadRegistry.
                var host = new ComponentHost();
                int wakeupCount = 0;
                RaviaHotReloadRegistry.Register(host, () => wakeupCount++);
                try
                {
                    var root = new DummyHotReloadComponent();
                    ComponentId rootId = host.MountRoot(root);
                    var glassV1 = (ImmutableStyleProvider)glassProp.GetValue(null)!;
                    Assert.Equal(1u, glassV1.Version);
                    Assert.Equal(1u, (uint)curVerProp.GetValue(null)!);
                    host.AttachStyleProvider(glassV1);

                    using var arena = new FrameArena();
                    InteractionSnapshot snap = default;
                    host.BeginRenderFrame();
                    FrameBuilder fb = arena.BeginFrame(400f, 300f, 1f, in snap, host);
                    host.RenderRoot(ref fb, rootId);
                    host.PruneUnvisitedChildren();

                    var publishedSnapshots = new List<StyleReloadSnapshot>();
                    Action<StyleReloadSnapshot> onReload = s => publishedSnapshots.Add(s);
                    RaviaStyleReloadRegistry.ProvidersReloaded += onReload;
                    try
                    {
                        long hotReloadCountBefore = RaviaHotReloadRegistry.UpdateCount;

                        // 1. Valid Debug Hot Reload sequence (CoreCLR calls all ClearCache BEFORE any UpdateApplication):
                        //    RaviaStyleProviders.ClearCache -> RaviaHotReloadHandler.UpdateApplication -> RaviaStyleProviders.UpdateApplication
                        clearCacheCore.Invoke(null, [new[] { providersType }]);
                        hostUpdateAppCore.Invoke(null, [new[] { providersType }]);
                        updateAppCore.Invoke(null, [new[] { providersType }]);

                        Assert.Equal(2u, (uint)curVerProp.GetValue(null)!);
                        Assert.Equal(StyleReloadFailureKind.None, (StyleReloadFailureKind)lastKindProp.GetValue(null)!);
                        Assert.Null(lastErrProp.GetValue(null));
                        Assert.Single(publishedSnapshots);
                        Assert.Equal(2u, publishedSnapshots[0].Version);
                        Assert.Equal(hotReloadCountBefore, RaviaHotReloadRegistry.UpdateCount);
                        Assert.Equal(0, wakeupCount);
                        Assert.False(host.DrainPendingHotReload());

                        // ApplyLatestProviderOnUiThread swaps host cleanly from v1 -> v2 (and subsequent call is 0-work no-op).
                        _ = RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(host);
                        Assert.Equal(2u, host.ActiveStyleProvider!.Version);
                        Assert.Equal(StyleImpact.None, RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(host));

                        // 2. Failed Debug Hot Reload sequence: ClearCache fails -> UpdateApplication MUST do 0 work!
                        Func<uint, ImmutableStyleProvider[]> throwingFactory = _ => throw new InvalidOperationException("Simulated reload syntax/runtime failure");
                        object?[] args = [0u, null, throwingFactory, null];
                        bool failedOk = (bool)tryClearForTest.Invoke(null, args)!;
                        Assert.False(failedOk);
                        Assert.Equal(2u, (uint)args[0]!);
                        Assert.Contains("Simulated reload", (string?)args[1], StringComparison.Ordinal);

                        hostUpdateAppCore.Invoke(null, [new[] { providersType }]);
                        updateAppCore.Invoke(null, [new[] { providersType }]);

                        Assert.Equal(2u, (uint)curVerProp.GetValue(null)!);
                        Assert.Equal(StyleReloadFailureKind.BuildFailed, (StyleReloadFailureKind)lastKindProp.GetValue(null)!);
                        Assert.Single(publishedSnapshots); // STILL 1 — failed reload fired 0 ProvidersReloaded events!
                        Assert.Equal(2u, RaviaStyleReloadRegistry.LastGoodSnapshot!.Value.Version);
                        Assert.Equal(hotReloadCountBefore, RaviaHotReloadRegistry.UpdateCount);
                        Assert.Equal(0, wakeupCount);
                        Assert.False(host.DrainPendingHotReload());
                        Assert.Equal(2u, ((ImmutableStyleProvider)glassProp.GetValue(null)!).Version);

                        // 3. Validation failure (empty array) retains last-good v2 with ValidationFailed.
                        Func<uint, ImmutableStyleProvider[]> emptyFactory = _ => Array.Empty<ImmutableStyleProvider>();
                        object?[] valArgs = [0u, null, emptyFactory, null];
                        Assert.False((bool)tryClearForTest.Invoke(null, valArgs)!);
                        Assert.Equal(StyleReloadFailureKind.ValidationFailed, (StyleReloadFailureKind)lastKindProp.GetValue(null)!);
                        Assert.Equal(2u, (uint)curVerProp.GetValue(null)!);

                        // 4. Mixed update ([providersType, typeof(DummyHotReloadComponent)]) strips providersType and forwards ONLY DummyHotReloadComponent!
                        hostUpdateAppCore.Invoke(null, [new[] { providersType, typeof(DummyHotReloadComponent) }]);
                        Assert.Equal(hotReloadCountBefore + 1, RaviaHotReloadRegistry.UpdateCount);
                        Assert.Equal(1, wakeupCount);
                        Assert.True(host.DrainPendingHotReload());
                    }
                    finally
                    {
                        RaviaStyleReloadRegistry.ProvidersReloaded -= onReload;
                    }
                }
                finally
                {
                    RaviaHotReloadRegistry.Unregister(host);
                }
            }
            finally
            {
                alc.Unload();
            }
        }
        finally
        {
            ResetStyleReloadRegistryForTests();
        }
    }

    [Fact]
    public void B9e_MF6_ManifestShapeHashSensitivityCollisionAndReleaseAot()
    {
        ResetStyleReloadRegistryForTests();
        try
        {
            const string baseTheme = "@theme { --spacing-control: 10px; --color-brand: #3b82f6; }\n";
            const string baseDefault = ".surface { padding: 8px; }\nButton { padding: var(--spacing-control); }\nButton.primary { background: var(--color-brand); }\n@scope editor { Button { padding: 4px; } }\n";
            const string baseGlass = "@theme { --spacing-control: 12px; }\n.surface { padding: 10px; }\nButton { padding: var(--spacing-control); }\nButton.primary { background: var(--color-brand); }\n@scope editor { Button { padding: 6px; } }\n";
            const string baseTargetCs = """
                using Ravia;
                [assembly: RaviaStyleLibraryAlias("App")]
                namespace Mf6App;
                [RaviaStyleTarget("App/Meter")]
                [RaviaStylePart("fill")]
                public sealed class Meter : RaviaComponent
                {
                    public override void Render(scoped ref FrameBuilder b) { }
                }
                """;

            ulong GetShapeHash(string[] cs, (string Path, string Content)[] files, bool isDebug = true)
            {
                (CSharpCompilation c, ImmutableArray<SyntaxTree> trees, ImmutableArray<Diagnostic> g, ImmutableArray<Diagnostic> d) =
                    CompileApp("Mf6Probe", "Mf6App", cs, files, isDebug: isDebug);
                Assert.Empty(g);
                Assert.Empty(d);
                string src = trees.Single(t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal)).ToString();
                int idx = src.IndexOf("public const ulong ManifestShapeHash = 0x", StringComparison.Ordinal);
                Assert.True(idx >= 0);
                string hex = src.Substring(idx + "public const ulong ManifestShapeHash = 0x".Length, 16);
                _ = c;
                return Convert.ToUInt64(hex, 16);
            }

            (string, string)[] baseFiles =
            [
                ("/app/ravia.theme.css", baseTheme),
                ("/app/Styles/Default.ravia.css", baseDefault),
                ("/app/Styles/Glass.ravia.css", baseGlass),
            ];

            ulong baseHash = GetShapeHash([baseTargetCs], baseFiles);

            // Rule body edit & non-color @theme VALUE edit must preserve ManifestShapeHash (hot-reloadable!).
            ulong bodyEditHash = GetShapeHash([baseTargetCs],
            [
                ("/app/ravia.theme.css", "@theme { --spacing-control: 16px; --color-brand: #3b82f6; }\n"),
                ("/app/Styles/Default.ravia.css", baseDefault.Replace("padding: 8px;", "padding: 20px;", StringComparison.Ordinal)),
                ("/app/Styles/Glass.ravia.css", baseGlass.Replace("--spacing-control: 12px;", "--spacing-control: 18px;", StringComparison.Ordinal)),
            ]);
            Assert.Equal(baseHash, bodyEditHash);

            // Every shape mutation MUST alter ManifestShapeHash:
            // 1. Adding a system
            Assert.NotEqual(baseHash, GetShapeHash([baseTargetCs], [.. baseFiles, ("/app/Styles/Compact.ravia.css", ".surface { padding: 4px; }\nButton.primary { padding: 2px; }\n@scope editor { Button { padding: 2px; } }\n")]));
            // 2. Adding a public .class
            Assert.NotEqual(baseHash, GetShapeHash([baseTargetCs],
            [
                ("/app/ravia.theme.css", baseTheme),
                ("/app/Styles/Default.ravia.css", baseDefault + ".badge { padding: 2px; }\n"),
                ("/app/Styles/Glass.ravia.css", baseGlass + ".badge { padding: 4px; }\n"),
            ]));
            // 3. Adding a variant
            Assert.NotEqual(baseHash, GetShapeHash([baseTargetCs],
            [
                ("/app/ravia.theme.css", baseTheme),
                ("/app/Styles/Default.ravia.css", baseDefault + "Button.ghost { padding: 2px; }\n"),
                ("/app/Styles/Glass.ravia.css", baseGlass + "Button.ghost { padding: 4px; }\n"),
            ]));
            // 4. Adding a @scope
            Assert.NotEqual(baseHash, GetShapeHash([baseTargetCs],
            [
                ("/app/ravia.theme.css", baseTheme),
                ("/app/Styles/Default.ravia.css", baseDefault + "@scope inspector { Button { padding: 2px; } }\n"),
                ("/app/Styles/Glass.ravia.css", baseGlass + "@scope inspector { Button { padding: 4px; } }\n"),
            ]));
            // 5. Adding [RaviaStylePart]
            Assert.NotEqual(baseHash, GetShapeHash([baseTargetCs.Replace("[RaviaStylePart(\"fill\")]", "[RaviaStylePart(\"fill\")]\n[RaviaStylePart(\"track\")]", StringComparison.Ordinal)], baseFiles));
            // 6. Removing [RaviaStyleTarget]
            Assert.NotEqual(baseHash, GetShapeHash([], baseFiles));
            // 7. Adding a newly styled built-in primitive (changes emitted RaviaStyleTargets)
            Assert.NotEqual(baseHash, GetShapeHash([baseTargetCs],
            [
                ("/app/ravia.theme.css", baseTheme),
                ("/app/Styles/Default.ravia.css", baseDefault + "Box { padding: 4px; }\n"),
                ("/app/Styles/Glass.ravia.css", baseGlass),
            ]));
            // 8. Adding a non-color @theme token name
            Assert.NotEqual(baseHash, GetShapeHash([baseTargetCs],
            [
                ("/app/ravia.theme.css", baseTheme.Replace("--spacing-control: 10px;", "--spacing-control: 10px; --spacing-extra: 4px;", StringComparison.Ordinal)),
                ("/app/Styles/Default.ravia.css", baseDefault),
                ("/app/Styles/Glass.ravia.css", baseGlass),
            ]));

            // Runtime ManifestShapeChanged rejection via TryReload + Styles/CurrentVersion.ravia.css & Styles/TryReloadCore.ravia.css non-collision!
            (CSharpCompilation colComp, _, ImmutableArray<Diagnostic> colGen, ImmutableArray<Diagnostic> colDiags) = CompileApp(
                "Mf6CollisionApp",
                "Mf6App",
                [baseTargetCs],
                [
                    ("/app/ravia.theme.css", baseTheme),
                    ("/app/Styles/Default.ravia.css", baseDefault),
                    ("/app/Styles/CurrentVersion.ravia.css", ".surface { padding: 6px; }\nButton.primary { padding: 4px; }\n@scope editor { Button { padding: 4px; } }\n"),
                    ("/app/Styles/TryReloadCore.ravia.css", ".surface { padding: 5px; }\nButton.primary { padding: 3px; }\n@scope editor { Button { padding: 3px; } }\n"),
                ],
                isDebug: true);
            Assert.Empty(colGen);
            Assert.Empty(colDiags);

            byte[] colBytes = EmitBytes(colComp);
            var alc = new CollectibleAlc();
            try
            {
                using var ms = new MemoryStream(colBytes);
                Assembly asm = alc.LoadFromStream(ms);
                Type providersType = asm.GetType("Mf6App.RaviaStyleProviders")!;
                Assert.NotNull(providersType.GetProperty("CurrentVersion2")); // Disambiguated from CurrentVersion!
                Assert.NotNull(providersType.GetProperty("TryReloadCore")); // Does not collide with __TryReloadCore!

                int reloadEvents = 0;
                Action<StyleReloadSnapshot> handler = _ => reloadEvents++;
                RaviaStyleReloadRegistry.ProvidersReloaded += handler;
                try
                {
                    MethodInfo tryReload = providersType.GetMethod("TryReload")!;
                    object?[] args = [0u, null, null, baseHash ^ 0xDEAD_BEEFUL];
                    bool ok = (bool)tryReload.Invoke(null, args)!;
                    Assert.False(ok);
                    Assert.Equal(1u, (uint)args[0]!);
                    Assert.Contains("rebuild", (string?)args[1], StringComparison.OrdinalIgnoreCase);
                    Assert.Equal(StyleReloadFailureKind.ManifestShapeChanged, (StyleReloadFailureKind)providersType.GetProperty("LastReloadFailureKind")!.GetValue(null)!);
                    Assert.Equal(0, reloadEvents);
                }
                finally
                {
                    RaviaStyleReloadRegistry.ProvidersReloaded -= handler;
                }
            }
            finally
            {
                alc.Unload();
            }

            // Release (!DEBUG) compilation with a separate prebuilt binary Acme library (Acme/Meter + @part fill):
            // 0 warnings, const float tokens, NO MetadataUpdateHandler!
            const string prebuiltAcmeCs = """
                using Ravia;
                [assembly: RaviaStyleLibraryAlias("Acme")]
                namespace Acme.Prebuilt;
                [RaviaStyleTarget("Acme/Meter")]
                [RaviaStylePart("fill")]
                public sealed class AcmeMeter : RaviaComponent
                {
                    public override void Render(scoped ref FrameBuilder b) { }
                }
                """;
            (CSharpCompilation acmeLibComp, _, ImmutableArray<Diagnostic> acmeGen, ImmutableArray<Diagnostic> acmeDiags) = CompileApp(
                "Acme.PrebuiltLib",
                "Acme.Prebuilt",
                [prebuiltAcmeCs],
                [],
                isDebug: false);
            Assert.Empty(acmeGen);
            Assert.Empty(acmeDiags);
            byte[] acmeLibBytes = EmitBytes(acmeLibComp);
            MetadataReference prebuiltAcmeRef = MetadataReference.CreateFromImage(acmeLibBytes);

            (CSharpCompilation relComp, _, ImmutableArray<Diagnostic> relGen, ImmutableArray<Diagnostic> relDiags) = CompileApp(
                "Mf6ReleaseApp",
                "Mf6Rel",
                [],
                [
                    ("/app/ravia.theme.css", baseTheme),
                    ("/app/Styles/Glass.ravia.css", "@theme { --spacing-control: 12px; }\nAcme/Meter { padding: 8px; @part fill { background: var(--color-brand); } }\n"),
                ],
                extraRefs: [prebuiltAcmeRef],
                isDebug: false);
            Assert.Empty(relGen);
            Assert.Empty(relDiags);
            byte[] relBytes = EmitBytes(relComp);
            var relAlc = new CollectibleAlc(new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["Acme.PrebuiltLib"] = acmeLibBytes,
            });
            try
            {
                using var ms = new MemoryStream(relBytes);
                Assembly relAsm = relAlc.LoadFromStream(ms);
                Assert.DoesNotContain(relAsm.GetCustomAttributesData(), a => a.AttributeType.Name == "MetadataUpdateHandlerAttribute");
                Type relStyleTokens = relAsm.GetType("Mf6Rel.RaviaStyleTokens")!;
                FieldInfo constField = relStyleTokens.GetNestedType("Glass")!.GetNestedType("Spacing")!.GetField("Control")!;
                Assert.True(constField.IsLiteral);
                Assert.Equal(12f, (float)constField.GetRawConstantValue()!);
            }
            finally
            {
                relAlc.Unload();
            }
        }
        finally
        {
            ResetStyleReloadRegistryForTests();
        }
    }

    [Fact]
    public void E9c_ChangedPrivateHelper_UpdatesEveryRuleThatAppliesIt()
    {
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation([]);
        ISourceGenerator[] gens = [new RaviaStylesheetGenerator().AsSourceGenerator()];
        var optsProvider = new ProjectOptionsProvider("HelperApp", "/app", emitWeb: true);
        AdditionalText before = new InMemoryAdditionalText("/app/Styles/Default.ravia.css", HelperCss(11));
        AdditionalText after = new InMemoryAdditionalText("/app/Styles/Default.ravia.css", HelperCss(13));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(gens, [before], CreateParseOpts(isDebug: true), optsProvider);
        driver = driver.RunGenerators(comp);
        AssertRadius(driver.GetRunResult(), present: 11, absent: 13);
        driver = driver.ReplaceAdditionalText(before, after).RunGenerators(comp);
        AssertRadius(driver.GetRunResult(), present: 13, absent: 11);

        static string HelperCss(int radius) => $$"""
            .helper { border-radius: {{radius}}px; }
            Button { @apply helper; }
            TextInput { @apply helper; }
            """;

        static void AssertRadius(GeneratorDriverRunResult run, int present, int absent)
        {
            Assert.Empty(run.Diagnostics);
            string providers = run.GeneratedTrees.Single(t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal)).ToString();
            string css = run.GeneratedTrees.Single(t => t.FilePath.EndsWith("RaviaWebDesignSystemCss.g.cs", StringComparison.Ordinal)).ToString();
            foreach (string output in new[] { providers, css })
            {
                string unit = output == css ? "px" : "f";
                Assert.DoesNotContain($"{absent}{unit}", output, StringComparison.Ordinal);
            }

            // One rule sets four corners, so a plain count would pass with a single updated control.
            foreach (string target in new[] { "Button", "TextInput" })
            {
                Match rule = Regex.Match(providers, $@"StyleTargetId\(0x{StyleTargetId.ForPrimitive(target).Value:X}UL\)\), (?<patch>\w+)\(\)");
                Assert.True(rule.Success, $"No generated rule for {target}.");
                Assert.Matches(
                    $@"StyleOverride {rule.Groups["patch"].Value}\(\) => [^;]*Corners\({present}f, {present}f, {present}f, {present}f\)",
                    providers);
                Assert.Matches(
                    $@"\[data-ravia-target=\\""ravia/{target}\\""\][^{{}}]*\{{ border-top-left-radius: {present}px; border-top-right-radius: {present}px; border-bottom-left-radius: {present}px; border-bottom-right-radius: {present}px; \}}",
                    css);
            }
        }
    }

    [Fact]
    public void B9e_MF7_StaleGeneratedFiles_RoslynIncrementalAndMsBuildDiskCleanup()
    {
        // Part 1: Roslyn incremental driver drop on delete, rename, and remove-all (restoring zero-style fast path).
        CSharpParseOptions parseOpts = CreateParseOpts(isDebug: true);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation([]);
        ISourceGenerator[] gens = [new RaviaStylesheetGenerator().AsSourceGenerator()];
        var optsProvider = new ProjectOptionsProvider("Mf7App", "/app", emitWeb: true);

        AdditionalText defText = new InMemoryAdditionalText("/app/Styles/Default.ravia.css", "Button { padding: 8px; }\n");
        AdditionalText glassText = new InMemoryAdditionalText("/app/Styles/Glass.ravia.css", "Button { padding: 12px; }\n");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(gens, [defText, glassText], parseOpts, optsProvider);
        driver = driver.RunGenerators(comp);
        string step1Src = driver.GetRunResult().GeneratedTrees.Single(t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("public static global::Ravia.DesignSystemId Glass", step1Src, StringComparison.Ordinal);
        string step1WebCss = driver.GetRunResult().GeneratedTrees.Single(t => t.FilePath.EndsWith("RaviaWebDesignSystemCss.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("data-ravia-system=\\\"glass\\\"", step1WebCss, StringComparison.Ordinal);

        // Delete Glass.ravia.css -> DesignSystems.Glass AND stale Glass Web CSS rules disappear cleanly.
        driver = driver.RemoveAdditionalTexts([glassText]).RunGenerators(comp);
        string step2Src = driver.GetRunResult().GeneratedTrees.Single(t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal)).ToString();
        Assert.DoesNotContain("DesignSystemId Glass", step2Src, StringComparison.Ordinal);
        string step2WebCss = driver.GetRunResult().GeneratedTrees.Single(t => t.FilePath.EndsWith("RaviaWebDesignSystemCss.g.cs", StringComparison.Ordinal)).ToString();
        Assert.DoesNotContain("data-ravia-system=\\\"glass\\\"", step2WebCss, StringComparison.Ordinal);

        // Rename Default.ravia.css -> Compact.ravia.css
        AdditionalText compactText = new InMemoryAdditionalText("/app/Styles/Compact.ravia.css", "Button { padding: 4px; }\n");
        driver = driver.RemoveAdditionalTexts([defText]).AddAdditionalTexts([compactText]).RunGenerators(comp);
        string step3Src = driver.GetRunResult().GeneratedTrees.Single(t => t.FilePath.EndsWith("RaviaStyleProviders.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("DesignSystemId Compact", step3Src, StringComparison.Ordinal);

        // Remove all stylesheets -> zero-style fast path restored (0 emitted style files!).
        driver = driver.RemoveAdditionalTexts([compactText]).RunGenerators(comp);
        Assert.Empty(driver.GetRunResult().GeneratedTrees);

        // Part 2: Real multi-step MSBuild dotnet build under /tmp/ravia-b9e-* with EmitCompilerGeneratedFiles=true
        // using SDK default $(IntermediateOutputPath)generated (NOT setting CompilerGeneratedFilesOutputPath!).
        string repoRoot = FindRepoRoot();
        string baseTmp = Directory.Exists("/private/tmp") ? (Environment.GetEnvironmentVariable("RAVIA_RUN_TMP") ?? "/private/tmp") : "/tmp";
        string tempDir = Path.Combine(baseTmp, "ravia-b9e-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            string raviaCsproj = Path.Combine(repoRoot, "src", "Ravia", "Ravia.csproj");
            string compilerCsproj = Path.Combine(repoRoot, "src", "Ravia.Compiler", "Ravia.Compiler.csproj");
            string compilerProps = Path.Combine(repoRoot, "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.props");
            string compilerTargets = Path.Combine(repoRoot, "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.targets");

            string projPath = Path.Combine(tempDir, "StaleTestApp.csproj");
            File.WriteAllText(projPath, $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <Import Project="{compilerProps}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="{raviaCsproj}" />
                    <ProjectReference Include="{compilerCsproj}" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
                  </ItemGroup>
                  <Import Project="{compilerTargets}" />
                </Project>
                """);
            File.WriteAllText(Path.Combine(tempDir, "Anchor.cs"), "namespace StaleTestApp; public static class Anchor { }\n");
            string glassFile = Path.Combine(stylesDir, "Glass.ravia.css");
            File.WriteAllText(glassFile, "Button { padding: 10px; }\n");

            string genProvidersPath = Path.Combine(
                tempDir, "obj", "Debug", "net11.0", "generated",
                "Ravia.Compiler", "Ravia.Compiler.Styling.RaviaStylesheetGenerator",
                "RaviaStyleProviders.g.cs");

            // Build 1: generates RaviaStyleProviders.g.cs in default $(IntermediateOutputPath)generated.
            RunDotnetBuild(projPath);
            Assert.True(File.Exists(genProvidersPath), $"Expected generated file at '{genProvidersPath}'.");

            // Build 2: second NO-OP incremental build MUST preserve valid RaviaStyleProviders.g.cs on disk!
            RunDotnetBuild(projPath, noRestore: true);
            Assert.True(File.Exists(genProvidersPath), "No-op incremental rebuild must NOT delete valid RaviaStyleProviders.g.cs on disk.");

            // Build 3: delete Glass.ravia.css -> stale RaviaStyleProviders.g.cs MUST be cleaned from disk!
            File.Delete(glassFile);
            RunDotnetBuild(projPath, noRestore: true);
            Assert.False(File.Exists(genProvidersPath), "Deleting the last stylesheet must clean stale RaviaStyleProviders.g.cs from disk.");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task M3_GeneratedCacheCommit_IsAtomicAcrossConcurrentReaders()
    {
        ResetStyleReloadRegistryForTests();
        try
        {
            const string themeCss = "@theme { --spacing-control: 10px; --color-brand: #3b82f6; }\n";
            const string defaultCss = "Button { padding: var(--spacing-control); }\n";
            const string glassCss = "@theme { --spacing-control: 12px; }\nButton { padding: var(--spacing-control); }\n";

            (CSharpCompilation comp, _, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) = CompileApp(
                "M3AtomicCommitApp",
                "M3App",
                [],
                [
                    ("/app/ravia.theme.css", themeCss),
                    ("/app/Styles/Default.ravia.css", defaultCss),
                    ("/app/Styles/Glass.ravia.css", glassCss),
                ],
                isDebug: true);
            Assert.Empty(genDiags);
            Assert.Empty(compDiags);

            byte[] bytes = EmitBytes(comp);
            var alc = new CollectibleAlc();
            try
            {
                using var ms = new MemoryStream(bytes);
                Assembly asm = alc.LoadFromStream(ms);
                Type providersType = asm.GetType("M3App.RaviaStyleProviders")!;
                var getGlass = (Func<ImmutableStyleProvider>)Delegate.CreateDelegate(
                    typeof(Func<ImmutableStyleProvider>),
                    providersType.GetProperty("Glass")!.GetMethod!);
                var getAll = (Func<ImmutableStyleProvider[]>)Delegate.CreateDelegate(
                    typeof(Func<ImmutableStyleProvider[]>),
                    providersType.GetProperty("All")!.GetMethod!);
                var getVersion = (Func<uint>)Delegate.CreateDelegate(
                    typeof(Func<uint>),
                    providersType.GetProperty("CurrentVersion")!.GetMethod!);
                MethodInfo tryReload = providersType.GetMethod("TryReload")!;

                // Prime v1 generation before starting concurrent readers.
                Assert.Equal(1u, getGlass().Version);
                Assert.Equal(1u, getVersion());

                var errors = new ConcurrentQueue<Exception>();
                using var initialReadReady = new CountdownEvent(4);
                using var doneCts = new CancellationTokenSource();
                long readCount = 0;
                Task[] readers = new Task[4];

                for (int t = 0; t < readers.Length; t++)
                {
                    readers[t] = Task.Run(() =>
                    {
                        bool signaled = false;
                        try
                        {
                            while (!doneCts.IsCancellationRequested)
                            {
                                ImmutableStyleProvider g = getGlass();
                                uint v = getVersion();
                                ImmutableStyleProvider[] all = getAll();
                                if (g.Version > v)
                                {
                                    errors.Enqueue(new InvalidOperationException($"Torn commit observed: Glass.Version={g.Version} > CurrentVersion={v}."));
                                    return;
                                }

                                if (all.Length != 2 || all[0].Version != all[1].Version)
                                {
                                    errors.Enqueue(new InvalidOperationException($"Torn All array observed: [{all[0].Version}, {all[1].Version}]."));
                                    return;
                                }

                                if (v > all[0].Version)
                                {
                                    errors.Enqueue(new InvalidOperationException($"Torn commit observed: CurrentVersion={v} > All[0].Version={all[0].Version}."));
                                    return;
                                }

                                Interlocked.Increment(ref readCount);
                                if (!signaled)
                                {
                                    signaled = true;
                                    initialReadReady.Signal();
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            errors.Enqueue(ex);
                        }
                        finally
                        {
                            if (!signaled)
                            {
                                initialReadReady.Signal();
                            }
                        }
                    });
                }

                try
                {
                    Assert.True(initialReadReady.Wait(TimeSpan.FromSeconds(10)), "Timed out waiting for concurrent readers to complete their initial read.");

                    object?[] firstArgs = [0u, null, null, null];
                    Assert.True((bool)tryReload.Invoke(null, firstArgs)!);

                    long readsAfterFirstCommit = Volatile.Read(ref readCount);
                    Assert.True(
                        SpinWait.SpinUntil(() => Volatile.Read(ref readCount) > readsAfterFirstCommit || !errors.IsEmpty, TimeSpan.FromSeconds(5)),
                        "Timed out waiting for concurrent readers to overlap commit 1 and subsequent commits.");

                    for (uint i = 1u; i < 64u; i++)
                    {
                        object?[] args = [0u, null, null, null];
                        Assert.True((bool)tryReload.Invoke(null, args)!);
                    }
                }
                finally
                {
                    doneCts.Cancel();
                    await Task.WhenAll(readers);
                }

                Assert.Empty(errors);
                Assert.True(Volatile.Read(ref readCount) >= readers.Length + 1, "Expected concurrent readers to observe overlapping reads.");
                Assert.Equal(65u, getVersion());
                Assert.Equal(65u, getGlass().Version);
            }
            finally
            {
                alc.Unload();
            }
        }
        finally
        {
            ResetStyleReloadRegistryForTests();
        }
    }

    [Fact]
    public void M4_ReloadSnapshotsAndAll_AreImmutableAgainstSubscriberAndCallerMutation()
    {
        ResetStyleReloadRegistryForTests();
        try
        {
            const string themeCss = "@theme { --spacing-control: 10px; --color-brand: #3b82f6; }\n";
            const string defaultCss = "Button { padding: var(--spacing-control); }\n";
            const string glassCss = "@theme { --spacing-control: 12px; }\nButton { padding: var(--spacing-control); }\n";

            (CSharpCompilation comp, _, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) = CompileApp(
                "M4ImmutableSnapshotApp",
                "M4App",
                [],
                [
                    ("/app/ravia.theme.css", themeCss),
                    ("/app/Styles/Default.ravia.css", defaultCss),
                    ("/app/Styles/Glass.ravia.css", glassCss),
                ],
                isDebug: true);
            Assert.Empty(genDiags);
            Assert.Empty(compDiags);

            byte[] bytes = EmitBytes(comp);
            var alc = new CollectibleAlc();
            try
            {
                using var ms = new MemoryStream(bytes);
                Assembly asm = alc.LoadFromStream(ms);
                Type providersType = asm.GetType("M4App.RaviaStyleProviders")!;
                PropertyInfo allProp = providersType.GetProperty("All")!;
                PropertyInfo glassProp = providersType.GetProperty("Glass")!;
                MethodInfo tryReload = providersType.GetMethod("TryReload")!;

                // 1. Caller mutating RaviaStyleProviders.All[0] must NOT corrupt cached generation!
                var v1All = (ImmutableStyleProvider[])allProp.GetValue(null)!;
                ImmutableStyleProvider glassV1 = (ImmutableStyleProvider)glassProp.GetValue(null)!;
                v1All[0] = null!;
                v1All[1] = null!;
                var v1AllAgain = (ImmutableStyleProvider[])allProp.GetValue(null)!;
                Assert.NotNull(v1AllAgain[0]);
                Assert.NotNull(v1AllAgain[1]);
                Assert.Same(glassV1, v1AllAgain[1]);

                // 2. Listener 1 attempts to cast/mutate Providers; Listener 2, LastGoodSnapshot, All, and ApplyLatestProviderOnUiThread stay intact!
                bool listener1CastRejected = false;
                bool listener1MutationRejected = false;
                ImmutableStyleProvider? listener2SawFirst = null;
                ImmutableStyleProvider? listener2SawSecond = null;

                Action<StyleReloadSnapshot> listener1 = snap =>
                {
                    listener1CastRejected = snap.Providers is not ImmutableStyleProvider[] && snap.Providers is not IStyleProvider[];
                    try
                    {
                        ((IList<ImmutableStyleProvider>)snap.Providers)[0] = null!;
                    }
                    catch (NotSupportedException)
                    {
                        listener1MutationRejected = true;
                    }
                };
                Action<StyleReloadSnapshot> listener2 = snap =>
                {
                    listener2SawFirst = snap.Providers[0];
                    listener2SawSecond = snap.Providers[1];
                };

                RaviaStyleReloadRegistry.ProvidersReloaded += listener1;
                RaviaStyleReloadRegistry.ProvidersReloaded += listener2;
                try
                {
                    object?[] args = [0u, null, null, null];
                    Assert.True((bool)tryReload.Invoke(null, args)!);
                }
                finally
                {
                    RaviaStyleReloadRegistry.ProvidersReloaded -= listener1;
                    RaviaStyleReloadRegistry.ProvidersReloaded -= listener2;
                }

                Assert.True(listener1CastRejected);
                Assert.True(listener1MutationRejected);
                Assert.NotNull(listener2SawFirst);
                Assert.NotNull(listener2SawSecond);
                Assert.Equal(2u, listener2SawSecond!.Version);

                StyleReloadSnapshot lastGood = RaviaStyleReloadRegistry.LastGoodSnapshot!.Value;
                Assert.NotNull(lastGood.Providers[0]);
                Assert.NotNull(lastGood.Providers[1]);

                var host = new ComponentHost();
                host.AttachStyleProvider(glassV1);
                _ = RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(host);
                Assert.Equal(2u, host.ActiveStyleProvider!.Version);

                // 3. Mutating an input array after constructing StyleReloadSnapshot manually does not mutate snapshot!
                var mutableInput = new[] { glassV1 };
                var manualSnapshot = new StyleReloadSnapshot(1u, mutableInput, 0x123UL);
                mutableInput[0] = null!;
                Assert.Same(glassV1, manualSnapshot.Providers[0]);
            }
            finally
            {
                alc.Unload();
            }
        }
        finally
        {
            ResetStyleReloadRegistryForTests();
        }
    }

    [Fact]
    public void M5_NestedStyleTokenTypes_FilteredOnFailedReloadAndAllowedOnValidReload()
    {
        ResetStyleReloadRegistryForTests();
        try
        {
            const string themeCss = "@theme { --spacing-control: 10px; --color-brand: #3b82f6; }\n";
            const string defaultCss = "Button { padding: var(--spacing-control); }\n";
            const string glassCss = "@theme { --spacing-control: 12px; }\nButton { padding: var(--spacing-control); }\n";

            (CSharpCompilation comp, _, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) = CompileApp(
                "M5TokenFilterApp",
                "M5App",
                [],
                [
                    ("/app/ravia.theme.css", themeCss),
                    ("/app/Styles/Default.ravia.css", defaultCss),
                    ("/app/Styles/Glass.ravia.css", glassCss),
                ],
                isDebug: true);
            Assert.Empty(genDiags);
            Assert.Empty(compDiags);

            byte[] bytes = EmitBytes(comp);
            var alc = new CollectibleAlc();
            try
            {
                using var ms = new MemoryStream(bytes);
                Assembly asm = alc.LoadFromStream(ms);
                Type providersType = asm.GetType("M5App.RaviaStyleProviders")!;
                Type glassSpacingTokenType = asm.GetType("M5App.RaviaStyleTokens")!
                    .GetNestedType("Glass")!
                    .GetNestedType("Spacing")!;
                MethodInfo clearCacheCore = providersType.GetMethod("__ClearCacheCore", BindingFlags.Static | BindingFlags.NonPublic)!;
                MethodInfo updateAppCore = providersType.GetMethod("__UpdateApplicationCore", BindingFlags.Static | BindingFlags.NonPublic)!;
                MethodInfo tryClearForTest = providersType.GetMethod("__TryReloadForClearCache", BindingFlags.Static | BindingFlags.NonPublic)!;
                MethodInfo hostUpdateAppCore = typeof(RaviaHotReloadHandler).GetMethod("UpdateApplicationCore", BindingFlags.Static | BindingFlags.NonPublic)!;

                var host = new ComponentHost();
                int wakeups = 0;
                RaviaHotReloadRegistry.Register(host, () => wakeups++);
                var dispatchedBatches = new List<Type[]?>();
                Action<Type[]?> onApplied = types => dispatchedBatches.Add(types);
                RaviaHotReloadRegistry.HotReloadApplied += onApplied;
                try
                {
                    // 1. Failed style reload -> token-only [RaviaStyleTokens.Glass.Spacing] causes 0 ComponentHost invalidations!
                    Func<uint, ImmutableStyleProvider[]> throwingFactory = _ => throw new InvalidOperationException("Simulated token edit failure");
                    object?[] failArgs = [0u, null, throwingFactory, null];
                    Assert.False((bool)tryClearForTest.Invoke(null, failArgs)!);

                    long updatesBefore = RaviaHotReloadRegistry.UpdateCount;
                    hostUpdateAppCore.Invoke(null, [new[] { glassSpacingTokenType }]);
                    updateAppCore.Invoke(null, [new[] { glassSpacingTokenType }]);

                    Assert.Equal(updatesBefore, RaviaHotReloadRegistry.UpdateCount);
                    Assert.Equal(0, wakeups);
                    Assert.False(host.DrainPendingHotReload());
                    Assert.Empty(dispatchedBatches);

                    // 2. Failed reload with mixed [RaviaStyleProviders, RaviaStyleTokens.Glass.Spacing, DummyHotReloadComponent]
                    //    filters BOTH style types and forwards ONLY DummyHotReloadComponent!
                    hostUpdateAppCore.Invoke(null, [new[] { providersType, glassSpacingTokenType, typeof(DummyHotReloadComponent) }]);
                    Assert.Equal(updatesBefore + 1, RaviaHotReloadRegistry.UpdateCount);
                    Assert.Equal(1, wakeups);
                    Assert.True(host.DrainPendingHotReload());
                    Assert.Single(dispatchedBatches);
                    Assert.Equal(new[] { typeof(DummyHotReloadComponent) }, dispatchedBatches[0]);

                    // 3. Subsequent valid token reload -> RaviaStyleTokens.Glass.Spacing passes through so token readers refresh,
                    //    while RaviaStyleProviders is stripped and publishes v2 via ProvidersReloaded!
                    dispatchedBatches.Clear();
                    int reloadEvents = 0;
                    Action<StyleReloadSnapshot> onReload = _ => reloadEvents++;
                    RaviaStyleReloadRegistry.ProvidersReloaded += onReload;
                    try
                    {
                        clearCacheCore.Invoke(null, [new[] { glassSpacingTokenType }]);
                        hostUpdateAppCore.Invoke(null, [new[] { providersType, glassSpacingTokenType }]);
                        updateAppCore.Invoke(null, [new[] { glassSpacingTokenType }]);
                    }
                    finally
                    {
                        RaviaStyleReloadRegistry.ProvidersReloaded -= onReload;
                    }

                    Assert.Equal(1, reloadEvents);
                    Assert.Single(dispatchedBatches);
                    Assert.Equal(new[] { glassSpacingTokenType }, dispatchedBatches[0]);
                    Assert.True(host.DrainPendingHotReload());
                }
                finally
                {
                    RaviaHotReloadRegistry.HotReloadApplied -= onApplied;
                    RaviaHotReloadRegistry.Unregister(host);
                }
            }
            finally
            {
                alc.Unload();
            }
        }
        finally
        {
            ResetStyleReloadRegistryForTests();
        }
    }

    [Fact]
    public void M6_TrackedStyleProviderTypes_DoNotPinCollectibleAssembliesWithoutReset()
    {
        const string themeCss = "@theme { --spacing-control: 10px; --color-brand: #3b82f6; }\n";
        const string defaultCss = "Button { padding: var(--spacing-control); }\n";
        const string glassCss = "@theme { --spacing-control: 12px; }\nButton { padding: var(--spacing-control); }\n";

        (CSharpCompilation comp, _, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) = CompileApp(
            "M6CollectibleApp",
            "M6App",
            [],
            [
                ("/app/ravia.theme.css", themeCss),
                ("/app/Styles/Default.ravia.css", defaultCss),
                ("/app/Styles/Glass.ravia.css", glassCss),
            ],
            isDebug: true);
        Assert.Empty(genDiags);
        Assert.Empty(compDiags);
        byte[] bytes = EmitBytes(comp);

        // Intentionally do NOT call ResetStyleReloadRegistryForTests() between load/unload and GC assertion!
        WeakReference[] alcRefs =
        [
            LoadExerciseAndUnloadCollectibleProviderAssembly(bytes, leavePendingClearCache: false),
            LoadExerciseAndUnloadCollectibleProviderAssembly(bytes, leavePendingClearCache: true),
            LoadExerciseAndUnloadCollectibleProviderAssembly(bytes, leavePendingClearCache: false),
        ];

        for (int attempt = 0; attempt < 15; attempt++)
        {
            bool anyAlive = false;
            for (int i = 0; i < alcRefs.Length; i++)
            {
                if (alcRefs[i].IsAlive)
                {
                    anyAlive = true;
                    break;
                }
            }

            if (!anyAlive)
            {
                break;
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        for (int i = 0; i < alcRefs.Length; i++)
        {
            Assert.False(
                alcRefs[i].IsAlive,
                $"Collectible AssemblyLoadContext #{i} remained pinned by RaviaStyleReloadRegistry without ResetForTests().");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadExerciseAndUnloadCollectibleProviderAssembly(byte[] assemblyBytes, bool leavePendingClearCache)
    {
        var alc = new CollectibleAlc();
        using (var ms = new MemoryStream(assemblyBytes))
        {
            Assembly asm = alc.LoadFromStream(ms);
            Type providersType = asm.GetType("M6App.RaviaStyleProviders")!;
            _ = providersType.GetProperty("Glass")!.GetValue(null);

            MethodInfo tryReload = providersType.GetMethod("TryReload")!;
            object?[] args = [0u, null, null, null];
            Assert.True((bool)tryReload.Invoke(null, args)!);

            MethodInfo clearCacheCore = providersType.GetMethod("__ClearCacheCore", BindingFlags.Static | BindingFlags.NonPublic)!;
            MethodInfo updateAppCore = providersType.GetMethod("__UpdateApplicationCore", BindingFlags.Static | BindingFlags.NonPublic)!;
            clearCacheCore.Invoke(null, [new[] { providersType }]);
            if (!leavePendingClearCache)
            {
                updateAppCore.Invoke(null, [new[] { providersType }]);
            }
        }

        WeakReference alcRef = new(alc, trackResurrection: true);
        alc.Unload();
        return alcRef;
    }

    [Fact]
    public async Task M23_ConcurrentReloadFlipsDuringUpdateApplicationFilter_NeverThrowOrEmitNull()
    {
        ResetStyleReloadRegistryForTests();
        try
        {
            const string themeCss = "@theme { --spacing-control: 10px; --color-brand: #3b82f6; }\n";
            const string defaultCss = "Button { padding: var(--spacing-control); }\n";
            const string glassCss = "@theme { --spacing-control: 12px; }\nButton { padding: var(--spacing-control); }\n";

            (CSharpCompilation comp, _, ImmutableArray<Diagnostic> genDiags, ImmutableArray<Diagnostic> compDiags) = CompileApp(
                "M23ConcurrentFilterApp",
                "M23App",
                [],
                [
                    ("/app/ravia.theme.css", themeCss),
                    ("/app/Styles/Default.ravia.css", defaultCss),
                    ("/app/Styles/Glass.ravia.css", glassCss),
                ],
                isDebug: true);
            Assert.Empty(genDiags);
            Assert.Empty(compDiags);

            byte[] bytes = EmitBytes(comp);
            var alc = new CollectibleAlc();
            try
            {
                using var ms = new MemoryStream(bytes);
                Assembly asm = alc.LoadFromStream(ms);
                Type providersType = asm.GetType("M23App.RaviaStyleProviders")!;
                Type glassSpacingTokenType = asm.GetType("M23App.RaviaStyleTokens")!
                    .GetNestedType("Glass")!
                    .GetNestedType("Spacing")!;
                MethodInfo tryClearForTest = providersType.GetMethod("__TryReloadForClearCache", BindingFlags.Static | BindingFlags.NonPublic)!;
                MethodInfo clearCacheCore = providersType.GetMethod("__ClearCacheCore", BindingFlags.Static | BindingFlags.NonPublic)!;
                MethodInfo hostUpdateAppCore = typeof(RaviaHotReloadHandler).GetMethod("UpdateApplicationCore", BindingFlags.Static | BindingFlags.NonPublic)!;

                // Register tracked group before concurrent flips.
                clearCacheCore.Invoke(null, [new[] { providersType }]);

                var errors = new ConcurrentQueue<Exception>();
                long mixedDispatches = 0;
                Action<Type[]?> onApplied = batch =>
                {
                    if (batch is null)
                    {
                        errors.Enqueue(new InvalidOperationException("Unexpected null batch dispatched."));
                        return;
                    }

                    bool sawUserComponent = false;
                    for (int i = 0; i < batch.Length; i++)
                    {
                        if (batch[i] is null)
                        {
                            errors.Enqueue(new InvalidOperationException("Null element emitted in filtered UpdateApplication batch."));
                            return;
                        }

                        if (batch[i] == providersType)
                        {
                            errors.Enqueue(new InvalidOperationException("Tracked RaviaStyleProviders leaked past filter."));
                            return;
                        }

                        if (batch[i] == typeof(DummyHotReloadComponent))
                        {
                            sawUserComponent = true;
                        }
                    }

                    if (sawUserComponent)
                    {
                        Interlocked.Increment(ref mixedDispatches);
                    }
                };

                RaviaHotReloadRegistry.HotReloadApplied += onApplied;
                try
                {
                    using var initialReady = new CountdownEvent(2);
                    using var doneCts = new CancellationTokenSource();
                    long filterIterations = 0;
                    Type[] mixedBatch = [providersType, glassSpacingTokenType, typeof(DummyHotReloadComponent)];
                    Type[] styleOnlyBatch = [providersType, glassSpacingTokenType];

                    Task[] filterWorkers = new Task[2];
                    for (int w = 0; w < filterWorkers.Length; w++)
                    {
                        filterWorkers[w] = Task.Run(() =>
                        {
                            bool signaled = false;
                            try
                            {
                                while (!doneCts.IsCancellationRequested)
                                {
                                    hostUpdateAppCore.Invoke(null, [mixedBatch]);
                                    hostUpdateAppCore.Invoke(null, [styleOnlyBatch]);
                                    Interlocked.Increment(ref filterIterations);
                                    if (!signaled)
                                    {
                                        signaled = true;
                                        initialReady.Signal();
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                errors.Enqueue(ex);
                            }
                            finally
                            {
                                if (!signaled)
                                {
                                    initialReady.Signal();
                                }
                            }
                        });
                    }

                    try
                    {
                        Assert.True(initialReady.Wait(TimeSpan.FromSeconds(10)), "Timed out waiting for concurrent filter workers.");
                        Func<uint, ImmutableStyleProvider[]> throwingFactory = _ => throw new InvalidOperationException("Simulated reload flip");

                        for (int i = 0; i < 80; i++)
                        {
                            object?[] failArgs = [0u, null, throwingFactory, null];
                            _ = tryClearForTest.Invoke(null, failArgs);
                            clearCacheCore.Invoke(null, [new[] { glassSpacingTokenType }]);

                            if (i == 0)
                            {
                                long afterFirst = Volatile.Read(ref filterIterations);
                                Assert.True(
                                    SpinWait.SpinUntil(() => Volatile.Read(ref filterIterations) > afterFirst || !errors.IsEmpty, TimeSpan.FromSeconds(5)),
                                    "Timed out waiting for filter workers to overlap reload flips.");
                            }
                        }
                    }
                    finally
                    {
                        doneCts.Cancel();
                        await Task.WhenAll(filterWorkers);
                    }
                }
                finally
                {
                    RaviaHotReloadRegistry.HotReloadApplied -= onApplied;
                }

                Assert.Empty(errors);
                Assert.True(Volatile.Read(ref mixedDispatches) > 0, "Expected user component batches to be preserved throughout concurrent flips.");
            }
            finally
            {
                alc.Unload();
            }
        }
        finally
        {
            ResetStyleReloadRegistryForTests();
        }
    }

    private static void RunDotnetBuild(string csprojPath, bool noRestore = false)
    {
        var psi = new ProcessStartInfo("dotnet", $"build \"{csprojPath}\" -c Debug -nr:false --nologo {(noRestore ? "--no-restore" : string.Empty)}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch dotnet build subprocess.");
        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();

        const int timeoutMs = 120_000;
        const int killExitWaitMs = 10_000;
        const int pipeDrainWaitMs = 5_000;
        if (!proc.WaitForExit(timeoutMs))
        {
            string? killError = null;
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch (Exception ex)
            {
                killError = $"{ex.GetType().Name}: {ex.Message}";
            }

            bool exitedAfterKill = proc.WaitForExit(killExitWaitMs);
            bool drained = Task.WhenAll(stdoutTask, stderrTask).Wait(pipeDrainWaitMs);
            if (!drained)
            {
                try { proc.StandardOutput.Close(); } catch { }
                try { proc.StandardError.Close(); } catch { }
            }

            string partialOut = stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : "<stdout drain timed out>";
            string partialErr = stderrTask.IsCompletedSuccessfully ? stderrTask.Result : "<stderr drain timed out>";
            string killNote = killError is null ? string.Empty : $"\nKill error: {killError}";
            string exitNote = exitedAfterKill ? string.Empty : $"\nProcess did not exit within {killExitWaitMs} ms after Kill.";
            Assert.Fail($"dotnet build timed out after {timeoutMs} ms:{killNote}{exitNote}\n{partialOut}\n{partialErr}");
        }

        if (!Task.WhenAll(stdoutTask, stderrTask).Wait(pipeDrainWaitMs))
        {
            try { proc.StandardOutput.Close(); } catch { }
            try { proc.StandardError.Close(); } catch { }
            Assert.Fail($"dotnet build exited (code {proc.ExitCode}) but stdout/stderr pipes remained open after {pipeDrainWaitMs} ms.");
        }

        string stdout = stdoutTask.Result;
        string stderr = stderrTask.Result;
        Assert.True(proc.ExitCode == 0, $"dotnet build failed (exit {proc.ExitCode}):\n{stdout}\n{stderr}");
    }

    private static List<string> ExtractPatchMethodNames(string source)
    {
        var list = new List<string>();
        const string marker = "private static global::Ravia.StyleOverride Patch_";
        int idx = 0;
        while ((idx = source.IndexOf(marker, idx, StringComparison.Ordinal)) >= 0)
        {
            int nameStart = idx + "private static global::Ravia.StyleOverride ".Length;
            int paren = source.IndexOf('(', nameStart);
            if (paren > nameStart)
            {
                list.Add(source.Substring(nameStart, paren - nameStart));
            }

            idx = paren > 0 ? paren : idx + marker.Length;
        }

        return list;
    }
}
