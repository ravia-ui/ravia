using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.NativeModules;

/// <summary>
/// Resolved native codegen target for a <c>[RaviaNativeModule]</c>.
/// </summary>
internal enum NativeModuleTargetKind : byte
{
    /// <summary>Automatic target selection based on compilation references and MSBuild property.</summary>
    Auto = 0,

    /// <summary>Apple Swift/C-ABI target.</summary>
    Apple = 1,

    /// <summary>Android Kotlin/JNI target.</summary>
    Android = 2,

    /// <summary>Cross-platform declaration targeting both Apple and Android.</summary>
    Both = 3,
}

/// <summary>
/// Supported compile-time FFI primitive and marshaled type categories in <c>[RaviaNativeModule]</c> v1.
/// </summary>
internal enum NativeTypeKind : byte
{
    /// <summary>Unsupported or invalid type (reported via <c>RAV072</c>).</summary>
    Unsupported = 0,

    /// <summary><see cref="void"/>.</summary>
    Void = 1,

    /// <summary><see cref="bool"/>.</summary>
    Bool = 2,

    /// <summary><see cref="byte"/>.</summary>
    Byte = 3,

    /// <summary><see cref="sbyte"/>.</summary>
    SByte = 4,

    /// <summary><see cref="short"/>.</summary>
    Int16 = 5,

    /// <summary><see cref="ushort"/>.</summary>
    UInt16 = 6,

    /// <summary><see cref="int"/>.</summary>
    Int32 = 7,

    /// <summary><see cref="uint"/>.</summary>
    UInt32 = 8,

    /// <summary><see cref="long"/>.</summary>
    Int64 = 9,

    /// <summary><see cref="ulong"/>.</summary>
    UInt64 = 10,

    /// <summary><see cref="float"/>.</summary>
    Single = 11,

    /// <summary><see cref="double"/>.</summary>
    Double = 12,

    /// <summary><see cref="nint"/> (Apple-only).</summary>
    IntPtr = 13,

    /// <summary><see cref="nuint"/> (Apple-only).</summary>
    UIntPtr = 14,

    /// <summary>Primitive-backed C# <see langword="enum"/>.</summary>
    Enum = 15,

    /// <summary>UTF-8 marshaled <see cref="string"/> or <c>string?</c>.</summary>
    String = 16,

    /// <summary>Zero-GC pinned <c>ReadOnlySpan&lt;byte&gt;</c> parameter.</summary>
    ReadOnlySpanByte = 17,
}

/// <summary>
/// Span-free, value-equatable descriptor of a single C# parameter, return, or event payload type.
/// </summary>
internal sealed record NativeTypeModel(
    NativeTypeKind Kind,
    string CSharpTypeName,
    NativeTypeKind UnderlyingKind,
    bool IsNullable)
{
    /// <summary>Singleton <see cref="void"/> type model.</summary>
    public static readonly NativeTypeModel VoidType = new(NativeTypeKind.Void, "void", NativeTypeKind.Void, false);

    /// <summary>Gets the effective wire primitive kind (underlying integer kind for enums).</summary>
    public NativeTypeKind EffectivePrimitiveKind => Kind == NativeTypeKind.Enum ? UnderlyingKind : Kind;

    /// <summary>Gets whether this type is a supported unmanaged primitive or enum.</summary>
    public bool IsBlittableOrBool =>
        EffectivePrimitiveKind is NativeTypeKind.Bool
            or NativeTypeKind.Byte
            or NativeTypeKind.SByte
            or NativeTypeKind.Int16
            or NativeTypeKind.UInt16
            or NativeTypeKind.Int32
            or NativeTypeKind.UInt32
            or NativeTypeKind.Int64
            or NativeTypeKind.UInt64
            or NativeTypeKind.Single
            or NativeTypeKind.Double
            or NativeTypeKind.IntPtr
            or NativeTypeKind.UIntPtr;
}

