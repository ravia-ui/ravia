using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Compiler.Assets;
using Ravia.Compiler.Localization;
using Ravia.Compiler.NativeModules;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Routing;
using Ravia.Compiler.Styling;
using Ravia.LanguageServer.Projection;

namespace Ravia.LanguageServer.Workspace;

/// <summary>
/// Fast, deterministic, zero-MSBuild Roslyn compilation workspace building a <see cref="CSharpCompilation"/>
/// from sibling <c>.cs</c> files, peer <c>.ravia</c> components, BCL assemblies, and discovered <c>bin/</c> references.
/// Used both as the production fallback when <c>MSBuildWorkspace</c> is unavailable and in unit tests.
/// </summary>
internal sealed class DirectCompilationWorkspace : IRoslynWorkspace
{
    private const string SyntheticEmbeddedAttrSource =
        "namespace Microsoft.CodeAnalysis { [global::System.AttributeUsage(global::System.AttributeTargets.All)] internal sealed class EmbeddedAttribute : global::System.Attribute { } }";

    private readonly IReadOnlyList<MetadataReference> _extraReferences;
    private readonly IReadOnlyDictionary<string, string>? _inMemoryCsFiles;
    private readonly IReadOnlyDictionary<string, string>? _inMemoryPeerRaviaFiles;
    private readonly IReadOnlyDictionary<string, string>? _inMemoryLocalizationFiles;
    private readonly LocalizationGlobalOptions? _inMemoryLocalizationOptions;
    private readonly ConcurrentDictionary<string, SyntaxTree> _csTreeCache = new(StringComparer.OrdinalIgnoreCase);
    private Func<IReadOnlyDictionary<string, string>>? _openDocumentTextsProvider;

    public void AttachOpenDocumentProvider(Func<IReadOnlyDictionary<string, string>> provider) =>
        _openDocumentTextsProvider = provider;

    public DirectCompilationWorkspace(
        IReadOnlyList<MetadataReference>? extraReferences = null,
        IReadOnlyDictionary<string, string>? inMemoryCsFiles = null,
        IReadOnlyDictionary<string, string>? inMemoryPeerRaviaFiles = null,
        IReadOnlyDictionary<string, string>? inMemoryLocalizationFiles = null,
        LocalizationGlobalOptions? inMemoryLocalizationOptions = null)
    {
        _extraReferences = extraReferences ?? Array.Empty<MetadataReference>();
        _inMemoryCsFiles = inMemoryCsFiles;
        _inMemoryPeerRaviaFiles = inMemoryPeerRaviaFiles;
        _inMemoryLocalizationFiles = inMemoryLocalizationFiles;
        _inMemoryLocalizationOptions = inMemoryLocalizationOptions;
    }

