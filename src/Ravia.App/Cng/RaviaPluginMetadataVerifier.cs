using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

#if RAVIA_CLI_EMBEDDED_CATALOG
namespace Ravia.Cli.Cng;
#else
namespace Ravia.App.Cng;
#endif

/// <summary>Result of validating an <c>IRaviaPlugin</c> entry point against compiled assembly metadata.</summary>
/// <param name="IsValid">True when the type satisfies the public constructible <c>Ravia.IRaviaPlugin</c> contract.</param>
/// <param name="ErrorMessage">Actionable <c>RAVPLG006</c> error message when invalid.</param>
/// <param name="ResolvedAssemblyName">Simple name of the assembly where the type was located, if found.</param>
/// <param name="UnresolvedDependencyAssembly">
/// Non-null when conformance could not be proven because a base class or interface belongs to an
/// assembly that was not loaded into the verifier (e.g., omitted from <c>--feed</c>).
/// </param>
#if RAVIA_CLI_EMBEDDED_CATALOG
internal sealed record RaviaPluginMetadataCheckResult(
#else
public sealed record RaviaPluginMetadataCheckResult(
#endif
    bool IsValid,
    string? ErrorMessage = null,
    string? ResolvedAssemblyName = null,
    string? UnresolvedDependencyAssembly = null);

/// <summary>
/// Pure-BCL <see cref="System.Reflection.Metadata"/> inspector verifying <c>IRaviaPlugin</c> entry
/// points across compiled reference assemblies or <c>.nupkg</c> DLLs without loading assemblies into
/// the host process or locking files on disk (<c>RAVPLG006</c>).
/// </summary>
#if RAVIA_CLI_EMBEDDED_CATALOG
internal sealed class RaviaPluginMetadataIndex : IDisposable
#else
public sealed class RaviaPluginMetadataIndex : IDisposable
#endif
{
    private const string RaviaAssemblyName = "Ravia";
    private const string RaviaNamespace = "Ravia";
    private const string RaviaPluginInterfaceName = "IRaviaPlugin";
    private const int MaxInheritanceDepth = 32;

    private readonly List<LoadedAssembly> _assemblies = new();
    private readonly Dictionary<string, List<LoadedAssembly>> _bySimpleName = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Loads an assembly from a file path by buffering its bytes into memory (zero file lock).</summary>
    public void TryAddAssemblyFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            TryAddAssemblyBytes(bytes, path);
        }
        catch (IOException)
        {
            // Skip unreadable non-managed or transient files cleanly.
        }
        catch (UnauthorizedAccessException)
        {
            // Skip inaccessible files cleanly.
        }
    }

    /// <summary>Loads an assembly from raw PE bytes (for example extracted from a <c>.nupkg</c> archive).</summary>
    /// <param name="bytes">Raw assembly PE bytes.</param>
    /// <param name="sourceLabel">Diagnostic source label for the assembly.</param>
    /// <param name="isAuxiliary">
    /// When <c>true</c>, this assembly participates in base-type and interface resolution but is skipped
    /// for top-level entry-point discovery when <see cref="VerifyEntryPoint"/> is invoked with
    /// <c>requireInPrimary: true</c> (preventing multi-TFM or cross-package bleed).
    /// </param>
    public void TryAddAssemblyBytes(byte[] bytes, string sourceLabel, bool isAuxiliary = false)
    {
        if (bytes is null || bytes.Length < 64)
        {
            return;
        }

        MemoryStream? stream = null;
        PEReader? peReader = null;
        try
        {
            stream = new MemoryStream(bytes, writable: false);
            peReader = new PEReader(stream, PEStreamOptions.PrefetchMetadata);
            if (!peReader.HasMetadata)
            {
                peReader.Dispose();
                stream.Dispose();
                return;
            }

            MetadataReader reader = peReader.GetMetadataReader();
            if (!reader.IsAssembly)
            {
                peReader.Dispose();
                stream.Dispose();
                return;
            }

            string simpleName = reader.GetString(reader.GetAssemblyDefinition().Name);
            if (string.IsNullOrWhiteSpace(simpleName))
            {
                peReader.Dispose();
                stream.Dispose();
                return;
            }

            var loaded = new LoadedAssembly(simpleName, sourceLabel, isAuxiliary, stream, peReader, reader);
            _assemblies.Add(loaded);
            if (!_bySimpleName.TryGetValue(simpleName, out List<LoadedAssembly>? bucket))
            {
                bucket = new List<LoadedAssembly>(1);
                _bySimpleName[simpleName] = bucket;
            }

            bucket.Add(loaded);
        }
        catch (BadImageFormatException)
        {
            peReader?.Dispose();
            stream?.Dispose();
        }
        catch (InvalidOperationException)
        {
            peReader?.Dispose();
            stream?.Dispose();
        }
    }

    /// <summary>
    /// Verifies that <paramref name="fullTypeName"/> exists in the loaded metadata (preferring
    /// <paramref name="expectedPackageOrAssembly"/>), is a public non-nested, non-abstract, non-generic
    /// reference class with a public parameterless constructor, and implements <c>Ravia.IRaviaPlugin</c>.
    /// </summary>
    /// <param name="expectedPackageOrAssembly">Expected package or assembly simple name.</param>
    /// <param name="fullTypeName">Fully-qualified plugin class name (optional leading <c>global::</c> is normalized).</param>
    /// <param name="requireInPrimary">
    /// When <c>true</c>, top-level type discovery only inspects non-auxiliary assemblies so other TFMs or
    /// sibling feed packages cannot mask a missing entry point.
    /// </param>
    public RaviaPluginMetadataCheckResult VerifyEntryPoint(
        string expectedPackageOrAssembly,
        string fullTypeName,
        bool requireInPrimary = false)
    {
        if (string.IsNullOrWhiteSpace(fullTypeName))
        {
            return new RaviaPluginMetadataCheckResult(
                false,
                $"Invalid plugin entryPoint for '{expectedPackageOrAssembly}': entryPoint cannot be empty. Expected a public non-abstract class with a public parameterless constructor implementing Ravia.IRaviaPlugin.");
        }

        string normalizedTypeName = fullTypeName.Trim();
        if (normalizedTypeName.StartsWith("global::", StringComparison.Ordinal))
        {
            normalizedTypeName = normalizedTypeName["global::".Length..];
        }

        int lastDot = normalizedTypeName.LastIndexOf('.');
        string expectedNamespace = lastDot > 0 ? normalizedTypeName[..lastDot] : string.Empty;
        string expectedName = lastDot > 0 ? normalizedTypeName[(lastDot + 1)..] : normalizedTypeName;

        try
        {
            if (!TryLocateType(expectedPackageOrAssembly, expectedNamespace, expectedName, requireInPrimary, out LoadedAssembly? owner, out TypeDefinition typeDef) ||
                owner is null)
            {
                return new RaviaPluginMetadataCheckResult(
                    false,
                    $"Plugin entryPoint type '{normalizedTypeName}' was not found in referenced assembly '{expectedPackageOrAssembly}'" +
                    (requireInPrimary ? "." : " (or referenced dependencies).") +
                    $" Ensure the adapter package is restored and exports a public class '{normalizedTypeName}' implementing Ravia.IRaviaPlugin.");
            }

            string asmName = owner.SimpleName;
            MetadataReader reader = owner.Reader;

            if (typeDef.IsNested)
            {
                return new RaviaPluginMetadataCheckResult(
                    false,
                    $"Plugin entryPoint '{normalizedTypeName}' in assembly '{asmName}' is a nested type. Plugin entry points must be top-level public classes implementing Ravia.IRaviaPlugin with a public parameterless constructor.",
                    asmName);
            }

            TypeAttributes visibility = typeDef.Attributes & TypeAttributes.VisibilityMask;
            if (visibility != TypeAttributes.Public)
            {
                return new RaviaPluginMetadataCheckResult(
                    false,
                    $"Plugin entryPoint '{normalizedTypeName}' in assembly '{asmName}' is not public. Declare a top-level public class implementing Ravia.IRaviaPlugin with a public parameterless constructor.",
                    asmName);
            }

            if ((typeDef.Attributes & TypeAttributes.Interface) != 0 ||
                (typeDef.Attributes & TypeAttributes.Abstract) != 0 ||
                IsValueTypeOrEnum(reader, typeDef))
            {
                return new RaviaPluginMetadataCheckResult(
                    false,
                    $"Plugin entryPoint '{normalizedTypeName}' in assembly '{asmName}' must be a concrete (non-abstract, non-interface, non-value-type) class implementing Ravia.IRaviaPlugin.",
                    asmName);
            }

            if (typeDef.GetGenericParameters().Count > 0)
            {
                return new RaviaPluginMetadataCheckResult(
                    false,
                    $"Plugin entryPoint '{normalizedTypeName}' in assembly '{asmName}' must not be an open generic type.",
                    asmName);
            }

            if (!HasPublicParameterlessConstructor(reader, typeDef))
            {
                return new RaviaPluginMetadataCheckResult(
                    false,
                    $"Plugin entryPoint '{normalizedTypeName}' in assembly '{asmName}' does not expose a public parameterless constructor.",
                    asmName);
            }

            string? unresolvedDependency = null;
            if (!ImplementsIRaviaPlugin(owner, typeDef, depth: 0, ref unresolvedDependency))
            {
                if (!string.IsNullOrWhiteSpace(unresolvedDependency))
                {
                    return new RaviaPluginMetadataCheckResult(
                        false,
                        $"Plugin entryPoint '{normalizedTypeName}' in assembly '{asmName}' inherits or implements type(s) from unresolved assembly '{unresolvedDependency}', so Ravia.IRaviaPlugin conformance could not be verified. Pass --feed <dir> containing '{unresolvedDependency}' or ensure the package is referenced.",
                        asmName,
                        unresolvedDependency);
                }

                return new RaviaPluginMetadataCheckResult(
                    false,
                    $"Plugin entryPoint '{normalizedTypeName}' in assembly '{asmName}' does not implement Ravia.IRaviaPlugin.",
                    asmName);
            }

            return new RaviaPluginMetadataCheckResult(true, null, asmName);
        }
        catch (BadImageFormatException ex)
        {
            return new RaviaPluginMetadataCheckResult(
                false,
                $"Plugin entryPoint '{normalizedTypeName}' could not be verified because assembly metadata is malformed: {ex.Message}");
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        for (int i = 0; i < _assemblies.Count; i++)
        {
            _assemblies[i].Dispose();
        }

        _assemblies.Clear();
        _bySimpleName.Clear();
    }

    private static bool IsValueTypeOrEnum(MetadataReader reader, TypeDefinition typeDef)
    {
        if (typeDef.BaseType.IsNil)
        {
            return false;
        }

        if (typeDef.BaseType.Kind == HandleKind.TypeReference)
        {
            TypeReference tr = reader.GetTypeReference((TypeReferenceHandle)typeDef.BaseType);
            string ns = reader.GetString(tr.Namespace);
            string name = reader.GetString(tr.Name);
            return string.Equals(ns, "System", StringComparison.Ordinal) &&
                   (string.Equals(name, "ValueType", StringComparison.Ordinal) ||
                    string.Equals(name, "Enum", StringComparison.Ordinal));
        }

        if (typeDef.BaseType.Kind == HandleKind.TypeDefinition)
        {
            TypeDefinition td = reader.GetTypeDefinition((TypeDefinitionHandle)typeDef.BaseType);
            string ns = reader.GetString(td.Namespace);
            string name = reader.GetString(td.Name);
            return string.Equals(ns, "System", StringComparison.Ordinal) &&
                   (string.Equals(name, "ValueType", StringComparison.Ordinal) ||
                    string.Equals(name, "Enum", StringComparison.Ordinal));
        }

        return false;
    }

    private bool TryLocateType(
        string expectedPackageOrAssembly,
        string expectedNamespace,
        string expectedName,
        bool requirePrimary,
        out LoadedAssembly? owner,
        out TypeDefinition typeDef)
    {
        if (!string.IsNullOrWhiteSpace(expectedPackageOrAssembly) &&
            _bySimpleName.TryGetValue(expectedPackageOrAssembly, out List<LoadedAssembly>? preferred))
        {
            for (int i = 0; i < preferred.Count; i++)
            {
                if (requirePrimary && preferred[i].IsAuxiliary)
                {
                    continue;
                }

                if (TryFindTypeInAssembly(preferred[i], expectedNamespace, expectedName, out typeDef))
                {
                    owner = preferred[i];
                    return true;
                }
            }
        }

        for (int i = 0; i < _assemblies.Count; i++)
        {
            if (requirePrimary && _assemblies[i].IsAuxiliary)
            {
                continue;
            }

            if (TryFindTypeInAssembly(_assemblies[i], expectedNamespace, expectedName, out typeDef))
            {
                owner = _assemblies[i];
                return true;
            }
        }

        owner = null;
        typeDef = default;
        return false;
    }

    private static bool TryFindTypeInAssembly(
        LoadedAssembly assembly,
        string expectedNamespace,
        string expectedName,
        out TypeDefinition matched)
    {
        MetadataReader reader = assembly.Reader;
        foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
        {
            TypeDefinition td = reader.GetTypeDefinition(handle);
            string name = reader.GetString(td.Name);
            if (!string.Equals(name, expectedName, StringComparison.Ordinal))
            {
                continue;
            }

            if (td.IsNested)
            {
                // Match nested full name only if parent matches; caller will then reject nested explicitly.
                string nestedFull = BuildFullTypeName(reader, td);
                string targetFull = string.IsNullOrEmpty(expectedNamespace)
                    ? expectedName
                    : expectedNamespace + "." + expectedName;
                if (string.Equals(nestedFull, targetFull, StringComparison.Ordinal))
                {
                    matched = td;
                    return true;
                }

                continue;
            }

            string ns = reader.GetString(td.Namespace);
            if (string.Equals(ns, expectedNamespace, StringComparison.Ordinal))
            {
                matched = td;
                return true;
            }
        }

        matched = default;
        return false;
    }

    private static string BuildFullTypeName(MetadataReader reader, TypeDefinition td)
    {
        if (td.IsNested)
        {
            TypeDefinitionHandle declaring = td.GetDeclaringType();
            if (!declaring.IsNil)
            {
                string parent = BuildFullTypeName(reader, reader.GetTypeDefinition(declaring));
                return parent + "." + reader.GetString(td.Name);
            }
        }

        string ns = reader.GetString(td.Namespace);
        string name = reader.GetString(td.Name);
        return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
    }

    private static bool HasPublicParameterlessConstructor(MetadataReader reader, TypeDefinition typeDef)
    {
        foreach (MethodDefinitionHandle mh in typeDef.GetMethods())
        {
            MethodDefinition md = reader.GetMethodDefinition(mh);
            if ((md.Attributes & MethodAttributes.MemberAccessMask) != MethodAttributes.Public)
            {
                continue;
            }

            if ((md.Attributes & MethodAttributes.Static) != 0)
            {
                continue;
            }

            string methodName = reader.GetString(md.Name);
            if (!string.Equals(methodName, ".ctor", StringComparison.Ordinal))
            {
                continue;
            }

            BlobReader sig = reader.GetBlobReader(md.Signature);
            SignatureHeader header = sig.ReadSignatureHeader();
            if (header.Kind != SignatureKind.Method || !header.IsInstance || header.IsGeneric)
            {
                continue;
            }

            int paramCount = sig.ReadCompressedInteger();
            if (paramCount == 0)
            {
                return true;
            }
        }

        return false;
    }

    private bool ImplementsIRaviaPlugin(
        LoadedAssembly owner,
        TypeDefinition typeDef,
        int depth,
        ref string? unresolvedDependency)
    {
        if (depth >= MaxInheritanceDepth)
        {
            return false;
        }

        MetadataReader reader = owner.Reader;

        // 1. Check direct interface implementations (and transitive interface inheritance).
        foreach (InterfaceImplementationHandle ih in typeDef.GetInterfaceImplementations())
        {
            InterfaceImplementation impl = reader.GetInterfaceImplementation(ih);
            if (IsOrExtendsIRaviaPlugin(owner, impl.Interface, depth + 1, ref unresolvedDependency))
            {
                return true;
            }
        }

        // 2. Walk base type (same-assembly TypeDefinition or cross-assembly TypeReference).
        EntityHandle baseHandle = typeDef.BaseType;
        if (baseHandle.IsNil)
        {
            return false;
        }

        if (TryResolveEntityHandle(owner, baseHandle, out LoadedAssembly? baseOwner, out TypeDefinition baseDef, ref unresolvedDependency) &&
            baseOwner is not null)
        {
            return ImplementsIRaviaPlugin(baseOwner, baseDef, depth + 1, ref unresolvedDependency);
        }

        return false;
    }

    private bool IsOrExtendsIRaviaPlugin(
        LoadedAssembly owner,
        EntityHandle ifaceHandle,
        int depth,
        ref string? unresolvedDependency)
    {
        if (depth >= MaxInheritanceDepth || ifaceHandle.IsNil)
        {
            return false;
        }

        MetadataReader reader = owner.Reader;
        if (ifaceHandle.Kind == HandleKind.TypeReference)
        {
            TypeReference tr = reader.GetTypeReference((TypeReferenceHandle)ifaceHandle);
            if (IsRaviaPluginInterfaceReference(reader, tr))
            {
                return true;
            }
        }
        else if (ifaceHandle.Kind == HandleKind.TypeDefinition)
        {
            TypeDefinition td = reader.GetTypeDefinition((TypeDefinitionHandle)ifaceHandle);
            if (string.Equals(owner.SimpleName, RaviaAssemblyName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(reader.GetString(td.Namespace), RaviaNamespace, StringComparison.Ordinal) &&
                string.Equals(reader.GetString(td.Name), RaviaPluginInterfaceName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        if (TryResolveEntityHandle(owner, ifaceHandle, out LoadedAssembly? ifaceOwner, out TypeDefinition ifaceDef, ref unresolvedDependency) &&
            ifaceOwner is not null)
        {
            foreach (InterfaceImplementationHandle subIh in ifaceDef.GetInterfaceImplementations())
            {
                InterfaceImplementation subImpl = ifaceOwner.Reader.GetInterfaceImplementation(subIh);
                if (IsOrExtendsIRaviaPlugin(ifaceOwner, subImpl.Interface, depth + 1, ref unresolvedDependency))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsRaviaPluginInterfaceReference(MetadataReader reader, TypeReference tr)
    {
        if (!string.Equals(reader.GetString(tr.Namespace), RaviaNamespace, StringComparison.Ordinal) ||
            !string.Equals(reader.GetString(tr.Name), RaviaPluginInterfaceName, StringComparison.Ordinal))
        {
            return false;
        }

        if (tr.ResolutionScope.Kind == HandleKind.AssemblyReference)
        {
            AssemblyReference asmRef = reader.GetAssemblyReference((AssemblyReferenceHandle)tr.ResolutionScope);
            return string.Equals(reader.GetString(asmRef.Name), RaviaAssemblyName, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private bool TryResolveEntityHandle(
        LoadedAssembly owner,
        EntityHandle handle,
        out LoadedAssembly? targetOwner,
        out TypeDefinition targetDef,
        ref string? unresolvedDependency)
    {
        MetadataReader reader = owner.Reader;
        if (handle.Kind == HandleKind.TypeDefinition)
        {
            targetOwner = owner;
            targetDef = reader.GetTypeDefinition((TypeDefinitionHandle)handle);
            return true;
        }

        if (handle.Kind == HandleKind.TypeSpecification)
        {
            TypeSpecification spec = reader.GetTypeSpecification((TypeSpecificationHandle)handle);
            BlobReader blob = reader.GetBlobReader(spec.Signature);
            if (blob.RemainingBytes > 0 && blob.ReadSignatureTypeCode() == SignatureTypeCode.GenericTypeInstance)
            {
                if (blob.RemainingBytes > 0)
                {
                    SignatureTypeCode kindCode = blob.ReadSignatureTypeCode();
                    if (kindCode == SignatureTypeCode.TypeHandle || (byte)kindCode is 0x12 or 0x11)
                    {
                        EntityHandle genericDefHandle = blob.ReadTypeHandle();
                        if (genericDefHandle.Kind is HandleKind.TypeDefinition or HandleKind.TypeReference)
                        {
                            return TryResolveEntityHandle(owner, genericDefHandle, out targetOwner, out targetDef, ref unresolvedDependency);
                        }
                    }
                }
            }

            targetOwner = null;
            targetDef = default;
            return false;
        }

        if (handle.Kind == HandleKind.TypeReference)
        {
            TypeReference tr = reader.GetTypeReference((TypeReferenceHandle)handle);
            string ns = reader.GetString(tr.Namespace);
            string name = reader.GetString(tr.Name);
            string? targetAsmName = null;
            if (tr.ResolutionScope.Kind == HandleKind.AssemblyReference)
            {
                AssemblyReference asmRef = reader.GetAssemblyReference((AssemblyReferenceHandle)tr.ResolutionScope);
                targetAsmName = reader.GetString(asmRef.Name);
            }

            if (string.Equals(ns, "System", StringComparison.Ordinal) &&
                (string.Equals(name, "Object", StringComparison.Ordinal) ||
                 string.Equals(name, "ValueType", StringComparison.Ordinal) ||
                 string.Equals(name, "Enum", StringComparison.Ordinal) ||
                 string.Equals(name, "IDisposable", StringComparison.Ordinal) ||
                 string.Equals(name, "IAsyncDisposable", StringComparison.Ordinal)))
            {
                targetOwner = null;
                targetDef = default;
                return false;
            }

            if (TryLocateType(targetAsmName ?? string.Empty, ns, name, requirePrimary: false, out targetOwner, out targetDef))
            {
                return true;
            }

            // Record non-framework external base/interface assemblies that were not loaded into the index.
            // Known BCL, platform SDK, and non-plugin Ravia framework assemblies cannot supply Ravia.IRaviaPlugin
            // (Ravia.IRaviaPlugin itself is already matched before TryResolveEntityHandle runs), so leaving them
            // unresolved must never downgrade a plainly invalid entryPoint into an informational note.
            if (!IsKnownNonPluginFrameworkAssembly(targetAsmName))
            {
                unresolvedDependency ??= string.IsNullOrWhiteSpace(targetAsmName)
                    ? (string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}")
                    : targetAsmName;
            }

            return false;
        }

        targetOwner = null;
        targetDef = default;
        return false;
    }

    private static bool IsKnownNonPluginFrameworkAssembly(string? assemblyName)
    {
        if (string.IsNullOrWhiteSpace(assemblyName))
        {
            return false;
        }

        return string.Equals(assemblyName, "System", StringComparison.OrdinalIgnoreCase) ||
               assemblyName.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(assemblyName, "netstandard", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(assemblyName, "mscorlib", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(assemblyName, "Microsoft.iOS", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(assemblyName, "Microsoft.MacCatalyst", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(assemblyName, "Microsoft.macOS", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(assemblyName, "Microsoft.Android", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(assemblyName, "Mono.Android", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(assemblyName, "Java.Interop", StringComparison.OrdinalIgnoreCase) ||
               assemblyName.StartsWith("Xamarin.", StringComparison.OrdinalIgnoreCase) ||
               assemblyName.StartsWith("Microsoft.Maui", StringComparison.OrdinalIgnoreCase) ||
               assemblyName.StartsWith("Microsoft.Extensions.", StringComparison.OrdinalIgnoreCase) ||
               assemblyName.StartsWith("Microsoft.WinUI", StringComparison.OrdinalIgnoreCase) ||
               assemblyName.StartsWith("Microsoft.Windows.", StringComparison.OrdinalIgnoreCase) ||
               assemblyName.StartsWith("WinRT.", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(assemblyName, RaviaAssemblyName, StringComparison.OrdinalIgnoreCase) ||
               assemblyName.StartsWith("Ravia.", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class LoadedAssembly(
        string simpleName,
        string sourceLabel,
        bool isAuxiliary,
        MemoryStream stream,
        PEReader peReader,
        MetadataReader reader) : IDisposable
    {
        public string SimpleName { get; } = simpleName;

        public string SourceLabel { get; } = sourceLabel;

        public bool IsAuxiliary { get; } = isAuxiliary;

        public MetadataReader Reader { get; } = reader;

        public void Dispose()
        {
            peReader.Dispose();
            stream.Dispose();
        }
    }
}
