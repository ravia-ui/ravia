using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Ravia.Compiler.NativeModules;

namespace Ravia.Cli;

/// <summary>
/// Compiles C# <c>[RaviaNativeModule]</c> source declarations through <see cref="NativeModuleDiscovery"/>
/// and <see cref="NativeModuleStubEmitter"/> to emit deterministic Swift/Kotlin native stubs.
/// </summary>
internal static class NativeModuleCodegenHelper
{
    internal static (string BridgeSwift, string DefaultImplSwift) EmitSwiftStubsFromSource(
        string fileName,
        string sourceText,
        IEnumerable<MetadataReference> references)
    {
        ImmutableArray<NativeModuleModel> models = NativeModuleDiscovery.DiscoverFromSources(
            [(fileName, sourceText)],
            references);
        if (models.Length != 1)
        {
            throw new InvalidOperationException($"Expected exactly 1 [RaviaNativeModule] declaration in '{fileName}', found {models.Length}.");
        }

        NativeModuleStubBundle bundle = NativeModuleStubEmitter.EmitAll(models[0]);
        string? bridge = null;
        string? impl = null;
        foreach (NativeModuleStubFile file in bundle.Files.AsImmutableArray())
        {
            if (file.RelativePath.EndsWith("Bridge.generated.swift", StringComparison.Ordinal))
            {
                bridge = file.Content;
            }
            else if (file.RelativePath.EndsWith("Impl.swift", StringComparison.Ordinal))
            {
                impl = file.Content;
            }
        }

        if (bridge is null || impl is null)
        {
            throw new InvalidOperationException($"Expected Swift bridge and default implementation stubs for '{models[0].ModuleName}'.");
        }

        return (bridge, impl);
    }
}
