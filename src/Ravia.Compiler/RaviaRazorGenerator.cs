using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Compiler.Diagnostics;
using Ravia.Compiler.Emission;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Previews;

namespace Ravia.Compiler;

/// <summary>
/// Roslyn <see cref="IIncrementalGenerator"/> compiling portable Ravia <c>.razor</c> files and
/// Tailwind utility classes into zero-GC, Hot-Reload-safe, NativeAOT-compatible C# components.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class RaviaRazorGenerator : IIncrementalGenerator
{
    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValueProvider<ProjectOptionsModel> projectOptions = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) =>
            {
                provider.GlobalOptions.TryGetValue("build_property.RootNamespace", out string? rootNs);
                provider.GlobalOptions.TryGetValue("build_property.ProjectDir", out string? projectDir);
                provider.GlobalOptions.TryGetValue("build_property._RaviaAssetManifest", out string? assetManifest);
                return new ProjectOptionsModel(rootNs, projectDir, ParseAssetManifest(assetManifest));
            });

        IncrementalValuesProvider<RazorSourceFile> razorFiles = context.AdditionalTextsProvider
            .Where(static text => IsRaviaMarkupFile(text.Path))
            .Select(static (text, ct) => new RazorSourceFile(
                text.Path,
                text.GetText(ct)?.ToString() ?? string.Empty));

        IncrementalValueProvider<EquatableArray<PartialMethodSignature>> partialMethods = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (node, _) =>
                    node is MethodDeclarationSyntax m &&
                    m.ParameterList.Parameters.Count <= 1 &&
                    m.Parent is ClassDeclarationSyntax cls &&
                    cls.Modifiers.Any(SyntaxKind.PartialKeyword),
                transform: static (ctx, _) => EventHandlerSignatureTable.TryExtract((MethodDeclarationSyntax)ctx.Node))
            .Where(static sig => sig.HasValue)
            .Select(static (sig, _) => sig!.Value)
            .Collect()
            .Select(static (arr, _) => EventHandlerSignatureTable.Normalize(arr));

        IncrementalValuesProvider<RazorDocumentModel> parsedRazorFiles = razorFiles
            .Combine(projectOptions)
            .Select(static (pair, _) => RazorParser.Parse(
                pair.Left.Path,
                pair.Left.Content,
                pair.Right.RootNamespace,
                pair.Right.ProjectDir));

        IncrementalValueProvider<ComponentMetadataTable> componentMetadata = context.CompilationProvider
            .Combine(parsedRazorFiles.Collect())
            .Select(static (pair, ct) => ComponentMetadataTable.Build(pair.Left, pair.Right, ct));

        IncrementalValuesProvider<GeneratedRazorResult> generated = parsedRazorFiles
            .Combine(projectOptions.Combine(partialMethods.Combine(componentMetadata)))
            .Select(static (pair, _) =>
            {
                RazorDocumentModel parsed = pair.Left;
                ProjectOptionsModel opts = pair.Right.Left;
                EquatableArray<PartialMethodSignature> methods = pair.Right.Right.Left;
                ComponentMetadataTable metadata = pair.Right.Right.Right;
                return RazorCodeEmitter.Emit(parsed, opts.Assets, methods, metadata);
            });

        context.RegisterSourceOutput(generated, static (spc, result) =>
        {
            for (int i = 0; i < result.Diagnostics.Length; i++)
            {
                RazorDiagnosticInfo info = result.Diagnostics[i];
                DiagnosticDescriptor descriptor = RaviaDiagnostics.Resolve(info.Id);
                Location location = info.Span.ToLocation(result.FilePath);
                Diagnostic diag = info.Arg1 is null
                    ? Diagnostic.Create(descriptor, location, info.Arg0)
                    : Diagnostic.Create(descriptor, location, info.Arg0, info.Arg1);
                spc.ReportDiagnostic(diag);
            }

            if (result.SourceText is not null)
            {
                spc.AddSource(result.HintName, result.SourceText);
            }
        });

        IncrementalValuesProvider<CSharpPreviewCandidate> csharpPreviewCandidates = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                fullyQualifiedMetadataName: RaviaPreviewDiscovery.PreviewAttributeMetadataName,
                predicate: static (node, _) => node is ClassDeclarationSyntax or MethodDeclarationSyntax,
                transform: static (ctx, _) => RaviaPreviewDiscovery.ExtractCSharpCandidate(ctx))
            .Where(static candidate => candidate.HasValue)
            .Select(static (candidate, _) => candidate!.Value);

        IncrementalValueProvider<PreviewDiscoveryResult> previewDiscovery = context.CompilationProvider
            .Combine(csharpPreviewCandidates.Collect().Combine(parsedRazorFiles.Collect()))
            .Select(static (pair, ct) => RaviaPreviewDiscovery.Resolve(
                pair.Left,
                pair.Right.Left,
                pair.Right.Right,
                ct));

        context.RegisterSourceOutput(previewDiscovery, static (spc, discovery) =>
        {
            for (int i = 0; i < discovery.Diagnostics.Length; i++)
            {
                PreviewDiagnosticModel info = discovery.Diagnostics[i];
                Location loc = string.IsNullOrEmpty(info.FilePath)
                    ? Location.None
                    : info.Span.ToLocation(info.FilePath);
                spc.ReportDiagnostic(Diagnostic.Create(
                    RaviaDiagnostics.InvalidRaviaPreview,
                    loc,
                    info.TargetDisplay,
                    info.Message));
            }

            string? previewSource = RaviaPreviewEmitter.Emit(discovery.Previews);
            if (previewSource is not null)
            {
                spc.AddSource(RaviaPreviewEmitter.HintName, previewSource);
            }
        });
    }

    internal static bool IsRaviaMarkupFile(string path) =>
        path.EndsWith(".ravia", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase);

    private static EquatableArray<string> ParseAssetManifest(string? manifest)
    {
        if (string.IsNullOrWhiteSpace(manifest))
        {
            return EquatableArray<string>.Empty;
        }

        string[] parts = manifest!.Split(';');
        var list = new List<string>(parts.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < parts.Length; i++)
        {
            string normalized = RazorCodeEmitter.NormalizeAssetPath(parts[i].Trim());
            if (normalized.Length > 0 && seen.Add(normalized))
            {
                list.Add(normalized);
            }
        }

        list.Sort(StringComparer.Ordinal);
        return EquatableArray<string>.FromList(list);
    }

    private readonly struct ProjectOptionsModel : IEquatable<ProjectOptionsModel>
    {
        public readonly string? RootNamespace;
        public readonly string? ProjectDir;
        public readonly EquatableArray<string> Assets;

        public ProjectOptionsModel(string? rootNamespace, string? projectDir, EquatableArray<string> assets)
        {
            RootNamespace = rootNamespace;
            ProjectDir = projectDir;
            Assets = assets;
        }

        public bool Equals(ProjectOptionsModel other) =>
            string.Equals(RootNamespace, other.RootNamespace, StringComparison.Ordinal) &&
            string.Equals(ProjectDir, other.ProjectDir, StringComparison.Ordinal) &&
            Assets.Equals(other.Assets);

        public override bool Equals(object? obj) => obj is ProjectOptionsModel other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = RootNamespace is null ? 0 : StringComparer.Ordinal.GetHashCode(RootNamespace);
                h = (h * 397) ^ (ProjectDir is null ? 0 : StringComparer.Ordinal.GetHashCode(ProjectDir));
                h = (h * 397) ^ Assets.GetHashCode();
                return h;
            }
        }
    }

    private readonly struct RazorSourceFile : IEquatable<RazorSourceFile>
    {
        public readonly string Path;
        public readonly string Content;

        public RazorSourceFile(string path, string content)
        {
            Path = path;
            Content = content;
        }

        public bool Equals(RazorSourceFile other) =>
            string.Equals(Path, other.Path, StringComparison.Ordinal) &&
            string.Equals(Content, other.Content, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is RazorSourceFile other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return (StringComparer.Ordinal.GetHashCode(Path) * 397) ^ StringComparer.Ordinal.GetHashCode(Content);
            }
        }
    }
}
