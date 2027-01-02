using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Ravia.MapLibre.Native;
using Xunit;

namespace Ravia.MapLibre.Tests;

/// <summary>
/// DX3 W4 boundary proofs for <c>Ravia.MapLibre</c>'s native-interop imports, verifying via compiled PE
/// metadata that <c>libSystem.B.dylib!malloc_zone_pressure_relief</c> is the sole OS import outside
/// <c>maplibre-native-c</c>, stays strictly guarded by <see cref="OperatingSystem.IsMacOS"/> /
/// <see cref="OperatingSystem.IsIOS"/>, and executes with 0 B steady-state GC.
/// </summary>
public sealed class MapLibreOsImportGuardTests
{
    [Fact]
    public void MapLibre_OsImports_OnlyAppleMallocRelief_AndStrictlyPlatformGuarded()
    {
        Assert.Equal("maplibre-native-c", MapLibreNativeLoader.LibraryName);

        // Authoritatively inspect every P/Invoke (including [LibraryImport] and [DllImport]) in compiled PE metadata.
        string[] allImports = ReadNativeImports(typeof(MapLibreNativeLoader).Assembly);
        Assert.NotEmpty(allImports);

        string[] osImports = allImports
            .Where(static entry => !entry.StartsWith("maplibre-native-c!", StringComparison.Ordinal))
            .ToArray();

        string singleOs = Assert.Single(osImports);
        Assert.Equal("libSystem.B.dylib!malloc_zone_pressure_relief", singleOs);

        // Verify the sole call site stays inside ReleaseOsMallocPressure() guarded strictly by IsMacOS() || IsIOS(),
        // excluding bin/ and obj/ directories from the source scan.
        string root = LocateRepoRoot();
        string mapLibreDir = Path.Combine(root, "src", "Ravia.MapLibre");
        string[] csFiles = Directory.GetFiles(mapLibreDir, "*.cs", SearchOption.AllDirectories)
            .Where(static path => !IsBuildOutputPath(path))
            .ToArray();
        Assert.NotEmpty(csFiles);

        var mallocReliefCallSites = new List<string>();
        foreach (string file in csFiles)
        {
            string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].TrimStart();
                if (trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                if (trimmed.Contains("AppleMallocRelief.malloc_zone_pressure_relief", StringComparison.Ordinal))
                {
                    mallocReliefCallSites.Add($"{rel}:{i + 1}");
                }
            }
        }

        string callSite = Assert.Single(mallocReliefCallSites);
        Assert.StartsWith("src/Ravia.MapLibre/Native/MapLibreNativeCallbacks.cs:", callSite, StringComparison.Ordinal);

        string callbacksText = File.ReadAllText(Path.Combine(mapLibreDir, "Native", "MapLibreNativeCallbacks.cs"));
        int methodStart = callbacksText.IndexOf("internal static void ReleaseOsMallocPressure()", StringComparison.Ordinal);
        Assert.True(methodStart >= 0, "Expected ReleaseOsMallocPressure() in MapLibreNativeCallbacks.cs.");
        int methodEnd = callbacksText.IndexOf("\n    }", methodStart, StringComparison.Ordinal);
        Assert.True(methodEnd > methodStart);
        string methodBody = callbacksText.Substring(methodStart, methodEnd - methodStart);
        Assert.Contains("if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())", methodBody, StringComparison.Ordinal);
        Assert.DoesNotContain("IsLinux", methodBody, StringComparison.Ordinal);
        Assert.DoesNotContain("IsWindows", methodBody, StringComparison.Ordinal);
        Assert.DoesNotContain("IsAndroid", methodBody, StringComparison.Ordinal);
        Assert.Contains("AppleMallocRelief.malloc_zone_pressure_relief(0, 0)", methodBody, StringComparison.Ordinal);
    }

    [Fact]
    public void ReleaseOsMallocPressure_ExecutesCleanlyWithZeroGc()
    {
        // Warm up JIT + P/Invoke stub once before asserting 0 B steady-state GC.
        MapLibreNativeCallbacks.ReleaseOsMallocPressure();

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 16; i++)
        {
            MapLibreNativeCallbacks.ReleaseOsMallocPressure();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, delta);
    }

    private static bool IsBuildOutputPath(string fullPath)
    {
        string normalized = fullPath.Replace('\\', '/');
        return normalized.Contains("/bin/", StringComparison.Ordinal) ||
               normalized.Contains("/obj/", StringComparison.Ordinal);
    }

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

    private static string LocateRepoRoot()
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
}
