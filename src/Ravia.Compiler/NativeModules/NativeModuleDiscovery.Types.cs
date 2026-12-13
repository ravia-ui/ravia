using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ravia.Compiler.NativeModules;

internal static partial class NativeModuleDiscovery
{
    internal static NativeTypeModel ClassifyType(
        ITypeSymbol type,
        bool allowSpan,
        bool allowVoid,
        bool targetsAndroid,
        out string? error)
    {
        error = null;
        bool isNullable = type.NullableAnnotation == NullableAnnotation.Annotated;
        string csharpName = type.ToDisplayString(GlobalTypeFormat);

        switch (type.SpecialType)
        {
            case SpecialType.System_Void:
                if (!allowVoid)
                {
                    error = "void is only valid as a synchronous return type";
                    return new NativeTypeModel(NativeTypeKind.Unsupported, csharpName, NativeTypeKind.Unsupported, false);
                }

                return NativeTypeModel.VoidType;
            case SpecialType.System_Boolean:
                return new NativeTypeModel(NativeTypeKind.Bool, "bool", NativeTypeKind.Bool, false);
            case SpecialType.System_Byte:
                return new NativeTypeModel(NativeTypeKind.Byte, "byte", NativeTypeKind.Byte, false);
            case SpecialType.System_SByte:
                return new NativeTypeModel(NativeTypeKind.SByte, "sbyte", NativeTypeKind.SByte, false);
            case SpecialType.System_Int16:
                return new NativeTypeModel(NativeTypeKind.Int16, "short", NativeTypeKind.Int16, false);
            case SpecialType.System_UInt16:
                return new NativeTypeModel(NativeTypeKind.UInt16, "ushort", NativeTypeKind.UInt16, false);
            case SpecialType.System_Int32:
                return new NativeTypeModel(NativeTypeKind.Int32, "int", NativeTypeKind.Int32, false);
            case SpecialType.System_UInt32:
                return new NativeTypeModel(NativeTypeKind.UInt32, "uint", NativeTypeKind.UInt32, false);
            case SpecialType.System_Int64:
                return new NativeTypeModel(NativeTypeKind.Int64, "long", NativeTypeKind.Int64, false);
            case SpecialType.System_UInt64:
                return new NativeTypeModel(NativeTypeKind.UInt64, "ulong", NativeTypeKind.UInt64, false);
            case SpecialType.System_Single:
                return new NativeTypeModel(NativeTypeKind.Single, "float", NativeTypeKind.Single, false);
            case SpecialType.System_Double:
                return new NativeTypeModel(NativeTypeKind.Double, "double", NativeTypeKind.Double, false);
            case SpecialType.System_IntPtr:
                if (targetsAndroid)
                {
                    error = "nint is supported only on Apple-only modules; use long for cross-platform Apple + Android modules";
                    return new NativeTypeModel(NativeTypeKind.Unsupported, "nint", NativeTypeKind.Unsupported, false);
                }

                return new NativeTypeModel(NativeTypeKind.IntPtr, "nint", NativeTypeKind.IntPtr, false);
            case SpecialType.System_UIntPtr:
                if (targetsAndroid)
                {
                    error = "nuint is supported only on Apple-only modules; use ulong/long for cross-platform Apple + Android modules";
                    return new NativeTypeModel(NativeTypeKind.Unsupported, "nuint", NativeTypeKind.Unsupported, false);
                }

                return new NativeTypeModel(NativeTypeKind.UIntPtr, "nuint", NativeTypeKind.UIntPtr, false);
            case SpecialType.System_String:
                return new NativeTypeModel(NativeTypeKind.String, isNullable ? "string?" : "string", NativeTypeKind.String, isNullable);
        }

        if (type is INamedTypeSymbol named)
        {
            if (named.TypeKind == TypeKind.Enum && named.EnumUnderlyingType is not null)
            {
                NativeTypeModel underlying = ClassifyType(named.EnumUnderlyingType, allowSpan: false, allowVoid: false, targetsAndroid, out string? uErr);
                if (uErr is not null)
                {
                    error = uErr;
                    return new NativeTypeModel(NativeTypeKind.Unsupported, csharpName, NativeTypeKind.Unsupported, false);
                }

                return new NativeTypeModel(NativeTypeKind.Enum, csharpName, underlying.Kind, false);
            }

            if (allowSpan &&
                named.IsGenericType &&
                named.OriginalDefinition.ToDisplayString() == "System.ReadOnlySpan<T>" &&
                named.TypeArguments.Length == 1 &&
                named.TypeArguments[0].SpecialType == SpecialType.System_Byte)
            {
                return new NativeTypeModel(NativeTypeKind.ReadOnlySpanByte, "global::System.ReadOnlySpan<byte>", NativeTypeKind.ReadOnlySpanByte, false);
            }
        }

        error = type.TypeKind == TypeKind.Struct
            ? "custom structs are not supported in [RaviaNativeModule] v1 (Swift @_cdecl and JNI have no C struct ABI); pass scalar parameters, ReadOnlySpan<byte>, or use Ravia.Rust"
            : "unsupported type in [RaviaNativeModule] v1; supported types are primitives, primitive-backed enums, ReadOnlySpan<byte>, string, ValueTask, ValueTask<T>, and CancellationToken";
        return new NativeTypeModel(NativeTypeKind.Unsupported, csharpName, NativeTypeKind.Unsupported, isNullable);
    }

