using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.NativeModules;

/// <summary>
/// Semantic discovery and validation (<c>RAV070</c>–<c>RAV076</c>) for <c>[RaviaNativeModule]</c>
/// declarations. Works both inside Roslyn's incremental <c>ForAttributeWithMetadataName</c> pipeline
/// and standalone for deterministic Swift/Kotlin stub generation (<c>Discover</c> / <c>DiscoverFromSources</c>).
/// </summary>
internal static partial class NativeModuleDiscovery
{
    private const int MaxPoolCapacity = 65536;

    private static readonly CSharpParseOptions ParseOptions =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    private static readonly SymbolDisplayFormat GlobalTypeFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    private static readonly SymbolDisplayFormat SignatureTypeFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers |
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier |
            SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    /// <summary>
    /// Extracts a span-free <see cref="NativeModuleModel"/> and anchored diagnostics from a
    /// <c>ForAttributeWithMetadataName</c> callback without retaining any syntax or symbol references.
    /// </summary>
    public static NativeModuleDiscoveryOutcome? ExtractFromAttributeContext(
        GeneratorAttributeSyntaxContext ctx,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (ctx.TargetSymbol is not INamedTypeSymbol typeSymbol || ctx.Attributes.IsDefaultOrEmpty)
        {
            return null;
        }

        return AnalyzeType(typeSymbol, ctx.Attributes[0], ctx.SemanticModel.Compilation, ct);
    }

    /// <summary>
    /// Discovers all <c>[RaviaNativeModule]</c> declarations and diagnostics from an existing <see cref="Compilation"/>.
    /// </summary>
    public static ImmutableArray<NativeModuleDiscoveryOutcome> DiscoverOutcomes(
        Compilation compilation,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        INamedTypeSymbol? moduleAttr = compilation.GetTypeByMetadataName(NativeModuleAttributesSource.ModuleAttributeMetadataName);
        if (moduleAttr is null)
        {
            return ImmutableArray<NativeModuleDiscoveryOutcome>.Empty;
        }

        var results = new List<NativeModuleDiscoveryOutcome>();
        CollectFromNamespace(compilation.Assembly.GlobalNamespace, moduleAttr, compilation, results, ct);
        results.Sort(static (a, b) =>
            string.CompareOrdinal(a.Model?.FullMetadataName ?? string.Empty, b.Model?.FullMetadataName ?? string.Empty));
        return results.ToImmutableArray();
    }

    /// <summary>
    /// Discovers all valid <see cref="NativeModuleModel"/>s in a <see cref="Compilation"/> for Swift/Kotlin stub generation.
    /// </summary>
    public static ImmutableArray<NativeModuleModel> Discover(
        Compilation compilation,
        CancellationToken ct = default)
    {
        ImmutableArray<NativeModuleDiscoveryOutcome> outcomes = DiscoverOutcomes(compilation, ct);
        if (outcomes.IsEmpty)
        {
            return ImmutableArray<NativeModuleModel>.Empty;
        }

        ImmutableArray<NativeModuleModel>.Builder builder = ImmutableArray.CreateBuilder<NativeModuleModel>(outcomes.Length);
        for (int i = 0; i < outcomes.Length; i++)
        {
            NativeModuleModel? model = outcomes[i].Model;
            if (model is not null && model.IsClassValid)
            {
                builder.Add(model);
            }
        }

        return builder.ToImmutable();
    }