/// <summary>
/// Span-free, value-equatable descriptor of a native method or event parameter.
/// </summary>
internal sealed record NativeParameterModel(
    string Name,
    NativeTypeModel Type,
    bool HasDefaultValue,
    string? DefaultValueLiteral,
    bool IsCancellationToken,
    bool IsScoped = false);

/// <summary>
/// Span-free, value-equatable descriptor of a <c>[RaviaNativeMethod]</c>.
/// </summary>
internal sealed record NativeMethodModel(
    string Name,
    string AccessibilityKeyword,
    bool IsPartial,
    bool IsAsync,
    bool IsValid,
    NativeTypeModel ReturnType,
    EquatableArray<NativeParameterModel> Parameters,
    bool HasCancellationToken,
    string? CancellationTokenParamName,
    string AppleEntryPoint,
    string JniMethodName,
    string? ErrorFallbackMessage,
    string? ErrorFallbackSignature = null,
    string ExtraModifiers = "");

/// <summary>
/// Span-free, value-equatable descriptor of a single C# overload for a <c>[RaviaNativeEvent]</c>.
/// </summary>
internal sealed record NativeEventOverloadModel(
    string AccessibilityKeyword,
    bool IsPartial,
    bool IsGenericState,
    string? StateTypeParameterName,
    string? StateParameterName,
    string CallbackParameterName,
    EquatableArray<NativeParameterModel> LeadingParameters,
    bool IsValid,
    string? ErrorFallbackMessage,
    string? ErrorFallbackSignature = null,
    string? StateTypeParameterConstraints = null,
    bool IsStateNullable = false,
    string ExtraModifiers = "");

/// <summary>
/// Span-free, value-equatable descriptor of a logical <c>[RaviaNativeEvent]</c> (grouping paired
/// non-generic <c>Action&lt;...&gt;</c> and zero-GC generic <c>&lt;TState&gt;</c> overloads).
/// </summary>
internal sealed record NativeEventModel(
    int EventId,
    string Name,
    EquatableArray<NativeParameterModel> LeadingParameters,
    EquatableArray<NativeTypeModel> PayloadTypes,
    EquatableArray<string> PayloadNames,
    string SubscribeEntryPoint,
    string UnsubscribeEntryPoint,
    string JniSubscribeMethod,
    string JniUnsubscribeMethod,
    string JniCallbackMethod,
    EquatableArray<NativeEventOverloadModel> Overloads,
    bool IsValid);

