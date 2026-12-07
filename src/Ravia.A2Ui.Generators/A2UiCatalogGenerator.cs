using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ravia.A2Ui.Generators;

/// <summary>
/// Incremental Roslyn source generator discovering <c>[A2UiCatalogComponent]</c> and <c>[A2UiCatalog]</c>
/// declarations in C# source and emitting reflection-free NativeAOT <c>Utf8JsonReader</c> prop binders,
/// zero-GC <c>FrameBuilder</c> mount/render bridges, and static JSON Schema writers.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class A2UiCatalogGenerator : IIncrementalGenerator
{
    private const string ComponentAttrFqn = "Ravia.A2Ui.A2UiCatalogComponentAttribute";
    private const string CatalogAttrFqn = "Ravia.A2Ui.A2UiCatalogAttribute";
    private const string PropAttrFqn = "Ravia.A2Ui.A2UiPropAttribute";
    private const string ParameterAttrFqn = "Ravia.ParameterAttribute";
    private const string RaviaComponentFqn = "Ravia.RaviaComponent";
    private const string RaviaCallbackFqn = "Ravia.RaviaCallback`1";
    private const string DynamicValueFqn = "Ravia.A2Ui.A2UiDynamicValue";
    private const string ActionFqn = "Ravia.A2Ui.A2UiAction";

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValuesProvider<A2UiComponentModel?> components = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                ComponentAttrFqn,
                predicate: static (node, _) => node is ClassDeclarationSyntax,
                transform: static (ctx, _) => TransformComponent(ctx))
            .Where(static m => m is not null);

        IncrementalValuesProvider<A2UiCatalogDeclModel?> catalogs = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                CatalogAttrFqn,
                predicate: static (node, _) => node is ClassDeclarationSyntax,
                transform: static (ctx, _) => TransformCatalogDecl(ctx))
            .Where(static m => m is not null);

        var combined = components.Collect().Combine(catalogs.Collect());

        context.RegisterSourceOutput(combined, static (spc, data) =>
        {
            ImmutableArray<A2UiComponentModel?> rawComponents = data.Left;
            ImmutableArray<A2UiCatalogDeclModel?> rawCatalogs = data.Right;

            var validComponents = new List<A2UiComponentModel>(rawComponents.Length);
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < rawComponents.Length; i++)
            {
                A2UiComponentModel? model = rawComponents[i];
                if (model is null) continue;

                for (int d = 0; d < model.Diagnostics.Length; d++)
                {
                    spc.ReportDiagnostic(model.Diagnostics[d].ToDiagnostic());
                }

                if (model.HasErrors)
                {
                    continue;
                }

                string regKey = model.CatalogId + "\u001F" + model.ComponentType;
                if (!seenKeys.Add(regKey))
                {
                    spc.ReportDiagnostic(Diagnostic.Create(
                        A2UiGeneratorDiagnostics.DuplicateComponentRegistration,
                        Location.None,
                        model.CatalogId,
                        model.ComponentType,
                        model.FullTypeName));
                    continue;
                }

                validComponents.Add(model);
                string hint = SanitizeHintName(model.NamespaceName, model.BinderTypeName);
                spc.AddSource(hint + ".g.cs", A2UiBinderEmitter.EmitBinder(model));
            }

            var validCatalogs = new List<A2UiCatalogDeclModel>(rawCatalogs.Length);
            for (int i = 0; i < rawCatalogs.Length; i++)
            {
                A2UiCatalogDeclModel? cat = rawCatalogs[i];
                if (cat is null) continue;

                for (int d = 0; d < cat.Diagnostics.Length; d++)
                {
                    spc.ReportDiagnostic(cat.Diagnostics[d].ToDiagnostic());
                }

                if (!cat.HasErrors)
                {
                    validCatalogs.Add(cat);
                    string hint = SanitizeHintName(cat.NamespaceName, cat.TypeName + ".A2UiCatalog");
                    spc.AddSource(hint + ".g.cs", A2UiBinderEmitter.EmitCatalogClass(cat, validComponents));
                }
            }

            if (validComponents.Count > 0 && validCatalogs.Count == 0)
            {
                spc.AddSource("A2UiGeneratedCatalogs.g.cs", A2UiBinderEmitter.EmitDefaultCatalogs(validComponents));
            }
        });
    }

    private static A2UiCatalogDeclModel? TransformCatalogDecl(GeneratorAttributeSyntaxContext ctx)
    {
        if (ctx.TargetSymbol is not INamedTypeSymbol typeSym)
        {
            return null;
        }

        AttributeData? attr = ctx.Attributes.FirstOrDefault();
        if (attr is null)
        {
            return null;
        }

        var diagnostics = ImmutableArray.CreateBuilder<A2UiDiagnosticRecord>();
        string catalogId = attr.ConstructorArguments.Length > 0 && attr.ConstructorArguments[0].Value is string s ? s : string.Empty;
        string? title = null;
        string? description = null;
        foreach (KeyValuePair<string, TypedConstant> kv in attr.NamedArguments)
        {
            if (kv.Key == "Title" && kv.Value.Value is string t) title = t;
            else if (kv.Key == "Description" && kv.Value.Value is string d) description = d;
        }

        Location loc = ctx.TargetNode.GetLocation();
        if (string.IsNullOrWhiteSpace(catalogId))
        {
            diagnostics.Add(new A2UiDiagnosticRecord(
                A2UiGeneratorDiagnostics.EmptyCatalogOrComponentIdentifier,
                loc,
                ImmutableArray.Create(typeSym.Name)));
        }

        string ns = typeSym.ContainingNamespace.IsGlobalNamespace
            ? string.Empty
            : typeSym.ContainingNamespace.ToDisplayString();

        return new A2UiCatalogDeclModel(
            ns,
            typeSym.Name,
            catalogId,
            title,
            description,
            typeSym.DeclaredAccessibility == Accessibility.Public,
            diagnostics.ToImmutable());
    }

    private static A2UiComponentModel? TransformComponent(GeneratorAttributeSyntaxContext ctx)
    {
        if (ctx.TargetSymbol is not INamedTypeSymbol typeSym)
        {
            return null;
        }

        AttributeData? attr = ctx.Attributes.FirstOrDefault();
        if (attr is null)
        {
            return null;
        }

        var diagnostics = ImmutableArray.CreateBuilder<A2UiDiagnosticRecord>();
        Location loc = ctx.TargetNode.GetLocation();

        string catalogId = attr.ConstructorArguments.Length > 0 && attr.ConstructorArguments[0].Value is string c ? c : string.Empty;
        string componentType = attr.ConstructorArguments.Length > 1 && attr.ConstructorArguments[1].Value is string t ? t : string.Empty;
        string? description = null;
        foreach (KeyValuePair<string, TypedConstant> kv in attr.NamedArguments)
        {
            if (kv.Key == "Description" && kv.Value.Value is string d) description = d;
        }

        if (string.IsNullOrWhiteSpace(catalogId) || string.IsNullOrWhiteSpace(componentType))
        {
            diagnostics.Add(new A2UiDiagnosticRecord(
                A2UiGeneratorDiagnostics.EmptyCatalogOrComponentIdentifier,
                loc,
                ImmutableArray.Create(typeSym.Name)));
        }

        bool inheritsRaviaComponent = InheritsFrom(typeSym, RaviaComponentFqn);
        bool hasPublicCtor = typeSym.InstanceConstructors.Any(static ctor =>
            ctor.DeclaredAccessibility == Accessibility.Public && ctor.Parameters.Length == 0);
        bool accessible = typeSym.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal;
        bool isGeneric = HasTypeParameters(typeSym);

        if (typeSym.IsAbstract || isGeneric || !inheritsRaviaComponent || !hasPublicCtor || !accessible)
        {
            diagnostics.Add(new A2UiDiagnosticRecord(
                A2UiGeneratorDiagnostics.InvalidComponentTarget,
                loc,
                ImmutableArray.Create(typeSym.ToDisplayString())));
        }

        var props = ImmutableArray.CreateBuilder<A2UiPropModel>();
        var seenWireNames = new HashSet<string>(StringComparer.Ordinal);

        INamedTypeSymbol? raviaCallbackOpen = ctx.SemanticModel.Compilation.GetTypeByMetadataName(RaviaCallbackFqn);

        foreach (ISymbol member in typeSym.GetMembers())
        {
            if (member is not IPropertySymbol propSym || propSym.IsStatic || propSym.DeclaredAccessibility != Accessibility.Public)
            {
                continue;
            }

            if (propSym.SetMethod is null || propSym.SetMethod.DeclaredAccessibility != Accessibility.Public)
            {
                continue;
            }

            AttributeData? propAttr = FindAttribute(propSym, PropAttrFqn);
            bool hasParamAttr = FindAttribute(propSym, ParameterAttrFqn) is not null;
            if (propAttr is null && !hasParamAttr)
            {
                continue;
            }

            // Skip companion RaviaCallback<T> properties unless explicitly marked with [A2UiProp].
            if (propAttr is null && raviaCallbackOpen is not null && IsRaviaCallback(propSym.Type, raviaCallbackOpen))
            {
                continue;
            }

            // Skip StyleOverride / RenderFragment parameters when not explicitly annotated with [A2UiProp].
            string typeDisplay = propSym.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            if (propAttr is null &&
                (typeDisplay.Contains("StyleOverride") || typeDisplay.Contains("RenderFragment")))
            {
                continue;
            }

            string? explicitWireName = null;
            bool required = false;
            bool twoWay = false;
            string? propDesc = null;
            if (propAttr is not null)
            {
                if (propAttr.ConstructorArguments.Length > 0 && propAttr.ConstructorArguments[0].Value is string wn)
                {
                    explicitWireName = wn;
                }

                foreach (KeyValuePair<string, TypedConstant> kv in propAttr.NamedArguments)
                {
                    if (kv.Key == "Required" && kv.Value.Value is bool r) required = r;
                    else if (kv.Key == "TwoWay" && kv.Value.Value is bool tw) twoWay = tw;
                    else if (kv.Key == "Description" && kv.Value.Value is string pd) propDesc = pd;
                }
            }

            string wireName = !string.IsNullOrWhiteSpace(explicitWireName) ? explicitWireName! : ToCamelCase(propSym.Name);
            if (!seenWireNames.Add(wireName))
            {
                diagnostics.Add(new A2UiDiagnosticRecord(
                    A2UiGeneratorDiagnostics.DuplicatePropWireName,
                    propSym.Locations.FirstOrDefault() ?? loc,
                    ImmutableArray.Create(typeSym.Name, wireName)));
                continue;
            }

            if (!TryClassifyPropType(propSym.Type, out A2UiPropValueKind valueKind, out string nonNullTypeFqn, out ImmutableArray<string> enumNames))
            {
                diagnostics.Add(new A2UiDiagnosticRecord(
                    A2UiGeneratorDiagnostics.UnsupportedPropType,
                    propSym.Locations.FirstOrDefault() ?? loc,
                    ImmutableArray.Create(typeSym.Name, propSym.Name, propSym.Type.ToDisplayString())));
                continue;
            }

            if (twoWay)
            {
                string changedPropName = propSym.Name + "Changed";
                IPropertySymbol? changedSym = typeSym.GetMembers(changedPropName)
                    .OfType<IPropertySymbol>()
                    .FirstOrDefault(static p =>
                        !p.IsStatic &&
                        p.DeclaredAccessibility == Accessibility.Public &&
                        p.SetMethod is not null &&
                        p.SetMethod.DeclaredAccessibility == Accessibility.Public);

                bool validCallback = changedSym is not null &&
                                     FindAttribute(changedSym, ParameterAttrFqn) is not null &&
                                     raviaCallbackOpen is not null &&
                                     changedSym.Type is INamedTypeSymbol cbNamed &&
                                     SymbolEqualityComparer.Default.Equals(cbNamed.OriginalDefinition, raviaCallbackOpen) &&
                                     cbNamed.TypeArguments.Length == 1 &&
                                     SymbolEqualityComparer.Default.Equals(cbNamed.TypeArguments[0], propSym.Type) &&
                                     IsTwoWaySupportedKind(valueKind);

                if (!validCallback)
                {
                    diagnostics.Add(new A2UiDiagnosticRecord(
                        A2UiGeneratorDiagnostics.MissingTwoWayCallback,
                        propSym.Locations.FirstOrDefault() ?? loc,
                        ImmutableArray.Create(typeSym.Name, propSym.Name, propSym.Type.ToDisplayString())));
                    continue;
                }
            }

            props.Add(new A2UiPropModel(
                propSym.Name,
                wireName,
                typeDisplay,
                nonNullTypeFqn,
                valueKind,
                required,
                twoWay,
                propDesc,
                enumNames));
        }

        string ns = typeSym.ContainingNamespace.IsGlobalNamespace
            ? string.Empty
            : typeSym.ContainingNamespace.ToDisplayString();

        return new A2UiComponentModel(
            ns,
            typeSym.Name,
            typeSym.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            catalogId,
            componentType,
            description,
            typeSym.DeclaredAccessibility == Accessibility.Public,
            props.ToImmutable(),
            diagnostics.ToImmutable());
    }

    private static bool HasTypeParameters(INamedTypeSymbol typeSym)
    {
        for (INamedTypeSymbol? cur = typeSym; cur is not null; cur = cur.ContainingType)
        {
            if (cur.TypeParameters.Length > 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsTwoWaySupportedKind(A2UiPropValueKind kind) => kind is
        A2UiPropValueKind.Bool or
        A2UiPropValueKind.String or
        A2UiPropValueKind.NullableString or
        A2UiPropValueKind.Int32 or
        A2UiPropValueKind.Int64 or
        A2UiPropValueKind.Single or
        A2UiPropValueKind.Double;

    private static bool TryClassifyPropType(
        ITypeSymbol type,
        out A2UiPropValueKind kind,
        out string nonNullTypeFqn,
        out ImmutableArray<string> enumNames)
    {
        enumNames = ImmutableArray<string>.Empty;
        nonNullTypeFqn = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        bool isNullableValue = type is INamedTypeSymbol nt &&
                               nt.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
                               nt.TypeArguments.Length == 1;
        ITypeSymbol inner = isNullableValue ? ((INamedTypeSymbol)type).TypeArguments[0] : type;
        nonNullTypeFqn = inner.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        if (inner.SpecialType == SpecialType.System_String)
        {
            kind = type.NullableAnnotation == NullableAnnotation.Annotated
                ? A2UiPropValueKind.NullableString
                : A2UiPropValueKind.String;
            return true;
        }

        if (inner.SpecialType == SpecialType.System_Boolean)
        {
            kind = isNullableValue ? A2UiPropValueKind.NullableBool : A2UiPropValueKind.Bool;
            return true;
        }

        if (inner.SpecialType == SpecialType.System_Int32)
        {
            kind = isNullableValue ? A2UiPropValueKind.NullableInt32 : A2UiPropValueKind.Int32;
            return true;
        }

        if (inner.SpecialType == SpecialType.System_Int64)
        {
            kind = isNullableValue ? A2UiPropValueKind.NullableInt64 : A2UiPropValueKind.Int64;
            return true;
        }

        if (inner.SpecialType == SpecialType.System_Single)
        {
            kind = isNullableValue ? A2UiPropValueKind.NullableSingle : A2UiPropValueKind.Single;
            return true;
        }

        if (inner.SpecialType == SpecialType.System_Double)
        {
            kind = isNullableValue ? A2UiPropValueKind.NullableDouble : A2UiPropValueKind.Double;
            return true;
        }

        if (inner.TypeKind == TypeKind.Enum)
        {
            var names = ImmutableArray.CreateBuilder<string>();
            foreach (ISymbol m in inner.GetMembers())
            {
                if (m is IFieldSymbol f && f.HasConstantValue)
                {
                    names.Add(f.Name);
                }
            }

            enumNames = names.ToImmutable();
            kind = isNullableValue ? A2UiPropValueKind.NullableEnum : A2UiPropValueKind.Enum;
            return true;
        }

        string metaName = inner.ContainingNamespace is { IsGlobalNamespace: false }
            ? inner.ContainingNamespace.ToDisplayString() + "." + inner.MetadataName
            : inner.MetadataName;

        if (string.Equals(metaName, DynamicValueFqn, StringComparison.Ordinal))
        {
            kind = A2UiPropValueKind.DynamicValue;
            return true;
        }

        if (string.Equals(metaName, ActionFqn, StringComparison.Ordinal))
        {
            kind = A2UiPropValueKind.Action;
            return true;
        }

        if (inner is INamedTypeSymbol listType &&
            listType.MetadataName == "IReadOnlyList`1" &&
            listType.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic" &&
            listType.TypeArguments.Length == 1 &&
            listType.TypeArguments[0].SpecialType == SpecialType.System_String)
        {
            kind = A2UiPropValueKind.StringList;
            return true;
        }

        kind = default;
        return false;
    }

    private static bool InheritsFrom(INamedTypeSymbol type, string baseFqn)
    {
        INamedTypeSymbol? cur = type.BaseType;
        while (cur is not null)
        {
            string full = cur.ContainingNamespace.IsGlobalNamespace
                ? cur.Name
                : cur.ContainingNamespace.ToDisplayString() + "." + cur.Name;
            if (string.Equals(full, baseFqn, StringComparison.Ordinal))
            {
                return true;
            }

            cur = cur.BaseType;
        }

        return false;
    }

    private static AttributeData? FindAttribute(ISymbol sym, string attrFqn)
    {
        foreach (AttributeData a in sym.GetAttributes())
        {
            if (a.AttributeClass is not null)
            {
                string full = a.AttributeClass.ContainingNamespace.IsGlobalNamespace
                    ? a.AttributeClass.Name
                    : a.AttributeClass.ContainingNamespace.ToDisplayString() + "." + a.AttributeClass.Name;
                if (string.Equals(full, attrFqn, StringComparison.Ordinal))
                {
                    return a;
                }
            }
        }

        return null;
    }

    private static bool IsRaviaCallback(ITypeSymbol type, INamedTypeSymbol openCallback) =>
        type is INamedTypeSymbol nt &&
        (SymbolEqualityComparer.Default.Equals(nt.OriginalDefinition, openCallback) ||
         string.Equals(nt.Name, "RaviaCallback", StringComparison.Ordinal));

    private static string ToCamelCase(string name)
    {
        if (string.IsNullOrEmpty(name) || char.IsLower(name[0]))
        {
            return name;
        }

        return char.ToLowerInvariant(name[0]) + name.Substring(1);
    }

    private static string SanitizeHintName(string ns, string name)
    {
        string raw = string.IsNullOrEmpty(ns) ? name : ns + "." + name;
        return raw.Replace('<', '_').Replace('>', '_').Replace(':', '_');
    }
}
