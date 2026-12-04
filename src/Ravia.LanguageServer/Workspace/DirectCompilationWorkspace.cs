using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Compiler.Parsing;
using Ravia.LanguageServer.Projection;

namespace Ravia.LanguageServer.Workspace;

/// <summary>
/// Fast, deterministic, zero-MSBuild Roslyn compilation workspace building a <see cref="CSharpCompilation"/>
/// from sibling <c>.cs</c> files, peer <c>.ravia</c> components, BCL assemblies, and discovered <c>bin/</c> references.
/// Used both as the production fallback when <c>MSBuildWorkspace</c> is unavailable and in unit tests.
/// </summary>
internal sealed class DirectCompilationWorkspace : IRoslynWorkspace
{
    private readonly IReadOnlyList<MetadataReference> _extraReferences;
    private readonly IReadOnlyDictionary<string, string>? _inMemoryCsFiles;
    private readonly IReadOnlyDictionary<string, string>? _inMemoryPeerRaviaFiles;
    private readonly ConcurrentDictionary<string, SyntaxTree> _csTreeCache = new(StringComparer.OrdinalIgnoreCase);

    public DirectCompilationWorkspace(
        IReadOnlyList<MetadataReference>? extraReferences = null,
        IReadOnlyDictionary<string, string>? inMemoryCsFiles = null,
        IReadOnlyDictionary<string, string>? inMemoryPeerRaviaFiles = null)
    {
        _extraReferences = extraReferences ?? Array.Empty<MetadataReference>();
        _inMemoryCsFiles = inMemoryCsFiles;
        _inMemoryPeerRaviaFiles = inMemoryPeerRaviaFiles;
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

        if (_inMemoryCsFiles is not null)
        {
            foreach (KeyValuePair<string, string> kvp in _inMemoryCsFiles)
            {
                trees.Add(CSharpSyntaxTree.ParseText(kvp.Value, parseOpts, path: kvp.Key, cancellationToken: ct));
            }
        }
        else
        {
            DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(document.FilePath);
            foreach (KeyValuePair<string, string> peer in info.PeerRaviaFilesByComponent)
            {
                peerMap[peer.Key] = peer.Value;
            }

            foreach (string csPath in info.SiblingCSharpFiles)
            {
                if (TryGetDiskSyntaxTree(csPath, parseOpts, out SyntaxTree? tree) && tree is not null)
                {
                    trees.Add(tree);
                }
            }

            // Include lightweight compiled stubs for closed peer .ravia files so <PeerComp> resolves cleanly.
            foreach (KeyValuePair<string, string> peer in info.PeerRaviaFilesByComponent)
            {
                if (string.Equals(peer.Value, document.FilePath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (File.Exists(peer.Value))
                {
                    string peerText = File.ReadAllText(peer.Value);
                    RazorDocumentModel peerParsed = RazorParser.Parse(peer.Value, peerText, info.RootNamespace, info.ProjectDirectory);
                    peerDocs.Add(peerParsed);
                    ProjectedDocument peerProjected = VirtualCSharpProjector.Project(peerParsed, peerText);
                    trees.Add(CSharpSyntaxTree.ParseText(peerProjected.ProjectedCode, parseOpts, path: peer.Value + ".ide.g.cs", cancellationToken: ct));
                }
            }
        }

        if (_inMemoryPeerRaviaFiles is not null)
        {
            foreach (KeyValuePair<string, string> kvp in _inMemoryPeerRaviaFiles)
            {
                string stem = Path.GetFileNameWithoutExtension(kvp.Key);
                peerMap[stem] = kvp.Key;
                if (string.Equals(kvp.Key, document.FilePath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                RazorDocumentModel peerParsed = RazorParser.Parse(kvp.Key, kvp.Value, document.Parsed.Namespace, Path.GetDirectoryName(kvp.Key));
                peerDocs.Add(peerParsed);
                ProjectedDocument peerProjected = VirtualCSharpProjector.Project(peerParsed, kvp.Value);
                trees.Add(CSharpSyntaxTree.ParseText(peerProjected.ProjectedCode, parseOpts, path: kvp.Key + ".ide.g.cs", cancellationToken: ct));
            }
        }

        List<MetadataReference> refs = BuildReferences(document.FilePath);
        CSharpCompilation compilation = CSharpCompilation.Create(
            "RaviaIdeVirtual_" + document.Parsed.ComponentName,
            trees,
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        ComponentMetadataTable metadata = ComponentMetadataTable.Build(compilation, peerDocs, ct);
        if (!metadata.IsEmpty)
        {
            // Re-project with resolved component metadata so untyped named fragment slots and implicit typed ChildContent project accurately.
            ProjectedDocument enriched = probeRaviaOffset >= 0 && probeExpression is not null
                ? VirtualCSharpProjector.Project(document.Parsed, document.Text, probeRaviaOffset, probeExpression, metadata)
                : VirtualCSharpProjector.Project(document.Parsed, document.Text, components: metadata);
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

    private List<MetadataReference> BuildReferences(string documentPath)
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
                refs.Add(MetadataReference.CreateFromFile(assemblyPath!));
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

        // Pick up built project binaries (e.g., Ravia.dll, Ravia.Bridge.dll) from nearby bin/Debug/net11.0.
        string? projectDir = Path.GetDirectoryName(ProjectDiscovery.FindOwningCsproj(Path.GetDirectoryName(documentPath)) ?? documentPath);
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
        }

        for (int i = 0; i < _extraReferences.Count; i++)
        {
            refs.Add(_extraReferences[i]);
        }

        return refs;
    }
}
