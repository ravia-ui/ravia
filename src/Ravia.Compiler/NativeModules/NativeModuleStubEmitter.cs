using System.Security.Cryptography;
using System.Text;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.NativeModules;

/// <summary>
/// Orchestrates deterministic Swift 6 and Kotlin stub emission for a <see cref="NativeModuleModel"/>,
/// returning canonical relative paths, normalized UTF-8 contents, and SHA-256 checksums for <c>ravia plugin codegen</c>.
/// </summary>
internal static class NativeModuleStubEmitter
{
    /// <summary>
    /// Emits all Swift 6 and Kotlin stub files for <paramref name="model"/> in deterministic order
    /// with lowercase SHA-256 content hashes.
    /// </summary>
    public static NativeModuleStubBundle EmitAll(NativeModuleModel model)
    {
        var files = new List<NativeModuleStubFile>(5);

        bool emitApple = model.DeclaredTarget != NativeModuleTargetKind.Android;
        bool emitAndroid = model.DeclaredTarget != NativeModuleTargetKind.Apple;

        if (emitApple)
        {
            string swiftBridge = NormalizeLineEndings(SwiftStubEmitter.EmitBridge(model));
            string swiftImpl = NormalizeLineEndings(SwiftStubEmitter.EmitDefaultImpl(model));

            files.Add(CreateStubFile(
                $"apple/Sources/{model.AppleLibrary}/{model.ModuleName}Bridge.generated.swift",
                swiftBridge,
                overwriteExisting: true));

            files.Add(CreateStubFile(
                $"apple/Sources/{model.AppleLibrary}/{model.ModuleName}Impl.swift",
                swiftImpl,
                overwriteExisting: false));
        }

        if (emitAndroid)
        {
            string ktFacade = NormalizeLineEndings(KotlinStubEmitter.EmitFacade(model));
            string ktImpl = NormalizeLineEndings(KotlinStubEmitter.EmitDefaultImpl(model));
            string proguard = NormalizeLineEndings(KotlinStubEmitter.EmitProGuardRules(model));

            string ktDir = GetJvmParentPath(model.AndroidClass);
            string defaultImplPath = string.IsNullOrEmpty(ktDir)
                ? $"android/src/main/kotlin/Default{model.ModuleName}Impl.kt"
                : $"android/src/main/kotlin/{ktDir}/Default{model.ModuleName}Impl.kt";

            files.Add(CreateStubFile(
                $"android/src/main/kotlin/{model.AndroidClass}.generated.kt",
                ktFacade,
                overwriteExisting: true));

            files.Add(CreateStubFile(
                defaultImplPath,
                ktImpl,
                overwriteExisting: false));

            files.Add(CreateStubFile(
                $"android/consumer-rules-{NativeModuleDiscovery.ToSnakeCase(model.ModuleName)}.generated.pro",
                proguard,
                overwriteExisting: true));
        }

        return new NativeModuleStubBundle(model.ModuleName, EquatableArray<NativeModuleStubFile>.FromList(files));
    }

    private static NativeModuleStubFile CreateStubFile(string relativePath, string content, bool overwriteExisting) =>
        new(relativePath, content, ComputeSha256Hex(content), overwriteExisting);

    private static string NormalizeLineEndings(string content) =>
        content.Replace("\r\n", "\n").Replace('\r', '\n');

    private static string GetJvmParentPath(string jvmClass)
    {
        int slash = jvmClass.LastIndexOf('/');
        return slash > 0 ? jvmClass.Substring(0, slash) : string.Empty;
    }

    private static string ComputeSha256Hex(string content)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(content);
        using SHA256 sha = SHA256.Create();
        byte[] hash = sha.ComputeHash(bytes);
        var sb = new StringBuilder(hash.Length * 2);
        const string Hex = "0123456789abcdef";
        for (int i = 0; i < hash.Length; i++)
        {
            sb.Append(Hex[hash[i] >> 4]);
            sb.Append(Hex[hash[i] & 0x0F]);
        }

        return sb.ToString();
    }
}