    public Task<SemanticSnapshot?> GetSemanticSnapshotAsync(
        OpenDocument document,
        int probeRaviaOffset = -1,
        string? probeExpression = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        ProjectedDocument projected = probeRaviaOffset >= 0 && probeExpression is not null
            ? VirtualCSharpProjector.Project(document.Parsed, document.Text, probeRaviaOffset, probeExpression)
            : document.Projected;

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        SyntaxTree projectedTree = CSharpSyntaxTree.ParseText(
            projected.ProjectedCode,
            parseOpts,
            path: document.FilePath + ".ide.g.cs",
            cancellationToken: ct);

        var trees = new List<SyntaxTree> { projectedTree };
        var peerMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var peerDocs = new List<RazorDocumentModel> { document.Parsed };
        var includedPeerPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { document.FilePath };
        DiscoveredProjectInfo? projectInfo = null;
        IReadOnlyDictionary<string, string>? liveOpenTexts = _openDocumentTextsProvider?.Invoke();

        if (_inMemoryCsFiles is not null)
        {
            foreach (KeyValuePair<string, string> kvp in _inMemoryCsFiles)
            {
                trees.Add(CSharpSyntaxTree.ParseText(kvp.Value, parseOpts, path: kvp.Key, cancellationToken: ct));
            }
        }
        else
        {
            projectInfo = ProjectDiscovery.DiscoverForFile(document.FilePath);
            foreach (KeyValuePair<string, string> peer in projectInfo.PeerRaviaFilesByComponent)
            {
                peerMap[peer.Key] = peer.Value;
            }

            foreach (string csPath in projectInfo.SiblingCSharpFiles)
            {
                if (TryGetDiskSyntaxTree(csPath, parseOpts, out SyntaxTree? tree) && tree is not null)
                {
                    trees.Add(tree);
                }
            }

            // Include lightweight compiled stubs for closed peer .ravia files so <PeerComp> resolves cleanly.
            foreach (KeyValuePair<string, string> peer in projectInfo.PeerRaviaFilesByComponent)
            {
                if (string.Equals(peer.Value, document.FilePath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (liveOpenTexts is not null && liveOpenTexts.TryGetValue(peer.Value, out string? openPeerText))
                {
                    RazorDocumentModel rawPeer = RazorParser.Parse(peer.Value, openPeerText, projectInfo.RootNamespace, projectInfo.ProjectDirectory);
                    RazorDocumentModel peerParsed = ProjectDiscovery.MergeImportsForDocument(rawPeer, projectInfo, liveOpenTexts);
                    peerDocs.Add(peerParsed);
                    includedPeerPaths.Add(peer.Value);
                    ProjectedDocument peerProjected = VirtualCSharpProjector.Project(peerParsed, openPeerText);
                    trees.Add(CSharpSyntaxTree.ParseText(peerProjected.ProjectedCode, parseOpts, path: peer.Value + ".ide.g.cs", cancellationToken: ct));
                }
                else if (File.Exists(peer.Value))
                {
                    string peerText = File.ReadAllText(peer.Value);
                    RazorDocumentModel rawPeer = RazorParser.Parse(peer.Value, peerText, projectInfo.RootNamespace, projectInfo.ProjectDirectory);
                    RazorDocumentModel peerParsed = ProjectDiscovery.MergeImportsForDocument(rawPeer, projectInfo, liveOpenTexts);
                    peerDocs.Add(peerParsed);
                    includedPeerPaths.Add(peer.Value);
                    ProjectedDocument peerProjected = VirtualCSharpProjector.Project(peerParsed, peerText);
                    trees.Add(CSharpSyntaxTree.ParseText(peerProjected.ProjectedCode, parseOpts, path: peer.Value + ".ide.g.cs", cancellationToken: ct));
                }
            }
        }

        if (_inMemoryPeerRaviaFiles is not null)
        {
            foreach (KeyValuePair<string, string> kvp in _inMemoryPeerRaviaFiles)
            {
                if (RazorParser.IsImportsFilePath(kvp.Key))
                {
                    continue;
                }

                string stem = Path.GetFileNameWithoutExtension(kvp.Key);
                peerMap[stem] = kvp.Key;
                if (string.Equals(kvp.Key, document.FilePath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string peerText = liveOpenTexts is not null && liveOpenTexts.TryGetValue(kvp.Key, out string? openText)
                    ? openText
                    : kvp.Value;
                RazorDocumentModel peerParsed = RazorParser.Parse(kvp.Key, peerText, document.Parsed.Namespace, Path.GetDirectoryName(kvp.Key));
                peerDocs.Add(peerParsed);
                includedPeerPaths.Add(kvp.Key);
                ProjectedDocument peerProjected = VirtualCSharpProjector.Project(peerParsed, peerText);
                trees.Add(CSharpSyntaxTree.ParseText(peerProjected.ProjectedCode, parseOpts, path: kvp.Key + ".ide.g.cs", cancellationToken: ct));
            }
        }

        // Also include any open peer .ravia tabs from the same project not yet on disk (e.g. unsaved live edits).
        if (liveOpenTexts is not null)
        {
            foreach (KeyValuePair<string, string> kvp in liveOpenTexts)
            {
                if (includedPeerPaths.Contains(kvp.Key) || RazorParser.IsImportsFilePath(kvp.Key))
                {
                    continue;
                }

                string peerProjDir = ProjectDiscovery.ResolveProjectDirectory(kvp.Key);
                if (!string.Equals(peerProjDir, document.ProjectDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string stem = Path.GetFileNameWithoutExtension(kvp.Key);
                peerMap[stem] = kvp.Key;
                RazorDocumentModel peerParsed = RazorParser.Parse(kvp.Key, kvp.Value, document.RootNamespace ?? document.Parsed.Namespace, document.ProjectDirectory);
                if (projectInfo is not null)
                {
                    peerParsed = ProjectDiscovery.MergeImportsForDocument(peerParsed, projectInfo, liveOpenTexts);
                }

                peerDocs.Add(peerParsed);
                includedPeerPaths.Add(kvp.Key);
                ProjectedDocument peerProjected = VirtualCSharpProjector.Project(peerParsed, kvp.Value);
                trees.Add(CSharpSyntaxTree.ParseText(peerProjected.ProjectedCode, parseOpts, path: kvp.Key + ".ide.g.cs", cancellationToken: ct));
            }
        }

        LocalizationIdeData l10nData = _inMemoryLocalizationFiles is not null
            ? LocalizationProjectHelper.BuildFromInMemory(
                _inMemoryLocalizationFiles,
                _inMemoryLocalizationOptions ?? new LocalizationGlobalOptions(document.Parsed.Namespace, null, null, null))
            : (projectInfo?.LocalizationData ?? LocalizationIdeData.Empty);

        for (int i = 0; i < l10nData.EmittedSources.Count; i++)
        {
            (string hintName, string sourceCode) = l10nData.EmittedSources[i];
            trees.Add(CSharpSyntaxTree.ParseText(sourceCode, parseOpts, path: hintName, cancellationToken: ct));
        }

        // Inject synthetic [Embedded] routing & native-module attributes without duplicating EmbeddedAttribute.
        trees.Add(CSharpSyntaxTree.ParseText(SyntheticEmbeddedAttrSource, parseOpts, path: "Microsoft.CodeAnalysis.EmbeddedAttribute.g.cs", cancellationToken: ct));
        trees.Add(CSharpSyntaxTree.ParseText(RaviaRoutingAttributesSource.Text, parseOpts, path: RaviaRoutingAttributesSource.HintName, cancellationToken: ct));
        trees.Add(CSharpSyntaxTree.ParseText(NativeModuleAttributesSource.Text, parseOpts, path: NativeModuleAttributesSource.HintName, cancellationToken: ct));

        List<MetadataReference> refs = BuildReferences(document.FilePath, projectInfo);
        CSharpCompilation compilation = CSharpCompilation.Create(
            "RaviaIdeVirtual_" + document.Parsed.ComponentName,
            trees,
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        // Synthesize in-memory RaviaGeneratedRoutes.g.cs when any peer document declares @page and Ravia.Navigation is referenced.
        if (compilation.GetTypeByMetadataName("Ravia.Navigation.RouteRegistry") is not null)
        {
            var pageInputs = new List<PageComponentInput>();
            for (int i = 0; i < peerDocs.Count; i++)
            {
                if (!peerDocs[i].Pages.IsEmpty)
                {
                    pageInputs.Add(PageComponentInput.FromDocument(peerDocs[i]));
                }
            }

            if (pageInputs.Count > 0)
            {
                string? effectiveRoutesRootNs = projectInfo?.ProjectFilePath is not null && !string.IsNullOrWhiteSpace(projectInfo.RootNamespace)
                    ? projectInfo.RootNamespace
                    : document.Parsed.Namespace;
                RouteCompilationModel routeModel = RouteDiscovery.Discover(
                    compilation,
                    EquatableArray<PageComponentInput>.FromList(pageInputs),
                    explicitRoutesNamespace: null,
                    rootNamespace: effectiveRoutesRootNs,
                    ct);
                string? routeSource = RaviaRouteEmitter.Emit(routeModel);
                if (routeSource is not null)
                {
                    compilation = compilation.AddSyntaxTrees(
                        CSharpSyntaxTree.ParseText(routeSource, parseOpts, path: RaviaRouteEmitter.HintName, cancellationToken: ct));
                }
            }
        }

        ComponentMetadataTable metadata = ComponentMetadataTable.Build(compilation, peerDocs, ct, l10nData.GeneratedCatalogFqns);
        AssetPackageTable assetPackages = AssetPackageTable.Build(
            compilation,
            projectInfo?.PackageId,
            projectInfo?.LocalAssets ?? EquatableArray<string>.Empty,
            ct);
        CustomThemeModel customTheme = projectInfo?.CustomTheme ?? ProjectDiscovery.GetCustomThemeForFile(document.FilePath);

        HashSet<string>? resolvedCustomConstraints = CollectResolvedCustomConstraints(document.Parsed, compilation);
        if (!metadata.IsEmpty || resolvedCustomConstraints is { Count: > 0 })
        {
            // Re-project with resolved component metadata & verified custom route constraints.
            ProjectedDocument enriched = probeRaviaOffset >= 0 && probeExpression is not null
                ? VirtualCSharpProjector.Project(document.Parsed, document.Text, probeRaviaOffset, probeExpression, metadata, resolvedCustomConstraints)
                : VirtualCSharpProjector.Project(document.Parsed, document.Text, components: metadata, resolvedCustomConstraints: resolvedCustomConstraints);
            if (!string.Equals(enriched.ProjectedCode, projected.ProjectedCode, StringComparison.Ordinal))
            {
                SyntaxTree enrichedTree = CSharpSyntaxTree.ParseText(
                    enriched.ProjectedCode,
                    parseOpts,
                    path: document.FilePath + ".ide.g.cs",
                    cancellationToken: ct);
                compilation = compilation.ReplaceSyntaxTree(projectedTree, enrichedTree);
                projectedTree = enrichedTree;
                projected = enriched;
            }
        }

        SemanticModel model = compilation.GetSemanticModel(projectedTree);
        return Task.FromResult<SemanticSnapshot?>(new SemanticSnapshot
        {
            SemanticModel = model,
            ProjectedTree = projectedTree,
            Projected = projected,
            PeerRaviaFilesByComponent = peerMap,
            EffectiveNamespace = document.Parsed.Namespace,
            ComponentMetadata = metadata,
            AssetPackages = assetPackages,
            CustomTheme = customTheme,
            LocalizationKeyLocations = l10nData.KeyLocations.Count > 0 ? l10nData.KeyLocations : null,
            PeerParsedDocuments = peerDocs,
        });
    }

    public void InvalidateFile(string filePath)
    {
        _ = ((IDictionary<string, SyntaxTree>)_csTreeCache).Remove(Path.GetFullPath(filePath));
    }

    public void Dispose() => _csTreeCache.Clear();

    private bool TryGetDiskSyntaxTree(string path, CSharpParseOptions parseOpts, out SyntaxTree? tree)
    {
        string full = Path.GetFullPath(path);
        if (_csTreeCache.TryGetValue(full, out tree))
        {
            return true;
        }

        try
        {
            string text = File.ReadAllText(full);
            tree = CSharpSyntaxTree.ParseText(text, parseOpts, path: full);
            _csTreeCache[full] = tree;
            return true;
        }
        catch
        {
            tree = null;
            return false;
        }
    }

    private List<MetadataReference> BuildReferences(string documentPath, DiscoveredProjectInfo? projectInfo)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var refs = new List<MetadataReference>(32);

        void AddPath(string? assemblyPath)
        {
            if (string.IsNullOrWhiteSpace(assemblyPath) || !File.Exists(assemblyPath) || !seen.Add(assemblyPath!))
            {
                return;
            }

            try
            {
                refs.Add(XmlDocumentationResolver.CreateReferenceWithXml(assemblyPath!));
            }
            catch
            {
                // Ignore native or unreadable binaries.
            }
        }

        // Core BCL assemblies from active runtime TPA list.
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (string dll in tpa.Split(Path.PathSeparator))
            {
                string fileName = Path.GetFileName(dll);
                if (fileName.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
                    fileName.Equals("netstandard.dll", StringComparison.OrdinalIgnoreCase) ||
                    fileName.Equals("mscorlib.dll", StringComparison.OrdinalIgnoreCase) ||
                    fileName.StartsWith("Ravia", StringComparison.OrdinalIgnoreCase))
                {
                    AddPath(dll);
                }
            }
        }

        // Pick up built project binaries (e.g., Ravia.dll, Ravia.Bridge.dll) and NuGet packages from obj/project.assets.json.
        string? projectDir = projectInfo?.ProjectDirectory
            ?? Path.GetDirectoryName(ProjectDiscovery.FindOwningCsproj(Path.GetDirectoryName(documentPath)) ?? documentPath);
        if (projectDir is not null)
        {
            string debugBin = Path.Combine(projectDir, "bin", "Debug", "net11.0");
            if (Directory.Exists(debugBin))
            {
                foreach (string dll in Directory.EnumerateFiles(debugBin, "*.dll"))
                {
                    AddPath(dll);
                }
            }

            List<string> nugetDlls = XmlDocumentationResolver.DiscoverNuGetCompileAssemblies(
                projectDir,
                projectInfo?.PreferredTargetFramework);
            for (int i = 0; i < nugetDlls.Count; i++)
            {
                AddPath(nugetDlls[i]);
            }
        }

        for (int i = 0; i < _extraReferences.Count; i++)
        {
            refs.Add(_extraReferences[i]);
        }

        return refs;
    }

    internal static HashSet<string>? CollectResolvedCustomConstraints(RazorDocumentModel doc, Compilation compilation)
    {
        if (doc.Pages.IsEmpty)
        {
            return null;
        }

        HashSet<string>? resolved = null;
        PageComponentInput input = PageComponentInput.FromDocument(doc);
        string fullTypeName = string.IsNullOrEmpty(doc.Namespace)
            ? doc.ComponentName
            : doc.Namespace + "." + doc.ComponentName;
        INamedTypeSymbol? compSym = compilation.GetTypeByMetadataName(fullTypeName);

        for (int p = 0; p < doc.Pages.Length; p++)
        {
            if (!RouteTemplateParser.TryParse(doc.Pages[p].RawTemplate, out ParsedRouteTemplate? tpl, out _) || tpl is null)
            {
                continue;
            }

            for (int s = 0; s < tpl.Segments.Length; s++)
            {
                RouteTemplateSegment seg = tpl.Segments[s];
                if (!seg.IsParam || string.IsNullOrEmpty(seg.Constraint))
                {
                    continue;
                }

                if (RouteTemplateParser.TryGetBuiltInConstraint(seg.Constraint!, out _))
                {
                    continue;
                }

                if (RouteDiscovery.ResolveTypeSymbol(seg.Constraint!, input, compSym, compilation) is not null)
                {
                    resolved ??= new HashSet<string>(StringComparer.Ordinal);
                    resolved.Add(seg.Constraint!);
                }
            }
        }

        return resolved;
    }
}
