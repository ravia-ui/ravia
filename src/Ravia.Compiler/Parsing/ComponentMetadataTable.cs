using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ravia.Compiler.Parsing;

/// <summary>
/// Value-equatable description of a <c>RenderFragment</c> or <c>RenderFragment&lt;TContext&gt;</c>
/// <c>[Parameter]</c> property discovered on a <c>RaviaComponent</c>.
/// </summary>
internal readonly struct FragmentSlotDescriptor : IEquatable<FragmentSlotDescriptor>
{
    public readonly string Name;
    public readonly bool IsTyped;
    public readonly string? ContextTypeName;

    public FragmentSlotDescriptor(string name, bool isTyped, string? contextTypeName)
    {
        Name = name;
        IsTyped = isTyped;
        ContextTypeName = contextTypeName;
    }

    public bool Equals(FragmentSlotDescriptor other) =>
        string.Equals(Name, other.Name, StringComparison.Ordinal) &&
        IsTyped == other.IsTyped &&
        string.Equals(ContextTypeName, other.ContextTypeName, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is FragmentSlotDescriptor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(Name);
            h = (h * 397) ^ (IsTyped ? 1 : 0);
            h = (h * 397) ^ (ContextTypeName is null ? 0 : StringComparer.Ordinal.GetHashCode(ContextTypeName));
            return h;
        }
    }
}