    internal static string BuildMethodJniSignature(
        string jniMethod,
        bool isAsync,
        NativeTypeModel returnType,
        IReadOnlyList<NativeParameterModel> parameters)
    {
        var sb = new StringBuilder(64);
        sb.Append(jniMethod).Append(":(");
        if (isAsync)
        {
            sb.Append('J');
        }

        for (int i = 0; i < parameters.Count; i++)
        {
            if (parameters[i].IsCancellationToken)
            {
                continue;
            }

            sb.Append(GetJniDescriptor(parameters[i].Type));
        }

        sb.Append(')');
        sb.Append(isAsync ? "V" : GetJniDescriptor(returnType));
        return sb.ToString();
    }

    internal static string BuildAsyncCallbackJniSignature(string callbackMethodName, NativeTypeModel returnType)
    {
        var sb = new StringBuilder(48);
        sb.Append(callbackMethodName).Append(":(J");
        if (returnType.Kind != NativeTypeKind.Void)
        {
            sb.Append(GetJniDescriptor(returnType));
        }

        sb.Append("ILjava/lang/String;)V");
        return sb.ToString();
    }

    internal static string BuildEventSubJniSignature(string jniSub, IReadOnlyList<NativeParameterModel> leadingParams)
    {
        var sb = new StringBuilder(48);
        sb.Append(jniSub).Append(":(J");
        for (int i = 0; i < leadingParams.Count; i++)
        {
            sb.Append(GetJniDescriptor(leadingParams[i].Type));
        }

        sb.Append(")V");
        return sb.ToString();
    }

    internal static string BuildEventCallbackJniSignature(string callbackName, IReadOnlyList<NativeTypeModel> payloadTypes)
    {
        var sb = new StringBuilder(48);
        sb.Append(callbackName).Append(":(J");
        for (int i = 0; i < payloadTypes.Count; i++)
        {
            sb.Append(GetJniDescriptor(payloadTypes[i]));
        }

        sb.Append(")V");
        return sb.ToString();
    }

    internal static string GetJniDescriptor(NativeTypeModel type) => type.EffectivePrimitiveKind switch
    {
        NativeTypeKind.Void => "V",
        NativeTypeKind.Bool => "Z",
        NativeTypeKind.Byte or NativeTypeKind.SByte => "B",
        NativeTypeKind.Int16 or NativeTypeKind.UInt16 => "S",
        NativeTypeKind.Int32 or NativeTypeKind.UInt32 => "I",
        NativeTypeKind.Int64 or NativeTypeKind.UInt64 => "J",
        NativeTypeKind.Single => "F",
        NativeTypeKind.Double => "D",
        NativeTypeKind.String => "Ljava/lang/String;",
        NativeTypeKind.ReadOnlySpanByte => "[B",
        _ => "Ljava/lang/Object;",
    };

