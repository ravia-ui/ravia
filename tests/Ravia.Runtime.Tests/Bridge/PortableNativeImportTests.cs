using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Ravia.Bridge;
using Xunit;

namespace Ravia.Runtime.Tests.Bridge;

/// <summary>
/// The portable assemblies call no operating system directly. The one exception closes a dropped Android fence in
/// <see cref="ExternalTextureHost"/>: an app can use that type without an Android host that could supply the call.
/// </summary>
public sealed class PortableNativeImportTests
{
    [Fact]
    public void Ravia_ImportsOnlyTheFenceClose() =>
        Assert.Equal(["libc!close"], ReadNativeImports(typeof(ExternalTextureHost).Assembly));

    [Fact]
    public void RaviaBridge_ImportsNothing() =>
        Assert.Equal([], ReadNativeImports(typeof(IHaptics).Assembly));

    /// <summary>Lists every P/Invoke, including those that <c>[LibraryImport]</c> generates, as <c>module!entry point</c>.</summary>
    private static string[] ReadNativeImports(Assembly assembly)
    {
        using FileStream stream = File.OpenRead(assembly.Location);
        using var pe = new PEReader(stream);
        MetadataReader metadata = pe.GetMetadataReader();
        var imports = new List<string>();
        foreach (MethodDefinitionHandle handle in metadata.MethodDefinitions)
        {
            MethodDefinition method = metadata.GetMethodDefinition(handle);
            if ((method.Attributes & MethodAttributes.PinvokeImpl) == 0)
            {
                continue;
            }

            MethodImport import = method.GetImport();
            string module = metadata.GetString(metadata.GetModuleReference(import.Module).Name);
            imports.Add($"{module}!{metadata.GetString(import.Name)}");
        }

        imports.Sort(StringComparer.Ordinal);
        return [.. imports];
    }
}