/// <summary>
/// Value-equatable compile-time metadata for a single <c>RaviaComponent</c> subclass discovered from
/// Roslyn <see cref="Compilation"/> symbols and peer <c>.ravia</c> <c>@code</c> blocks.
/// </summary>
internal readonly struct ComponentDescriptor : IEquatable<ComponentDescriptor>
{
    public readonly string Namespace;
    public readonly string Name;
    public readonly bool HasStyleOverrideParameter;
    public readonly bool HasInheritedCascadingParameters;
    public readonly bool HasCustomBaseClass;
    public readonly EquatableArray<FragmentSlotDescriptor> Fragments;
    public readonly EquatableArray<CascadingParameterDescriptor> CascadingParameters;
    public readonly EquatableArray<BindableCallbackDescriptor> BindableCallbacks;
    public readonly EquatableArray<KeyedMethodDescriptor> KeyedMethods;
    public readonly EquatableArray<string> CallbackProperties;
    public readonly EquatableArray<TypedCallbackDescriptor> TypedCallbacks;
    public readonly EquatableArray<LiteralParameterDescriptor> LiteralParameters;
    public readonly EquatableArray<InspectableMemberDescriptor> InspectableMembers;
    public readonly ComponentDiDescriptor Di;

    public ComponentDescriptor(
        string @namespace,
        string name,
        bool hasStyleOverrideParameter,
        EquatableArray<FragmentSlotDescriptor> fragments,
        bool hasInheritedCascadingParameters = false,
        EquatableArray<CascadingParameterDescriptor> cascadingParameters = default,
        EquatableArray<BindableCallbackDescriptor> bindableCallbacks = default,
        EquatableArray<KeyedMethodDescriptor> keyedMethods = default,
        bool hasCustomBaseClass = false,
        EquatableArray<string> callbackProperties = default,
        EquatableArray<TypedCallbackDescriptor> typedCallbacks = default,
        EquatableArray<LiteralParameterDescriptor> literalParameters = default,
        EquatableArray<InspectableMemberDescriptor> inspectableMembers = default,
        ComponentDiDescriptor di = default)
    {
        Namespace = @namespace;
        Name = name;
        HasStyleOverrideParameter = hasStyleOverrideParameter;
        HasInheritedCascadingParameters = hasInheritedCascadingParameters;
        HasCustomBaseClass = hasCustomBaseClass;
        Fragments = fragments;
        CascadingParameters = cascadingParameters;
        BindableCallbacks = bindableCallbacks;
        KeyedMethods = keyedMethods;
        CallbackProperties = callbackProperties;
        TypedCallbacks = typedCallbacks;
        LiteralParameters = literalParameters;
        InspectableMembers = inspectableMembers;
        Di = di;
    }

    public bool TryGetLiteralParameter(string propertyName, out LiteralParameterDescriptor parameter)
    {
        for (int i = 0; i < LiteralParameters.Length; i++)
        {
            if (string.Equals(LiteralParameters[i].PropertyName, propertyName, StringComparison.Ordinal))
            {
                parameter = LiteralParameters[i];
                return true;
            }
        }

        parameter = default;
        return false;
    }

    public bool TryGetTypedCallback(string propertyName, out TypedCallbackDescriptor callback)
    {
        for (int i = 0; i < TypedCallbacks.Length; i++)
        {
            if (string.Equals(TypedCallbacks[i].PropertyName, propertyName, StringComparison.Ordinal))
            {
                callback = TypedCallbacks[i];
                return true;
            }
        }

        callback = default;
        return false;
    }

    public bool HasCallbackProperty(string propertyName)
    {
        for (int i = 0; i < CallbackProperties.Length; i++)
        {
            if (string.Equals(CallbackProperties[i], propertyName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public bool TryGetFragment(string slotName, out FragmentSlotDescriptor slot)
    {
        for (int i = 0; i < Fragments.Length; i++)
        {
            if (string.Equals(Fragments[i].Name, slotName, StringComparison.Ordinal))
            {
                slot = Fragments[i];
                return true;
            }
        }

        slot = default;
        return false;
    }

    public bool TryGetBindableCallback(string propertyName, out BindableCallbackDescriptor callback)
    {
        for (int i = 0; i < BindableCallbacks.Length; i++)
        {
            if (string.Equals(BindableCallbacks[i].PropertyName, propertyName, StringComparison.Ordinal))
            {
                callback = BindableCallbacks[i];
                return true;
            }
        }

        callback = default;
        return false;
    }

    public bool TryGetKeyedMethod(string targetPath, bool takesEvent, out KeyedMethodDescriptor method)
    {
        for (int i = 0; i < KeyedMethods.Length; i++)
        {
            if (KeyedMethods[i].TakesEvent == takesEvent &&
                string.Equals(KeyedMethods[i].TargetPath, targetPath, StringComparison.Ordinal))
            {
                method = KeyedMethods[i];
                return true;
            }
        }

        method = default;
        return false;
    }

    public bool Equals(ComponentDescriptor other) =>
        string.Equals(Namespace, other.Namespace, StringComparison.Ordinal) &&
        string.Equals(Name, other.Name, StringComparison.Ordinal) &&
        HasStyleOverrideParameter == other.HasStyleOverrideParameter &&
        HasInheritedCascadingParameters == other.HasInheritedCascadingParameters &&
        HasCustomBaseClass == other.HasCustomBaseClass &&
        Fragments.Equals(other.Fragments) &&
        CascadingParameters.Equals(other.CascadingParameters) &&
        BindableCallbacks.Equals(other.BindableCallbacks) &&
        KeyedMethods.Equals(other.KeyedMethods) &&
        CallbackProperties.Equals(other.CallbackProperties) &&
        TypedCallbacks.Equals(other.TypedCallbacks) &&
        LiteralParameters.Equals(other.LiteralParameters) &&
        InspectableMembers.Equals(other.InspectableMembers) &&
        Di.Equals(other.Di);

    public override bool Equals(object? obj) => obj is ComponentDescriptor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(Namespace);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(Name);
            h = (h * 397) ^ (HasStyleOverrideParameter ? 1 : 0);
            h = (h * 397) ^ (HasInheritedCascadingParameters ? 1 : 0);
            h = (h * 397) ^ (HasCustomBaseClass ? 1 : 0);
            h = (h * 397) ^ Fragments.GetHashCode();
            h = (h * 397) ^ CascadingParameters.GetHashCode();
            h = (h * 397) ^ BindableCallbacks.GetHashCode();
            h = (h * 397) ^ KeyedMethods.GetHashCode();
            h = (h * 397) ^ CallbackProperties.GetHashCode();
            h = (h * 397) ^ TypedCallbacks.GetHashCode();
            h = (h * 397) ^ LiteralParameters.GetHashCode();
            h = (h * 397) ^ InspectableMembers.GetHashCode();
            h = (h * 397) ^ Di.GetHashCode();
            return h;
        }
    }
}

/// <summary>
/// Incremental, value-equatable table of all <c>RaviaComponent</c> fragment and <c>StyleOverride</c>
/// parameter signatures across the current compilation (source, referenced assemblies, and peer <c>.ravia</c> files).
/// Never retains Roslyn <see cref="ISymbol"/> or <see cref="Compilation"/> references.
/// </summary>
internal readonly partial struct ComponentMetadataTable : IEquatable<ComponentMetadataTable>
{
    public static readonly ComponentMetadataTable Empty = new(EquatableArray<ComponentDescriptor>.Empty);

    public readonly EquatableArray<ComponentDescriptor> Components;

    public ComponentMetadataTable(EquatableArray<ComponentDescriptor> components)
    {
        Components = components;
    }

    public bool IsEmpty => Components.IsEmpty;

    public bool Equals(ComponentMetadataTable other) => Components.Equals(other.Components);
    public override bool Equals(object? obj) => obj is ComponentMetadataTable other && Equals(other);
    public override int GetHashCode() => Components.GetHashCode();

    /// <summary>Resolves a component tag name in the scope of <paramref name="currentNamespace"/> and <paramref name="usings"/>.</summary>
    public bool TryResolveComponent(
        string tagName,
        string currentNamespace,
        EquatableArray<string> usings,
        out ComponentDescriptor descriptor)
    {
        if (Components.IsEmpty || string.IsNullOrEmpty(tagName))
        {
            descriptor = default;
            return false;
        }

        int lastDot = tagName.LastIndexOf('.');
        if (lastDot > 0)
        {
            string targetNs = tagName.Substring(0, lastDot);
            if (targetNs.StartsWith("global::", StringComparison.Ordinal))
            {
                targetNs = targetNs.Substring("global::".Length);
            }

            string targetName = tagName.Substring(lastDot + 1);
            for (int i = 0; i < Components.Length; i++)
            {
                ComponentDescriptor c = Components[i];
                if (string.Equals(c.Name, targetName, StringComparison.Ordinal) &&
                    string.Equals(c.Namespace, targetNs, StringComparison.Ordinal))
                {
                    descriptor = c;
                    return true;
                }
            }

            descriptor = default;
            return false;
        }

        // 1. Exact match in current namespace (or enclosing parent namespaces).
        string nsProbe = currentNamespace;
        while (!string.IsNullOrEmpty(nsProbe))
        {
            if (TryFindExact(nsProbe, tagName, out descriptor))
            {
                return true;
            }

            int dot = nsProbe.LastIndexOf('.');
            nsProbe = dot > 0 ? nsProbe.Substring(0, dot) : string.Empty;
        }

        // 2. Match in explicit @using directives.
        for (int u = 0; u < usings.Length; u++)
        {
            string usingNs = usings[u];
            if (usingNs.StartsWith("global::", StringComparison.Ordinal))
            {
                usingNs = usingNs.Substring("global::".Length);
            }

            if (TryFindExact(usingNs, tagName, out descriptor))
            {
                return true;
            }
        }

        // 3. Implicit Ravia namespace.
        if (TryFindExact("Ravia", tagName, out descriptor))
        {
            return true;
        }

        // 4. Global namespace.
        if (TryFindExact(string.Empty, tagName, out descriptor))
        {
            return true;
        }

        descriptor = default;
        return false;
    }

    /// <summary>Resolves metadata for the component currently being emitted.</summary>
    public bool TryResolveSelf(string currentNamespace, string componentName, out ComponentDescriptor descriptor) =>
        TryFindExact(currentNamespace, componentName, out descriptor);

    /// <summary>Extracts fragment and style metadata directly from a single document's <c>@code</c> blocks (used as a fallback when no compilation table was supplied).</summary>
    public static ComponentDescriptor ExtractSelfDescriptor(
        RazorDocumentModel doc,
        EquatableArray<string> generatedLocalizationTypes = default)
    {
        var builder = new ComponentBuilder();
        ExtractFromCodeBlocks(doc, compilation: null, builder, CancellationToken.None);
        ExtractDiFromDocument(doc, compilation: null, builder, CancellationToken.None, generatedLocalizationTypes);
        return builder.Build(doc.Namespace, doc.ComponentName);
    }

    private bool TryFindExact(string ns, string name, out ComponentDescriptor descriptor)
    {
        for (int i = 0; i < Components.Length; i++)
        {
            ComponentDescriptor c = Components[i];
            if (string.Equals(c.Name, name, StringComparison.Ordinal) &&
                string.Equals(c.Namespace, ns, StringComparison.Ordinal))
            {
                descriptor = c;
                return true;
            }
        }

        descriptor = default;
        return false;
    }

    /// <summary>Builds a value-equatable <see cref="ComponentMetadataTable"/> from a Roslyn <see cref="Compilation"/> and parsed peer <c>.ravia</c> documents.</summary>
    public static ComponentMetadataTable Build(
        Compilation? compilation,
        IReadOnlyList<RazorDocumentModel> peerDocuments,
        CancellationToken cancellationToken = default,
        EquatableArray<string> generatedLocalizationTypes = default)
    {
        var builders = new Dictionary<(string Namespace, string Name), ComponentBuilder>(16);

        // 1. Collect all peer .ravia component names (so .ravia.cs partial classes without explicit `: RaviaComponent` are recognized!).
        var knownRaviaPartials = new HashSet<(string Namespace, string Name)>();
        var peerRaviaInjectOwners = new HashSet<(string Namespace, string Name)>();
        for (int i = 0; i < peerDocuments.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RazorDocumentModel doc = peerDocuments[i];
            if (doc.IsImportsFile)
            {
                continue;
            }

            var key = (doc.Namespace, doc.ComponentName);
            knownRaviaPartials.Add(key);
            ComponentBuilder builder = GetOrCreate(builders, key);
            ExtractFromCodeBlocks(doc, compilation, builder, cancellationToken);
            ExtractDiFromDocument(doc, compilation, builder, cancellationToken, generatedLocalizationTypes);
            if (builder.HasInjectProperties)
            {
                peerRaviaInjectOwners.Add(key);
            }
        }

        // 2. Scan Roslyn Compilation symbols (current assembly + all referenced assemblies).
        if (compilation is not null)
        {
            INamedTypeSymbol? raviaComponentSymbol = compilation.GetTypeByMetadataName("Ravia.RaviaComponent");
            INamedTypeSymbol? paramAttrSymbol = compilation.GetTypeByMetadataName("Ravia.ParameterAttribute");
            INamedTypeSymbol? cascadingAttrSymbol = compilation.GetTypeByMetadataName("Ravia.CascadingParameterAttribute");
            INamedTypeSymbol? styleOverrideSymbol = compilation.GetTypeByMetadataName("Ravia.StyleOverride");
            INamedTypeSymbol? renderFragmentSymbol = compilation.GetTypeByMetadataName("Ravia.RenderFragment");
            INamedTypeSymbol? renderFragmentGenericSymbol = compilation.GetTypeByMetadataName("Ravia.RenderFragment`1");
            INamedTypeSymbol? raviaCallbackSymbol = compilation.GetTypeByMetadataName("Ravia.RaviaCallback");
            INamedTypeSymbol? raviaCallbackGenericSymbol = compilation.GetTypeByMetadataName("Ravia.RaviaCallback`1");
            INamedTypeSymbol? uiEventSymbol = compilation.GetTypeByMetadataName("Ravia.UiEvent");
            INamedTypeSymbol? injectAttrSymbol = compilation.GetTypeByMetadataName("Ravia.InjectAttribute");
            INamedTypeSymbol? activatorAttrSymbol = compilation.GetTypeByMetadataName("Ravia.RaviaActivatorAttribute");
            INamedTypeSymbol? scopedAttrSymbol = compilation.GetTypeByMetadataName("Ravia.RaviaScopedAttribute");
            INamedTypeSymbol? iLocalizationSymbol = compilation.GetTypeByMetadataName("Ravia.ILocalization");

            if (raviaComponentSymbol is not null && paramAttrSymbol is not null)
            {
                var symbols = new KnownMetadataSymbols(
                    raviaComponentSymbol,
                    paramAttrSymbol,
                    cascadingAttrSymbol,
                    styleOverrideSymbol,
                    renderFragmentSymbol,
                    renderFragmentGenericSymbol,
                    raviaCallbackGenericSymbol,
                    uiEventSymbol,
                    raviaCallbackSymbol,
                    injectAttrSymbol,
                    activatorAttrSymbol,
                    scopedAttrSymbol,
                    iLocalizationSymbol,
                    generatedLocalizationTypes);
                ScanNamespace(
                    compilation.GlobalNamespace,
                    compilation,
                    in symbols,
                    knownRaviaPartials,
                    peerRaviaInjectOwners,
                    builders,
                    cancellationToken);
            }
        }

        if (builders.Count == 0)
        {
            return Empty;
        }

        var list = new List<ComponentDescriptor>(builders.Count);
        foreach (KeyValuePair<(string Namespace, string Name), ComponentBuilder> kvp in builders)
        {
            list.Add(kvp.Value.Build(kvp.Key.Namespace, kvp.Key.Name));
        }

        list.Sort(static (a, b) =>
        {
            int cmp = StringComparer.Ordinal.Compare(a.Namespace, b.Namespace);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Name, b.Name);
        });

        return new ComponentMetadataTable(EquatableArray<ComponentDescriptor>.FromList(list));
    }

    private static void ScanNamespace(
        INamespaceSymbol ns,
        Compilation compilation,
        in KnownMetadataSymbols symbols,
        HashSet<(string Namespace, string Name)> knownRaviaPartials,
        HashSet<(string Namespace, string Name)> peerRaviaInjectOwners,
        Dictionary<(string Namespace, string Name), ComponentBuilder> builders,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        foreach (INamedTypeSymbol type in ns.GetTypeMembers())
        {
            ScanType(type, compilation, in symbols, knownRaviaPartials, peerRaviaInjectOwners, builders, ct);
        }

        foreach (INamespaceSymbol childNs in ns.GetNamespaceMembers())
        {
            // Skip System / Microsoft BCL namespaces for fast incremental scanning.
            string name = childNs.Name;
            if (ns.IsGlobalNamespace &&
                (string.Equals(name, "System", StringComparison.Ordinal) ||
                 string.Equals(name, "Microsoft", StringComparison.Ordinal) ||
                 string.Equals(name, "Internal", StringComparison.Ordinal)))
            {
                continue;
            }

            ScanNamespace(childNs, compilation, in symbols, knownRaviaPartials, peerRaviaInjectOwners, builders, ct);
        }
    }

    private static void ScanType(
        INamedTypeSymbol type,
        Compilation compilation,
        in KnownMetadataSymbols symbols,
        HashSet<(string Namespace, string Name)> knownRaviaPartials,
        HashSet<(string Namespace, string Name)> peerRaviaInjectOwners,
        Dictionary<(string Namespace, string Name), ComponentBuilder> builders,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (type.TypeKind != TypeKind.Class || type.Arity != 0)
        {
            return;
        }

        string nsName = type.ContainingNamespace is { IsGlobalNamespace: false } cns
            ? cns.ToDisplayString()
            : string.Empty;
        var key = (nsName, type.Name);
        bool isComponent = InheritsFrom(type, symbols.RaviaComponent) || knownRaviaPartials.Contains(key);
        if (!isComponent)
        {
            return;
        }

        ComponentBuilder builder = GetOrCreate(builders, key);
        if (type.BaseType is not null &&
            type.BaseType.SpecialType != SpecialType.System_Object &&
            !SymbolEqualityComparer.Default.Equals(type.BaseType, symbols.RaviaComponent))
        {
            builder.HasCustomBaseClass = true;
        }

        ExtractDiFromTypeSymbol(type, compilation, in symbols, knownRaviaPartials, peerRaviaInjectOwners, builder);

        for (INamedTypeSymbol? cur = type; cur is not null && !SymbolEqualityComparer.Default.Equals(cur, symbols.RaviaComponent); cur = cur.BaseType)
        {
            bool isSelfType = SymbolEqualityComparer.Default.Equals(cur, type);
            ExtractM4TypeMembers(cur, isSelfType, in symbols, builder);
            ExtractDiagnosticsTypeMembers(cur, isSelfType, type.ContainingAssembly, in symbols, builder);

            foreach (ISymbol member in cur.GetMembers())
            {
                if (member is not IPropertySymbol prop || prop.IsStatic || prop.SetMethod is null)
                {
                    continue;
                }

                if (!HasParameterAttribute(prop, symbols.ParameterAttr))
                {
                    continue;
                }

                ITypeSymbol propType = prop.Type;
                if (propType is INamedTypeSymbol nullable &&
                    nullable.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
                    nullable.TypeArguments.Length == 1)
                {
                    propType = nullable.TypeArguments[0];
                }

                if (string.Equals(prop.Name, "Style", StringComparison.Ordinal) &&
                    symbols.StyleOverride is not null &&
                    SymbolEqualityComparer.Default.Equals(propType, symbols.StyleOverride))
                {
                    builder.HasStyleOverrideParameter = true;
                }
                else if (symbols.RenderFragment is not null &&
                         SymbolEqualityComparer.Default.Equals(propType, symbols.RenderFragment))
                {
                    builder.AddFragment(new FragmentSlotDescriptor(prop.Name, isTyped: false, contextTypeName: null), preferExisting: false);
                }
                else if (symbols.RenderFragmentGeneric is not null &&
                         propType is INamedTypeSymbol genericFrag &&
                         genericFrag.IsGenericType &&
                         SymbolEqualityComparer.Default.Equals(genericFrag.OriginalDefinition, symbols.RenderFragmentGeneric) &&
                         genericFrag.TypeArguments.Length == 1)
                {
                    string ctxType = genericFrag.TypeArguments[0].ToDisplayString(FullyQualifiedWithNullability);
                    builder.AddFragment(new FragmentSlotDescriptor(prop.Name, isTyped: true, contextTypeName: ctxType), preferExisting: false);
                }
                else if (symbols.RaviaCallback is not null &&
                         SymbolEqualityComparer.Default.Equals(propType, symbols.RaviaCallback))
                {
                    builder.AddCallbackProperty(prop.Name);
                }
                else if (symbols.RaviaCallbackGeneric is not null &&
                         propType is INamedTypeSymbol genericCb &&
                         genericCb.IsGenericType &&
                         SymbolEqualityComparer.Default.Equals(genericCb.OriginalDefinition, symbols.RaviaCallbackGeneric) &&
                         genericCb.TypeArguments.Length == 1)
                {
                    string valType = genericCb.TypeArguments[0].ToDisplayString(FullyQualifiedWithNullability);
                    builder.AddTypedCallback(new TypedCallbackDescriptor(prop.Name, valType), preferExisting: false);
                    if (prop.Name.EndsWith("Changed", StringComparison.Ordinal) &&
                        prop.Name.Length > "Changed".Length)
                    {
                        string boundProp = prop.Name.Substring(0, prop.Name.Length - "Changed".Length);
                        builder.AddBindableCallback(new BindableCallbackDescriptor(boundProp, valType, prop.Name), preferExisting: false);
                    }
                }
                else if (TryCreateLiteralParameterDescriptor(prop.Name, propType, out LiteralParameterDescriptor litDesc))
                {
                    builder.AddLiteralParameter(litDesc, preferExisting: false);
                }
            }
        }
    }

    private static bool InheritsFrom(INamedTypeSymbol type, INamedTypeSymbol targetBase)
    {
        for (INamedTypeSymbol? cur = type.BaseType; cur is not null; cur = cur.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(cur, targetBase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasParameterAttribute(IPropertySymbol prop, INamedTypeSymbol paramAttrSymbol)
    {
        foreach (AttributeData attr in prop.GetAttributes())
        {
            if (attr.AttributeClass is not null &&
                SymbolEqualityComparer.Default.Equals(attr.AttributeClass, paramAttrSymbol))
            {
                return true;
            }
        }

        return false;
    }

    private static void ExtractFromCodeBlocks(
        RazorDocumentModel doc,
        Compilation? compilation,
        ComponentBuilder builder,
        CancellationToken ct)
    {
        for (int i = 0; i < doc.CodeBlocks.Length; i++)
        {
            string code = doc.CodeBlocks[i].Code;
            if (string.IsNullOrWhiteSpace(code))
            {
                continue;
            }

            string wrapped = "class __RaviaProbe {\n" + code + "\n}";
            SyntaxTree tree = CSharpSyntaxTree.ParseText(wrapped, cancellationToken: ct);
            SyntaxNode root = tree.GetRoot(ct);
            ExtractM4FromCodeBlockSyntax(root, doc, compilation, builder);
            ExtractDiagnosticsFromCodeBlockSyntax(root, builder);
            foreach (PropertyDeclarationSyntax prop in root.DescendantNodes().OfType<PropertyDeclarationSyntax>())
            {
                if (!HasParameterAttributeSyntax(prop))
                {
                    continue;
                }

                string propName = prop.Identifier.ValueText;
                TypeSyntax propType = prop.Type;
                if (propType is NullableTypeSyntax nullableType)
                {
                    propType = nullableType.ElementType;
                }

                string typeText = propType.ToString().Trim();
                if (string.Equals(propName, "Style", StringComparison.Ordinal) &&
                    IsSimpleOrQualifiedType(typeText, "StyleOverride"))
                {
                    builder.HasStyleOverrideParameter = true;
                }
                else if (IsSimpleOrQualifiedType(typeText, "RenderFragment"))
                {
                    builder.AddFragment(new FragmentSlotDescriptor(propName, isTyped: false, contextTypeName: null), preferExisting: true);
                }
                else if (IsSimpleOrQualifiedType(typeText, "RaviaCallback"))
                {
                    builder.AddCallbackProperty(propName);
                }
                else if (TryExtractGenericRenderFragmentArg(propType, out string? ctxTypeName) && ctxTypeName is not null)
                {
                    string resolvedType = ResolveContextTypeName(ctxTypeName, doc, compilation);
                    builder.AddFragment(new FragmentSlotDescriptor(propName, isTyped: true, contextTypeName: resolvedType), preferExisting: true);
                }
                else if (TryCreateLiteralParameterDescriptorFromSyntax(propName, propType, doc, compilation, out LiteralParameterDescriptor litDesc))
                {
                    builder.AddLiteralParameter(litDesc, preferExisting: true);
                }
            }
        }
    }

    private static string ResolveContextTypeName(
        string rawTypeName,
        RazorDocumentModel doc,
        Compilation? compilation,
        EquatableArray<string> generatedLocalizationTypes = default)
    {
        if (Ravia.Compiler.Localization.GeneratedLocalizationTypeResolver.TryResolveTypeName(
            rawTypeName, doc, generatedLocalizationTypes, out string generatedFqn))
        {
            return generatedFqn;
        }

        if (compilation is null || rawTypeName.StartsWith("global::", StringComparison.Ordinal))
        {
            return rawTypeName;
        }

        INamedTypeSymbol? sym = compilation.GetTypeByMetadataName(rawTypeName);
        if (sym is not null)
        {
            return sym.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        }

        // Probe current namespace and enclosing namespaces.
        string nsProbe = doc.Namespace;
        while (!string.IsNullOrEmpty(nsProbe))
        {
            sym = compilation.GetTypeByMetadataName(nsProbe + "." + rawTypeName);
            if (sym is not null)
            {
                return sym.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            }

            int dot = nsProbe.LastIndexOf('.');
            nsProbe = dot > 0 ? nsProbe.Substring(0, dot) : string.Empty;
        }

        // Probe explicit @using directives.
        for (int i = 0; i < doc.Usings.Length; i++)
        {
            string u = doc.Usings[i];
            if (u.StartsWith("global::", StringComparison.Ordinal))
            {
                u = u.Substring("global::".Length);
            }

            sym = compilation.GetTypeByMetadataName(u + "." + rawTypeName);
            if (sym is not null)
            {
                return sym.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            }
        }

        // Probe implicit Ravia namespace.
        sym = compilation.GetTypeByMetadataName("Ravia." + rawTypeName);
        return sym is not null ? sym.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) : rawTypeName;
    }

    private static bool HasParameterAttributeSyntax(PropertyDeclarationSyntax prop)
    {
        for (int i = 0; i < prop.AttributeLists.Count; i++)
        {
            SeparatedSyntaxList<AttributeSyntax> attrs = prop.AttributeLists[i].Attributes;
            for (int j = 0; j < attrs.Count; j++)
            {
                string name = attrs[j].Name.ToString();
                if (string.Equals(name, "Parameter", StringComparison.Ordinal) ||
                    string.Equals(name, "ParameterAttribute", StringComparison.Ordinal) ||
                    name.EndsWith(".Parameter", StringComparison.Ordinal) ||
                    name.EndsWith(".ParameterAttribute", StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsSimpleOrQualifiedType(string typeText, string targetName) =>
        string.Equals(typeText, targetName, StringComparison.Ordinal) ||
        string.Equals(typeText, "Ravia." + targetName, StringComparison.Ordinal) ||
        string.Equals(typeText, "global::Ravia." + targetName, StringComparison.Ordinal);

    private static bool TryExtractGenericRenderFragmentArg(TypeSyntax typeSyntax, out string? argType)
    {
        GenericNameSyntax? generic = typeSyntax switch
        {
            GenericNameSyntax g => g,
            QualifiedNameSyntax { Right: GenericNameSyntax g } => g,
            AliasQualifiedNameSyntax { Name: GenericNameSyntax g } => g,
            _ => null,
        };

        if (generic is not null &&
            string.Equals(generic.Identifier.ValueText, "RenderFragment", StringComparison.Ordinal) &&
            generic.TypeArgumentList.Arguments.Count == 1)
        {
            argType = generic.TypeArgumentList.Arguments[0].ToString().Trim();
            return true;
        }

        argType = null;
        return false;
    }

    private static ComponentBuilder GetOrCreate(
        Dictionary<(string Namespace, string Name), ComponentBuilder> builders,
        (string Namespace, string Name) key)
    {
        if (!builders.TryGetValue(key, out ComponentBuilder? builder))
        {
            builder = new ComponentBuilder();
            builders[key] = builder;
        }

        return builder;
    }

    private sealed partial class ComponentBuilder
    {
        private readonly Dictionary<string, FragmentSlotDescriptor> _fragments = new(StringComparer.Ordinal);
        public bool HasStyleOverrideParameter;
        public bool HasInheritedCascadingParameters;
        public bool HasCustomBaseClass;

        public void AddFragment(FragmentSlotDescriptor slot, bool preferExisting)
        {
            if (!preferExisting || !_fragments.ContainsKey(slot.Name))
            {
                _fragments[slot.Name] = slot;
            }
        }

        public ComponentDescriptor Build(string ns, string name)
        {
            var frags = new List<FragmentSlotDescriptor>(_fragments.Count);
            foreach (FragmentSlotDescriptor s in _fragments.Values)
            {
                frags.Add(s);
            }

            frags.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));
            return BuildWithM4(ns, name, frags);
        }
    }
}