    /// <summary>
    /// <c>RS1035</c>-clean standalone discovery helper accepting in-memory source texts and caller-supplied
    /// <see cref="MetadataReference"/>s. Automatically prepends <see cref="NativeModuleAttributesSource"/>
    /// when not already defined in the compilation.
    /// </summary>
    public static ImmutableArray<NativeModuleModel> DiscoverFromSources(
        IEnumerable<(string Path, string SourceText)> sources,
        IEnumerable<MetadataReference> references,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var trees = new List<SyntaxTree>();
        foreach ((string path, string text) in sources)
        {
            ct.ThrowIfCancellationRequested();
            trees.Add(CSharpSyntaxTree.ParseText(text, ParseOptions, path: path, cancellationToken: ct));
        }

        var compilation = CSharpCompilation.Create(
            assemblyName: "RaviaNativeModuleDiscovery",
            syntaxTrees: trees,
            references: references,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

        if (compilation.GetTypeByMetadataName(NativeModuleAttributesSource.ModuleAttributeMetadataName) is null)
        {
            bool needsEmbedded = compilation.GetTypeByMetadataName("Microsoft.CodeAnalysis.EmbeddedAttribute") is null;
            SyntaxTree attrTree = CSharpSyntaxTree.ParseText(
                NativeModuleAttributesSource.BuildSource(needsEmbedded),
                ParseOptions,
                path: NativeModuleAttributesSource.HintName,
                cancellationToken: ct);
            compilation = compilation.AddSyntaxTrees(attrTree);
        }

        return Discover(compilation, ct);
    }

    private static void CollectFromNamespace(
        INamespaceSymbol ns,
        INamedTypeSymbol moduleAttr,
        Compilation compilation,
        List<NativeModuleDiscoveryOutcome> results,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        foreach (INamedTypeSymbol type in ns.GetTypeMembers())
        {
            AttributeData? attr = FindAttribute(type, moduleAttr);
            if (attr is not null)
            {
                results.Add(AnalyzeType(type, attr, compilation, ct));
            }
        }

        foreach (INamespaceSymbol child in ns.GetNamespaceMembers())
        {
            CollectFromNamespace(child, moduleAttr, compilation, results, ct);
        }
    }

    private static NativeModuleDiscoveryOutcome AnalyzeType(
        INamedTypeSymbol typeSymbol,
        AttributeData moduleAttr,
        Compilation compilation,
        CancellationToken ct)
    {
        var diagnostics = new List<NativeModuleDiagnostic>();
        Location typeLoc = GetPrimaryLocation(typeSymbol);
        string nsName = typeSymbol.ContainingNamespace is { IsGlobalNamespace: false }
            ? typeSymbol.ContainingNamespace.ToDisplayString()
            : string.Empty;
        string fullMetadataName = string.IsNullOrEmpty(nsName)
            ? typeSymbol.Name
            : nsName + "." + typeSymbol.Name;

        bool allowUnsafe = compilation.Options is CSharpCompilationOptions csharpOpts && csharpOpts.AllowUnsafe;
        bool hasAndroidJni = compilation.GetTypeByMetadataName("Java.Interop.JniEnvironment") is not null
            || compilation.GetTypeByMetadataName("Android.Runtime.JNIEnv") is not null;

        bool isPartialClass = IsDeclaredPartialClass(typeSymbol);
        string? fatalClassError = null;
        if (typeSymbol.TypeKind != TypeKind.Class ||
            typeSymbol.IsStatic ||
            typeSymbol.IsAbstract ||
            typeSymbol.IsGenericType ||
            typeSymbol.IsRecord ||
            typeSymbol.IsFileLocal ||
            typeSymbol.ContainingType is not null ||
            !isPartialClass)
        {
            fatalClassError = "must be a top-level, non-file-local, non-generic, non-static, non-abstract, non-record partial class";
            diagnostics.Add(NativeModuleDiagnostic.Create("RAV070", typeLoc, typeSymbol.Name, fatalClassError));
        }

        string accessibility = GetAccessibilityKeyword(typeSymbol.DeclaredAccessibility);
        if (fatalClassError is null && accessibility.Length == 0)
        {
            fatalClassError = "must declare public or internal accessibility";
            diagnostics.Add(NativeModuleDiagnostic.Create("RAV070", typeLoc, typeSymbol.Name, fatalClassError));
        }

        // Extract [RaviaNativeModule] properties.
        string? rawName = GetNamedString(moduleAttr, "Name");
        string? rawAppleLib = GetNamedString(moduleAttr, "AppleLibrary");
        string? rawAndroidClass = GetNamedString(moduleAttr, "AndroidClass");
        int rawTarget = GetNamedInt(moduleAttr, "Target", 0);
        int asyncCap = GetNamedInt(moduleAttr, "AsyncPoolCapacity", 64);
        int eventCap = GetNamedInt(moduleAttr, "EventPoolCapacity", 64);
        bool skipResolver = GetNamedBool(moduleAttr, "SkipDllImportResolver", false);

        string moduleName = string.IsNullOrWhiteSpace(rawName)
            ? DeriveDefaultModuleName(typeSymbol.Name)
            : rawName!.Trim();

        if (!IsValidIdentifier(moduleName))
        {
            diagnostics.Add(NativeModuleDiagnostic.Create(
                "RAV074",
                typeLoc,
                typeSymbol.Name,
                $"Name '{moduleName}' is not a valid C#/Swift/Kotlin identifier"));
            moduleName = DeriveDefaultModuleName(typeSymbol.Name);
        }

        string appleLib = string.IsNullOrWhiteSpace(rawAppleLib)
            ? moduleName + "Apple"
            : rawAppleLib!.Trim();

        if (!IsValidLibraryName(appleLib))
        {
            diagnostics.Add(NativeModuleDiagnostic.Create(
                "RAV074",
                typeLoc,
                typeSymbol.Name,
                $"AppleLibrary '{appleLib}' must be non-empty and contain no whitespace or quotes"));
            appleLib = moduleName + "Apple";
        }

        bool hasExplicitAndroidClass = !string.IsNullOrWhiteSpace(rawAndroidClass);
        string androidClass = hasExplicitAndroidClass
            ? rawAndroidClass!.Trim()
            : "dev/raviaui/plugin/" + moduleName + "Facade";

        if (!IsValidJvmClassName(androidClass))
        {
            diagnostics.Add(NativeModuleDiagnostic.Create(
                "RAV074",
                typeLoc,
                typeSymbol.Name,
                $"AndroidClass '{androidClass}' must be a slash-separated JVM internal class name (e.g. 'dev/raviaui/plugin/MyFacade')"));
            androidClass = "dev/raviaui/plugin/" + moduleName + "Facade";
        }

        NativeModuleTargetKind targetKind = NativeModuleTargetKind.Auto;
        if (rawTarget is >= 0 and <= 3)
        {
            targetKind = (NativeModuleTargetKind)rawTarget;
        }
        else
        {
            diagnostics.Add(NativeModuleDiagnostic.Create(
                "RAV074",
                typeLoc,
                typeSymbol.Name,
                $"Target value '{rawTarget}' is not a valid NativeModuleTarget"));
        }

        if (asyncCap < 1 || asyncCap > MaxPoolCapacity)
        {
            diagnostics.Add(NativeModuleDiagnostic.Create(
                "RAV074",
                typeLoc,
                typeSymbol.Name,
                $"AsyncPoolCapacity ({asyncCap}) must be between 1 and {MaxPoolCapacity}"));
            asyncCap = 64;
        }

        if (eventCap < 1 || eventCap > MaxPoolCapacity)
        {
            diagnostics.Add(NativeModuleDiagnostic.Create(
                "RAV074",
                typeLoc,
                typeSymbol.Name,
                $"EventPoolCapacity ({eventCap}) must be between 1 and {MaxPoolCapacity}"));
            eventCap = 64;
        }

        if (fatalClassError is null && !allowUnsafe)
        {
            diagnostics.Add(NativeModuleDiagnostic.Create("RAV071", typeLoc, typeSymbol.Name));
        }

        // Match NativeModuleStubEmitter.EmitAll 1:1: only explicit Target = Apple permits Apple-only nint/nuint.
        bool targetsAndroid = targetKind != NativeModuleTargetKind.Apple;

        INamedTypeSymbol? methodAttrSym = compilation.GetTypeByMetadataName(NativeModuleAttributesSource.MethodAttributeMetadataName);
        INamedTypeSymbol? eventAttrSym = compilation.GetTypeByMetadataName(NativeModuleAttributesSource.EventAttributeMetadataName);

        var methods = new List<NativeMethodModel>();
        var eventGroups = new List<EventGroupBuilder>();
        var claimedMemberNames = new HashSet<string>(StringComparer.Ordinal);
        var appleEntryPoints = new HashSet<string>(StringComparer.Ordinal);
        var jniSignatures = new HashSet<string>(StringComparer.Ordinal);

        ImmutableArray<ISymbol> members = typeSymbol.GetMembers();
        for (int i = 0; i < members.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (members[i] is not IMethodSymbol method || method.MethodKind != MethodKind.Ordinary)
            {
                continue;
            }

            AttributeData? methodAttr = methodAttrSym is not null ? FindAttribute(method, methodAttrSym) : null;
            AttributeData? eventAttr = eventAttrSym is not null ? FindAttribute(method, eventAttrSym) : null;
            if (methodAttr is null && eventAttr is null)
            {
                continue;
            }

            Location memberLoc = GetPrimaryLocation(method);
            if (methodAttr is not null && eventAttr is not null)
            {
                const string dualReason = "cannot be decorated with both [RaviaNativeMethod] and [RaviaNativeEvent]";
                diagnostics.Add(NativeModuleDiagnostic.Create("RAV074", memberLoc, method.Name, dualReason));
                if (IsDeclaredPartialMethod(method) && !HasExistingPartialBody(method))
                {
                    AddDualAttributedFallback(typeSymbol, method, dualReason, methods, eventGroups);
                }

                continue;
            }

            if (methodAttr is not null)
            {
                NativeMethodModel parsed = AnalyzeNativeMethod(
                    method,
                    methodAttr,
                    moduleName,
                    targetsAndroid,
                    claimedMemberNames,
                    appleEntryPoints,
                    jniSignatures,
                    diagnostics);
                methods.Add(parsed);
            }
            else if (eventAttr is not null)
            {
                AnalyzeNativeEvent(
                    typeSymbol,
                    method,
                    eventAttr,
                    moduleName,
                    targetsAndroid,
                    eventGroups,
                    claimedMemberNames,
                    appleEntryPoints,
                    jniSignatures,
                    diagnostics);
            }
        }

        var events = new List<NativeEventModel>(eventGroups.Count);
        for (int i = 0; i < eventGroups.Count; i++)
        {
            events.Add(eventGroups[i].Build(i));
        }

        var model = new NativeModuleModel(
            Namespace: nsName,
            TypeName: typeSymbol.Name,
            FullMetadataName: fullMetadataName,
            AccessibilityKeyword: accessibility.Length > 0 ? accessibility : "internal",
            IsSealed: typeSymbol.IsSealed,
            IsClassValid: fatalClassError is null,
            AllowUnsafe: allowUnsafe,
            HasAndroidJniReferences: hasAndroidJni,
            ModuleName: moduleName,
            AppleLibrary: appleLib,
            AndroidClass: androidClass,
            HasExplicitAndroidClass: hasExplicitAndroidClass,
            DeclaredTarget: targetKind,
            AsyncPoolCapacity: asyncCap,
            EventPoolCapacity: eventCap,
            SkipDllImportResolver: skipResolver,
            Methods: EquatableArray<NativeMethodModel>.FromList(methods),
            Events: EquatableArray<NativeEventModel>.FromList(events),
            FatalClassError: fatalClassError);

        return new NativeModuleDiscoveryOutcome(
            model,
            EquatableArray<NativeModuleDiagnostic>.FromList(diagnostics));
    }
}
