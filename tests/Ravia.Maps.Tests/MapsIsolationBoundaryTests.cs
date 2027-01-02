using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Ravia.Maps.Tests;

/// <summary>
/// DX3 W4 boundary proofs confirming <c>Ravia.Maps</c> stays strictly independent of
/// <c>Ravia.MapLibre</c>, GPU/host/controls assemblies, and native P/Invokes, and that its module
/// initializer registers zero-GC fast equality for <see cref="MapViewportSnapshot"/>.
/// </summary>
public sealed class MapsIsolationBoundaryTests
{
    [Fact]
    public void RaviaMaps_IsStrictlyIndependentOfMapLibre_AndContainsZeroPInvokes()
    {
        Assembly mapsAssembly = typeof(WebMercatorProjection).Assembly;
        string[] referenced = mapsAssembly.GetReferencedAssemblies()
            .Select(static a => a.Name ?? string.Empty)
            .OrderBy(static n => n, StringComparer.Ordinal)
            .ToArray();

        // Allowlist: Ravia.Maps may only depend on core BCL/runtime assemblies and Ravia/Ravia.Bridge.
        // Any sibling feature (MapLibre, Controls, Video, etc.), GPU/Host, or Maui dependency fails immediately.
        string[] unexpected = referenced
            .Where(static name =>
                !string.Equals(name, "Ravia", StringComparison.Ordinal) &&
                !string.Equals(name, "Ravia.Bridge", StringComparison.Ordinal) &&
                !string.Equals(name, "netstandard", StringComparison.Ordinal) &&
                !string.Equals(name, "mscorlib", StringComparison.Ordinal) &&
                !name.StartsWith("System.", StringComparison.Ordinal) &&
                !string.Equals(name, "System", StringComparison.Ordinal))
            .ToArray();

        Assert.Empty(unexpected);
        Assert.Contains("Ravia", referenced, StringComparer.Ordinal);
        Assert.Empty(ReadNativeImports(mapsAssembly));
    }

    [Fact]
    public void MapsModuleInit_RegistersZeroGcFastEquality_ForMapViewportSnapshot()
    {
        var snapA = new MapViewportSnapshot(50.0647, 19.9450, 12.0, 800f, 600f, 2f, 256, 1);
        var snapSame = new MapViewportSnapshot(50.0647, 19.9450, 12.0, 800f, 600f, 2f, 256, 1);
        var snapDiff = new MapViewportSnapshot(50.0647, 19.9450, 13.0, 800f, 600f, 2f, 256, 1);
        MapViewportSnapshot? nullableA = snapA;
        MapViewportSnapshot? nullableSame = snapSame;
        MapViewportSnapshot? nullableNull = null;

        Assert.False(RaviaParameterComparer.For(snapA).HasChanged(snapSame, out MapViewportSnapshot assigned1));
        Assert.True(RaviaParameterComparer.For(snapA).HasChanged(snapDiff, out MapViewportSnapshot assigned2));
        Assert.Equal(snapSame, assigned1);
        Assert.Equal(snapDiff, assigned2);
        Assert.False(RaviaParameterComparer.For(nullableA).HasChanged(nullableSame, out MapViewportSnapshot? assignedN1));
        Assert.True(RaviaParameterComparer.For(nullableA).HasChanged(nullableNull, out MapViewportSnapshot? assignedN2));
        Assert.False(RaviaParameterComparer.For(nullableNull).HasChanged(null, out MapViewportSnapshot? assignedN3));
        Assert.Equal(nullableSame, assignedN1);
        Assert.Null(assignedN2);
        Assert.Null(assignedN3);

        // Warmup past JIT tier-0.
        bool sink = false;
        for (int i = 0; i < 16; i++)
        {
            sink ^= RaviaParameterComparer.For(snapA).HasChanged(snapSame, out MapViewportSnapshot warmA);
            sink ^= RaviaParameterComparer.For(nullableA).HasChanged(nullableSame, out MapViewportSnapshot? warmN);
            _ = (warmA, warmN);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            sink ^= RaviaParameterComparer.For(snapA).HasChanged(snapSame, out MapViewportSnapshot out1);
            sink ^= RaviaParameterComparer.For(snapA).HasChanged(snapDiff, out MapViewportSnapshot out2);
            sink ^= RaviaParameterComparer.For(nullableA).HasChanged(nullableSame, out MapViewportSnapshot? outN1);
            sink ^= RaviaParameterComparer.For(nullableA).HasChanged(nullableNull, out MapViewportSnapshot? outN2);
            _ = (out1, out2, outN1, outN2);
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, delta);
        Assert.False(sink);
    }

    /// <summary>Lists every P/Invoke (including <c>[LibraryImport]</c>) in compiled PE metadata.</summary>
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
