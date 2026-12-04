using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Ravia.Analyzers;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class NullableOutDiscardAnalyzerTests
{
    [Fact]
    public async Task Flags_AllOutDiscards_IncludingTypedNullableDiscard_OnMaybeNullReferenceParameters()
    {
        const string source = """
            #nullable enable
            using System;
            using System.Collections.Concurrent;
            using System.Collections.Generic;
            using System.Diagnostics.CodeAnalysis;

            namespace JetBrains.Annotations
            {
                [AttributeUsage(AttributeTargets.Parameter)]
                internal sealed class CanBeNullAttribute : Attribute { }
            }

            public static class Sample
            {
                public static void BadCases(
                    ConcurrentDictionary<long, string> concurrent,
                    Dictionary<string, object> dict,
                    WeakReference<string> weak)
                {
                    _ = concurrent.TryRemove(1L, out _);
                    _ = concurrent.TryRemove(2L, out string? _);
                    _ = dict.TryGetValue("k", out var _);
                    _ = weak.TryGetTarget(out string _);
                    _ = TryCustomMaybeNull(out _);
                    _ = TryJetBrainsCanBeNull(out _);
                }

                private static bool TryCustomMaybeNull([MaybeNull] out string value)
                {
                    value = null;
                    return false;
                }

                private static bool TryJetBrainsCanBeNull([JetBrains.Annotations.CanBeNull] out string value)
                {
                    value = null!;
                    return false;
                }
            }
            """;

        ImmutableArray<Diagnostic> diags = await RunAnalyzerAsync(source);
        Assert.Equal(6, diags.Length);
        Assert.All(diags, static d => Assert.Equal(NullableOutDiscardAnalyzer.DiagnosticId, d.Id));
        Assert.Contains(diags, static d => d.GetMessage().Contains("out string? value", StringComparison.Ordinal));
        Assert.Contains(diags, static d => d.GetMessage().Contains("out object? value", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Allows_KeyOnlyRemove_NamedLocals_ValueTypes_AlreadyNullableParams_AndDisabledContext()
    {
        const string source = """
            #nullable enable
            using System;
            using System.Collections.Concurrent;
            using System.Collections.Generic;

            public static class CleanSample
            {
                public static void CompliantCases(
                    ConcurrentDictionary<long, string> concurrent,
                    ConcurrentDictionary<long, string?> nullableValues,
                    Dictionary<string, int> valueTypes,
                    WeakReference<string> weak)
                {
                    _ = ((IDictionary<long, string>)concurrent).Remove(1L);
                    _ = nullableValues.TryRemove(1L, out _);
                    _ = valueTypes.TryGetValue("k", out _);
                    bool alive = weak.TryGetTarget(out string? target);
                    _ = target;
                    _ = alive;
                    _ = TryNullableSignature(out _);
                    _ = AlwaysNonNullOut(out _);
                    if (concurrent.TryGetValue(1L, out string? named))
                    {
                        _ = named.Length;
                    }
                }

                private static bool TryNullableSignature(out string? node)
                {
                    node = null;
                    return false;
                }

                private static bool AlwaysNonNullOut(out string text)
                {
                    text = "ok";
                    return true;
                }
            }

            #nullable disable
            public static class LegacyDisabledContext
            {
                public static void DisabledCase(ConcurrentDictionary<long, string> concurrent)
                {
                    _ = concurrent.TryRemove(1L, out _);
                }
            }
            """;

        ImmutableArray<Diagnostic> diags = await RunAnalyzerAsync(source);
        Assert.Empty(diags);

        var analyzer = new NullableOutDiscardAnalyzer();
        analyzer.Initialize(null!);
        Assert.Single(analyzer.SupportedDiagnostics);
    }

    private static async Task<ImmutableArray<Diagnostic>> RunAnalyzerAsync(string source)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source);
        PortableExecutableReference[] refs = AppDomain.CurrentDomain.GetAssemblies()
            .Where(static a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(static a => MetadataReference.CreateFromFile(a.Location))
            .ToArray();

        var compilation = CSharpCompilation.Create(
            "AnalyzerTestAssembly",
            [tree],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        CompilationWithAnalyzers withAnalyzers = compilation.WithAnalyzers([new NullableOutDiscardAnalyzer()]);
        ImmutableArray<Diagnostic> allDiags = await withAnalyzers.GetAnalyzerDiagnosticsAsync();
        return [.. allDiags.Where(static d => d.Id == NullableOutDiscardAnalyzer.DiagnosticId)];
    }
}
