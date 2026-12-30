using System.Reflection;
using System.Security.Cryptography;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Tests.Fixtures;
using Xunit;

namespace Ravia.Integration.Tests;

/// <summary>
/// Contract verification for <see cref="BuiltFixtures"/> (Step 1.6): declared fixtures resolve strictly by exact
/// build key, configuration attribute, and SHA-256 digest, rejecting missing, stale, or wrong-configuration artifacts
/// and keeping <c>M2a</c> strictly distinct from <c>M2a2</c>.
/// </summary>
public sealed class BuiltFixturesContractTests
{
    [Fact]
    public void BuiltFixtures_EnforcesExactKeyDigestAndConfiguration_AndDistinguishesM2aFromM2a2()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ravia-dx2-w4-c-bf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            string m2aDir = Path.Combine(tempRoot, "fixtures", "m2a");
            string m2a2Dir = Path.Combine(tempRoot, "fixtures", "m2a2");
            Directory.CreateDirectory(m2aDir);
            Directory.CreateDirectory(m2a2Dir);

            string m2aDll = Path.Combine(m2aDir, "Ravia.Samples.M2a.dll");
            string m2aSidecar = Path.Combine(m2aDir, "Ravia.Samples.M2a.deps.json");
            string m2a2Dll = Path.Combine(m2a2Dir, "Ravia.Samples.M2a2.dll");
            EmitTaggedAssembly(m2aDll, "Ravia.Samples.M2a", "Debug");
            File.WriteAllText(m2aSidecar, "{ \"fixture\": \"M2a\" }");
            EmitTaggedAssembly(m2a2Dll, "Ravia.Samples.M2a2", "Release");

            string m2aHash = Sha256Hex(m2aDll);
            string m2aSidecarHash = Sha256Hex(m2aSidecar);
            string m2a2Hash = Sha256Hex(m2a2Dll);

            const string m2aKey = "M2a";
            const string m2a2Key = "M2a2";
            string manifestPath = Path.Combine(tempRoot, BuiltFixtures.ManifestName);

            // 1. Missing manifest fails closed.
            InvalidOperationException missingManifest = Assert.Throws<InvalidOperationException>(
                () => BuiltFixtures.Get(m2aKey, tempRoot));
            Assert.Contains("does not exist", missingManifest.Message, StringComparison.Ordinal);

            // 2. Exact key + SHA-256 + configuration resolves both M2a and M2a2 distinctly.
            File.WriteAllLines(
                manifestPath,
                [
                    $"{m2aKey}|Debug|fixtures/m2a/Ravia.Samples.M2a.dll|{m2aHash}",
                    $"{m2aKey}/file|Debug|fixtures/m2a/Ravia.Samples.M2a.deps.json|{m2aSidecarHash}",
                    $"{m2a2Key}|Release|fixtures/m2a2/Ravia.Samples.M2a2.dll|{m2a2Hash}",
                ]);

            BuiltFixture resolvedM2a = BuiltFixtures.Get(m2aKey, tempRoot);
            BuiltFixture resolvedM2a2 = BuiltFixtures.Get(m2a2Key, tempRoot);
            Assert.Equal(m2aKey, resolvedM2a.Name);
            Assert.Equal("Debug", resolvedM2a.Configuration);
            Assert.Equal(Path.GetFullPath(m2aDll), resolvedM2a.AssemblyPath);
            Assert.Equal(m2a2Key, resolvedM2a2.Name);
            Assert.Equal("Release", resolvedM2a2.Configuration);
            Assert.Equal(Path.GetFullPath(m2a2Dll), resolvedM2a2.AssemblyPath);
            Assert.NotEqual(resolvedM2a.AssemblyPath, resolvedM2a2.AssemblyPath);

            // 3. M2a and M2a2 are never interchangeable when only one is declared.
            File.WriteAllLines(
                manifestPath,
                [
                    $"{m2aKey}|Debug|fixtures/m2a/Ravia.Samples.M2a.dll|{m2aHash}",
                    $"{m2aKey}/file|Debug|fixtures/m2a/Ravia.Samples.M2a.deps.json|{m2aSidecarHash}",
                ]);
            InvalidOperationException missingM2a2 = Assert.Throws<InvalidOperationException>(
                () => BuiltFixtures.Get(m2a2Key, tempRoot));
            Assert.Contains("is not declared", missingM2a2.Message, StringComparison.Ordinal);

            // 4. Wrong configuration: Debug artifact cannot satisfy a Release declaration (even with matching SHA-256).
            File.WriteAllLines(
                manifestPath,
                [
                    $"{m2aKey}|Release|fixtures/m2a/Ravia.Samples.M2a.dll|{m2aHash}",
                ]);
            InvalidOperationException wrongConfig = Assert.Throws<InvalidOperationException>(
                () => BuiltFixtures.Get(m2aKey, tempRoot));
            Assert.Contains("wrong configuration", wrongConfig.Message, StringComparison.Ordinal);

            // 5. Digest mismatch on sidecar file invalidates consumer immediately.
            File.WriteAllLines(
                manifestPath,
                [
                    $"{m2aKey}|Debug|fixtures/m2a/Ravia.Samples.M2a.dll|{m2aHash}",
                    $"{m2aKey}/file|Debug|fixtures/m2a/Ravia.Samples.M2a.deps.json|{m2aSidecarHash}",
                ]);
            File.WriteAllText(m2aSidecar, "{ \"fixture\": \"M2a-edited\" }");
            InvalidOperationException staleSidecar = Assert.Throws<InvalidOperationException>(
                () => BuiltFixtures.Get(m2aKey, tempRoot));
            Assert.Contains("is stale", staleSidecar.Message, StringComparison.Ordinal);

            // 6. Missing assembly file fails closed.
            File.Delete(m2aDll);
            InvalidOperationException missingFile = Assert.Throws<InvalidOperationException>(
                () => BuiltFixtures.Get(m2aKey, tempRoot));
            Assert.Contains("is missing", missingFile.Message, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static void EmitTaggedAssembly(string outputPath, string assemblyName, string configuration)
    {
        string source = $"[assembly: System.Reflection.AssemblyConfiguration(\"{configuration}\")]\npublic static class FixtureMarker {{ }}";
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source);
        MetadataReference coreRef = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        MetadataReference runtimeRef = MetadataReference.CreateFromFile(typeof(AssemblyConfigurationAttribute).Assembly.Location);
        var compilation = CSharpCompilation.Create(
            assemblyName,
            [tree],
            [coreRef, runtimeRef],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var result = compilation.Emit(outputPath);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
    }

    private static string Sha256Hex(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