/// <summary>
/// Span-free, value-equatable descriptor of a single <c>[RaviaNativeModule]</c> type used for
/// incremental C# and native stub generation.
/// </summary>
internal sealed record NativeModuleModel(
    string Namespace,
    string TypeName,
    string FullMetadataName,
    string AccessibilityKeyword,
    bool IsSealed,
    bool IsClassValid,
    bool AllowUnsafe,
    bool HasAndroidJniReferences,
    string ModuleName,
    string AppleLibrary,
    string AndroidClass,
    bool HasExplicitAndroidClass,
    NativeModuleTargetKind DeclaredTarget,
    int AsyncPoolCapacity,
    int EventPoolCapacity,
    bool SkipDllImportResolver,
    EquatableArray<NativeMethodModel> Methods,
    EquatableArray<NativeEventModel> Events,
    string? FatalClassError)
{
    /// <summary>Gets whether this module exposes at least one <c>[RaviaNativeEvent]</c> member.</summary>
    public bool HasEvents => !Events.IsEmpty;

    /// <summary>Gets whether this module exposes at least one valid async <c>[RaviaNativeMethod]</c>.</summary>
    public bool HasAsyncMethods
    {
        get
        {
            for (int i = 0; i < Methods.Length; i++)
            {
                if (Methods[i].IsValid && Methods[i].IsAsync)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Resolves whether C# code generation for the active build emits Apple or Android interop.
    /// </summary>
    public NativeModuleTargetKind ResolveEffectiveCSharpTarget(string? msbuildTargetOverride)
    {
        if (!string.IsNullOrWhiteSpace(msbuildTargetOverride))
        {
            string trimmed = msbuildTargetOverride!.Trim();
            if (string.Equals(trimmed, "Apple", StringComparison.OrdinalIgnoreCase))
            {
                return NativeModuleTargetKind.Apple;
            }

            if (string.Equals(trimmed, "Android", StringComparison.OrdinalIgnoreCase))
            {
                return NativeModuleTargetKind.Android;
            }
        }

        if (DeclaredTarget == NativeModuleTargetKind.Apple)
        {
            return NativeModuleTargetKind.Apple;
        }

        if (DeclaredTarget == NativeModuleTargetKind.Android)
        {
            return NativeModuleTargetKind.Android;
        }

        return HasAndroidJniReferences ? NativeModuleTargetKind.Android : NativeModuleTargetKind.Apple;
    }

    /// <summary>Gets whether Android-incompatible types (such as <c>nint</c>/<c>nuint</c>) must be rejected.</summary>
    public bool TargetsAndroid => DeclaredTarget != NativeModuleTargetKind.Apple;
}

/// <summary>
/// Value-equatable diagnostic record kept separate from <see cref="NativeModuleModel"/> so source
/// spans never invalidate incremental C# code generation caching.
/// </summary>
internal sealed record NativeModuleDiagnostic(
    string Id,
    string FilePath,
    int SpanStart,
    int SpanLength,
    int StartLine,
    int StartCol,
    int EndLine,
    int EndCol,
    string Arg0,
    string? Arg1,
    string? Arg2)
{
    /// <summary>Reconstructs a Roslyn <see cref="Location"/> from the stored span coordinates.</summary>
    public Location ToLocation()
    {
        if (string.IsNullOrEmpty(FilePath))
        {
            return Location.None;
        }

        var textSpan = new TextSpan(SpanStart, SpanLength);
        var lineSpan = new LinePositionSpan(
            new LinePosition(StartLine, StartCol),
            new LinePosition(EndLine, EndCol));
        return Location.Create(FilePath, textSpan, lineSpan);
    }

    /// <summary>Creates a <see cref="NativeModuleDiagnostic"/> anchored at <paramref name="location"/>.</summary>
    public static NativeModuleDiagnostic Create(
        string id,
        Location? location,
        string arg0,
        string? arg1 = null,
        string? arg2 = null)
    {
        if (location is null || !location.IsInSource)
        {
            return new NativeModuleDiagnostic(id, string.Empty, 0, 0, 0, 0, 0, 0, arg0, arg1, arg2);
        }

        FileLinePositionSpan mapped = location.GetLineSpan();
        return new NativeModuleDiagnostic(
            id,
            mapped.Path ?? string.Empty,
            location.SourceSpan.Start,
            location.SourceSpan.Length,
            mapped.StartLinePosition.Line,
            mapped.StartLinePosition.Character,
            mapped.EndLinePosition.Line,
            mapped.EndLinePosition.Character,
            arg0,
            arg1,
            arg2);
    }
}

/// <summary>
/// Paired discovery result separating the span-free emission model from anchored diagnostics.
/// </summary>
internal sealed record NativeModuleDiscoveryOutcome(
    NativeModuleModel? Model,
    EquatableArray<NativeModuleDiagnostic> Diagnostics);

/// <summary>
/// A single deterministic native stub file (Swift 6 or Kotlin) emitted for a <see cref="NativeModuleModel"/>.
/// </summary>
internal sealed record NativeModuleStubFile(
    string RelativePath,
    string Content,
    string Sha256Hex,
    bool OverwriteExisting);

/// <summary>
/// Complete deterministic bundle of Swift 6 and Kotlin stub files emitted for a <see cref="NativeModuleModel"/>.
/// </summary>
internal sealed record NativeModuleStubBundle(
    string ModuleName,
    EquatableArray<NativeModuleStubFile> Files);