    private static bool TryExtractActionPayloadTypes(
        ITypeSymbol callbackType,
        ITypeParameterSymbol? expectedStateTp,
        out List<ITypeSymbol>? payloads,
        out NullableAnnotation stateArgNullability)
    {
        payloads = null;
        stateArgNullability = NullableAnnotation.None;
        if (callbackType is not INamedTypeSymbol named)
        {
            return false;
        }

        string ns = named.ContainingNamespace is { IsGlobalNamespace: false }
            ? named.ContainingNamespace.ToDisplayString()
            : string.Empty;
        if (!string.Equals(ns, "System", StringComparison.Ordinal) ||
            !string.Equals(named.Name, "Action", StringComparison.Ordinal))
        {
            return false;
        }

        if (expectedStateTp is null)
        {
            payloads = new List<ITypeSymbol>(named.TypeArguments.Length);
            for (int i = 0; i < named.TypeArguments.Length; i++)
            {
                payloads.Add(named.TypeArguments[i]);
            }

            return true;
        }

        if (named.TypeArguments.Length < 1 || !SymbolEqualityComparer.Default.Equals(named.TypeArguments[0], expectedStateTp))
        {
            return false;
        }

        stateArgNullability = named.TypeArguments[0].NullableAnnotation;
        payloads = new List<ITypeSymbol>(named.TypeArguments.Length - 1);
        for (int i = 1; i < named.TypeArguments.Length; i++)
        {
            payloads.Add(named.TypeArguments[i]);
        }

        return true;
    }

    private static bool IsEventSubscriptionReturnType(INamedTypeSymbol ownerType, ITypeSymbol returnType)
    {
        if (returnType is IErrorTypeSymbol err)
        {
            return string.Equals(err.Name, "EventSubscription", StringComparison.Ordinal);
        }

        return returnType is INamedTypeSymbol named &&
            string.Equals(named.Name, "EventSubscription", StringComparison.Ordinal) &&
            (named.ContainingType is null || SymbolEqualityComparer.Default.Equals(named.ContainingType, ownerType));
    }

    private static bool IsTaskType(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol named)
        {
            return false;
        }

