using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

namespace Ravia.Tests.Fixtures;

/// <summary>
/// A project output that this test project declares in its <c>.csproj</c> and MSBuild builds with it, in one named
/// configuration.
/// </summary>
internal sealed record BuiltFixture(string Name, string Configuration, string AssemblyPath)
{
    /// <summary>The folder the assembly was built into.</summary>
    public string Directory => Path.GetDirectoryName(AssemblyPath)!;

    /// <summary>The app host next to the assembly.</summary>
    public string AppHostPath => Path.Combine(
        Directory,
        Path.GetFileNameWithoutExtension(AssemblyPath) + (OperatingSystem.IsWindows() ? ".exe" : string.Empty));
}

/// <summary>
/// Reads <c>ravia-built-fixtures.txt</c>, which <c>BuiltFixtures.targets</c> writes into the test output on each build:
/// the exact target path MSBuild reported for each declared fixture, and the SHA-256 of that file and of the files beside
/// it that the app can load. Nothing is looked up in <c>bin</c> folders, so output left by another configuration or an
/// older build cannot stand in for a fixture. The configuration is read from the assembly, not only from the list.
/// </summary>
internal static class BuiltFixtures
{
    internal const string ManifestName = "ravia-built-fixtures.txt";

    public static BuiltFixture Get(string name) => Get(name, AppContext.BaseDirectory);

    internal static BuiltFixture Get(string name, string baseDirectory)
    {
        string manifest = Path.Combine(baseDirectory, ManifestName);
        if (!File.Exists(manifest))
        {
            Fail($"Built fixture '{name}' is not declared: '{manifest}' does not exist. Build this test project; a fixture is a ProjectReference with OutputItemType=\"RaviaBuiltFixture\".");
        }

        List<string> declared = [];
        BuiltFixture? fixture = null;
        string fileEntry = name + "/file";
        foreach (string line in File.ReadAllLines(manifest))
        {
            string[] fields = line.Split('|');
            if (fields.Length != 4)
            {
                continue;
            }

            bool isAssembly = string.Equals(fields[0], name, StringComparison.Ordinal);
            if (!fields[0].EndsWith("/file", StringComparison.Ordinal))
            {
                declared.Add(fields[0]);
            }

            if (!isAssembly && !string.Equals(fields[0], fileEntry, StringComparison.Ordinal))
            {
                continue;
            }

            string path = Path.GetFullPath(fields[2], baseDirectory);
            CheckFile(name, fields[1], path, fields[3]);
            if (isAssembly)
            {
                string built = ReadConfiguration(path);
                if (!string.Equals(built, fields[1], StringComparison.Ordinal))
                {
                    Fail($"Built fixture '{name}' has the wrong configuration: '{path}' is a {built} build, but {fields[1]} is declared. Build this test project again.");
                }

                fixture = new BuiltFixture(name, fields[1], path);
            }
        }

        if (fixture is not null)
        {
            return fixture;
        }

        Fail($"Built fixture '{name}' is not declared for this build. Declared: {(declared.Count == 0 ? "none" : string.Join(", ", declared))}. Check RaviaIntegrationFixtures and the test project's RaviaBuiltFixture references.");
        return null!;
    }

    private static void CheckFile(string name, string configuration, string path, string expected)
    {
        if (!File.Exists(path))
        {
            Fail($"Built fixture '{name}' ({configuration}) is missing: '{path}'. Output of other configurations is not used. Build this test project again.");
        }

        using FileStream stream = File.OpenRead(path);
        string actual = Convert.ToHexString(SHA256.HashData(stream));
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
        {
            Fail($"Built fixture '{name}' ({configuration}) is stale: '{path}' is not the file this test project was built with (expected SHA-256 {expected}, found {actual}). Build this test project again.");
        }
    }

    /// <summary>The configuration the compiler wrote into the assembly (<see cref="AssemblyConfigurationAttribute"/>).</summary>
    private static string ReadConfiguration(string path)
    {
        using var pe = new PEReader(File.OpenRead(path));
        MetadataReader reader = pe.GetMetadataReader();
        foreach (CustomAttributeHandle handle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            CustomAttribute attribute = reader.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind != HandleKind.MemberReference)
            {
                continue;
            }

            MemberReference constructor = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
            if (constructor.Parent.Kind != HandleKind.TypeReference
                || !reader.StringComparer.Equals(
                    reader.GetTypeReference((TypeReferenceHandle)constructor.Parent).Name,
                    nameof(AssemblyConfigurationAttribute)))
            {
                continue;
            }

            BlobReader value = reader.GetBlobReader(attribute.Value);
            _ = value.ReadUInt16(); // Prolog of an attribute value.
            return value.ReadSerializedString() ?? "unknown";
        }

        return "unknown";
    }

    [DoesNotReturn]
    private static void Fail(string message) => throw new InvalidOperationException(message);
}
