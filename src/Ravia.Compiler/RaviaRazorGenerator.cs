using System;
using Microsoft.CodeAnalysis;
using Ravia.Compiler.Diagnostics;
using Ravia.Compiler.Emission;
using Ravia.Compiler.Parsing;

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
                return new ProjectOptionsModel(rootNs, projectDir);
            });

        IncrementalValuesProvider<RazorSourceFile> razorFiles = context.AdditionalTextsProvider
            .Where(static text => text.Path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
            .Select(static (text, ct) => new RazorSourceFile(
                text.Path,
                text.GetText(ct)?.ToString() ?? string.Empty));

        IncrementalValuesProvider<GeneratedRazorResult> generated = razorFiles
            .Combine(projectOptions)
            .Select(static (pair, _) =>
            {
                RazorSourceFile file = pair.Left;
                ProjectOptionsModel opts = pair.Right;
                RazorDocumentModel parsed = RazorParser.Parse(file.Path, file.Content, opts.RootNamespace, opts.ProjectDir);
                return RazorCodeEmitter.Emit(parsed);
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
    }

    private readonly struct ProjectOptionsModel : IEquatable<ProjectOptionsModel>
    {
        public readonly string? RootNamespace;
        public readonly string? ProjectDir;

        public ProjectOptionsModel(string? rootNamespace, string? projectDir)
        {
            RootNamespace = rootNamespace;
            ProjectDir = projectDir;
        }

        public bool Equals(ProjectOptionsModel other) =>
            string.Equals(RootNamespace, other.RootNamespace, StringComparison.Ordinal) &&
            string.Equals(ProjectDir, other.ProjectDir, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is ProjectOptionsModel other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = RootNamespace is null ? 0 : StringComparer.Ordinal.GetHashCode(RootNamespace);
                h = (h * 397) ^ (ProjectDir is null ? 0 : StringComparer.Ordinal.GetHashCode(ProjectDir));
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