        string ns = named.ContainingNamespace is { IsGlobalNamespace: false }
            ? named.ContainingNamespace.ToDisplayString()
            : string.Empty;
        return string.Equals(ns, "System.Threading.Tasks", StringComparison.Ordinal) &&
            string.Equals(named.Name, "Task", StringComparison.Ordinal);
    }

    private static bool TryUnwrapValueTask(ITypeSymbol type, out ITypeSymbol? resultType)
    {
        resultType = null;
        if (type is not INamedTypeSymbol named)
        {
            return false;
        }

        string ns = named.ContainingNamespace is { IsGlobalNamespace: false }
            ? named.ContainingNamespace.ToDisplayString()
            : string.Empty;
        if (!string.Equals(ns, "System.Threading.Tasks", StringComparison.Ordinal) ||
            !string.Equals(named.Name, "ValueTask", StringComparison.Ordinal))
        {
            return false;
        }

        if (named.TypeArguments.Length == 1)
        {
            resultType = named.TypeArguments[0];
        }

        return named.TypeArguments.Length is 0 or 1;
    }

    private static bool IsCancellationToken(ITypeSymbol type) =>
        type is INamedTypeSymbol named &&
        string.Equals(named.Name, "CancellationToken", StringComparison.Ordinal) &&
        string.Equals(named.ContainingNamespace?.ToDisplayString(), "System.Threading", StringComparison.Ordinal);

    private static bool IsDeclaredPartialClass(INamedTypeSymbol typeSymbol)
    {
        ImmutableArray<SyntaxReference> refs = typeSymbol.DeclaringSyntaxReferences;
        for (int i = 0; i < refs.Length; i++)
        {
            if (refs[i].GetSyntax() is ClassDeclarationSyntax cls &&
                cls.Modifiers.Any(SyntaxKind.PartialKeyword))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsDeclaredPartialMethod(IMethodSymbol method)
    {
        if (method.IsPartialDefinition || method.PartialImplementationPart is not null)
        {
            return true;
        }

        ImmutableArray<SyntaxReference> refs = method.DeclaringSyntaxReferences;
        for (int i = 0; i < refs.Length; i++)
        {
            if (refs[i].GetSyntax() is MethodDeclarationSyntax m &&
                m.Modifiers.Any(SyntaxKind.PartialKeyword))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasExistingPartialBody(IMethodSymbol method)
    {
        if (HasNonGeneratedBodySyntax(method.DeclaringSyntaxReferences))
        {
            return true;
        }

        if (method.PartialImplementationPart is not null &&
            HasNonGeneratedBodySyntax(method.PartialImplementationPart.DeclaringSyntaxReferences))
        {
            return true;
        }

        return false;
    }

    private static bool HasNonGeneratedBodySyntax(ImmutableArray<SyntaxReference> refs)
    {
        for (int i = 0; i < refs.Length; i++)
        {
            string filePath = refs[i].SyntaxTree.FilePath;
            if (filePath.EndsWith(".NativeModule.g.cs", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (refs[i].GetSyntax() is MethodDeclarationSyntax m &&
                (m.Body is not null || m.ExpressionBody is not null))
            {
                return true;
            }
        }

        return false;
    }

    private static string ExtractExtendedPartialModifiers(IMethodSymbol method)
    {
        bool hasNew = false;
        bool hasSealed = method.IsSealed;
        bool hasOverride = method.IsOverride;
        bool hasVirtual = method.IsVirtual;

        ImmutableArray<SyntaxReference> refs = method.DeclaringSyntaxReferences;
        for (int i = 0; i < refs.Length; i++)
        {
            if (refs[i].GetSyntax() is MethodDeclarationSyntax m)
            {
                if (m.Modifiers.Any(SyntaxKind.NewKeyword))
                {
                    hasNew = true;
                }

                if (m.Modifiers.Any(SyntaxKind.SealedKeyword))
                {
                    hasSealed = true;
                }

                if (m.Modifiers.Any(SyntaxKind.OverrideKeyword))
                {
                    hasOverride = true;
                }

                if (m.Modifiers.Any(SyntaxKind.VirtualKeyword))
                {
                    hasVirtual = true;
                }
            }
        }

        if (!hasNew && !hasSealed && !hasOverride && !hasVirtual)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(32);
        if (hasNew)
        {
            sb.Append("new ");
        }

        if (hasSealed)
        {
            sb.Append("sealed ");
        }

        if (hasOverride)
        {
            sb.Append("override ");
        }
        else if (hasVirtual)
        {
            sb.Append("virtual ");
        }

        return sb.ToString();
    }

    private static AttributeData? FindAttribute(ISymbol symbol, INamedTypeSymbol attrSymbol)
    {
        ImmutableArray<AttributeData> attrs = symbol.GetAttributes();
        for (int i = 0; i < attrs.Length; i++)
        {
            if (SymbolEqualityComparer.Default.Equals(attrs[i].AttributeClass, attrSymbol))
            {
                return attrs[i];
            }
        }

        return null;
    }

    private static string? GetNamedString(AttributeData attr, string name)
    {
        ImmutableArray<KeyValuePair<string, TypedConstant>> args = attr.NamedArguments;
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i].Key, name, StringComparison.Ordinal) && args[i].Value.Value is string s)
            {
                return s;
            }
        }

        return null;
    }

    private static int GetNamedInt(AttributeData attr, string name, int fallback)
    {
        ImmutableArray<KeyValuePair<string, TypedConstant>> args = attr.NamedArguments;
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i].Key, name, StringComparison.Ordinal) && args[i].Value.Value is int v)
            {
                return v;
            }
        }

        return fallback;
    }

    private static bool GetNamedBool(AttributeData attr, string name, bool fallback)
    {
        ImmutableArray<KeyValuePair<string, TypedConstant>> args = attr.NamedArguments;
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i].Key, name, StringComparison.Ordinal) && args[i].Value.Value is bool b)
            {
                return b;
            }
        }

        return fallback;
    }

    private static Location GetPrimaryLocation(ISymbol symbol) =>
        symbol.Locations.Length > 0 ? symbol.Locations[0] : Location.None;

    private static string GetAccessibilityKeyword(Accessibility accessibility) => accessibility switch
    {
        Accessibility.Public => "public",
        Accessibility.Internal => "internal",
        Accessibility.Protected => "protected",
        Accessibility.ProtectedOrInternal => "protected internal",
        Accessibility.ProtectedAndInternal => "private protected",
        Accessibility.Private => "private",
        _ => string.Empty,
    };

    private static string DeriveDefaultModuleName(string typeName)
    {
        string result = typeName;
        if (result.Length > 6 && result.StartsWith("Native", StringComparison.Ordinal) && char.IsUpper(result[6]))
        {
            result = result.Substring(6);
        }

        if (result.Length > 6 && result.EndsWith("Module", StringComparison.Ordinal))
        {
            result = result.Substring(0, result.Length - 6);
        }

        return result.Length > 0 ? result : typeName;
    }

    private static string DeriveUnsubscribeEntryPoint(string moduleName, string eventMethodName)
    {
        string suffix = eventMethodName.StartsWith("Subscribe", StringComparison.Ordinal) && eventMethodName.Length > 9
            ? "unsubscribe_" + ToSnakeCase(eventMethodName.Substring(9))
            : "unsubscribe_" + ToSnakeCase(eventMethodName);
        return $"ravia_{ToSnakeCase(moduleName)}_{suffix}";
    }

    internal static string DeriveJniUnsubscribeName(string eventMethodName) =>
        eventMethodName.StartsWith("Subscribe", StringComparison.Ordinal) && eventMethodName.Length > 9
            ? "unsubscribe" + eventMethodName.Substring(9)
            : "unsubscribe" + eventMethodName;

    internal static string DeriveSwiftUnsubscribeName(string eventMethodName) =>
        DeriveJniUnsubscribeName(eventMethodName);

    internal static string ToSnakeCase(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(input.Length + 8);
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (char.IsUpper(c))
            {
                bool prevLowerOrDigit = i > 0 && (char.IsLower(input[i - 1]) || char.IsDigit(input[i - 1]));
                bool nextLower = i + 1 < input.Length && char.IsLower(input[i + 1]);
                if (i > 0 && input[i - 1] != '_' && (prevLowerOrDigit || (char.IsUpper(input[i - 1]) && nextLower)))
                {
                    sb.Append('_');
                }

                sb.Append(char.ToLowerInvariant(c));
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    internal static string ToCamelCase(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        if (char.IsLower(input[0]))
        {
            return input;
        }

        return char.ToLowerInvariant(input[0]) + input.Substring(1);
    }

    private static bool IsValidIdentifier(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        if (!(char.IsLetter(value[0]) || value[0] == '_'))
        {
            return false;
        }

        for (int i = 1; i < value.Length; i++)
        {
            char c = value[i];
            if (!(char.IsLetterOrDigit(c) || c == '_'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidJavaIdentifier(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        if (!(char.IsLetter(value[0]) || value[0] == '_' || value[0] == '$'))
        {
            return false;
        }

        for (int i = 1; i < value.Length; i++)
        {
            char c = value[i];
            if (!(char.IsLetterOrDigit(c) || c == '_' || c == '$'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidLibraryName(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsWhiteSpace(c) || char.IsControl(c) || c == '"' || c == '\'' || c == '\\')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidJvmClassName(string value)
    {
        if (string.IsNullOrEmpty(value) || value[0] == '/' || value[value.Length - 1] == '/')
        {
            return false;
        }

        string[] segments = value.Split('/');
        for (int i = 0; i < segments.Length; i++)
        {
            if (!IsValidJavaIdentifier(segments[i]))
            {
                return false;
            }
        }

        return true;
    }
}
