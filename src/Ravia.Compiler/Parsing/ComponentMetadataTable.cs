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
    public readonly string AssemblyName;
    public readonly bool IsExternAliasOnly;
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
    public readonly EquatableArray<ComponentTypeParamDescriptor> TypeParameters;
    public readonly EquatableArray<ComponentGenericParamDescriptor> GenericParameters;
    public readonly EquatableArray<MemberTypeDescriptor> SelfMemberTypes;
    public readonly EquatableArray<string> AsyncZeroArgMethods;
    public readonly string? InheritsError;

    public int Arity => TypeParameters.Length;
    public bool IsGeneric => !TypeParameters.IsEmpty;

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
        ComponentDiDescriptor di = default,
        EquatableArray<ComponentTypeParamDescriptor> typeParameters = default,
        EquatableArray<ComponentGenericParamDescriptor> genericParameters = default,
        EquatableArray<MemberTypeDescriptor> selfMemberTypes = default,
        EquatableArray<string> asyncZeroArgMethods = default,
        string? inheritsError = null,
        string assemblyName = "",
        bool isExternAliasOnly = false)
    {
        AssemblyName = assemblyName ?? string.Empty;
        IsExternAliasOnly = isExternAliasOnly;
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
        TypeParameters = typeParameters;
        GenericParameters = genericParameters;
        SelfMemberTypes = selfMemberTypes;
        AsyncZeroArgMethods = asyncZeroArgMethods;
        InheritsError = inheritsError;
    }

    public bool TryGetGenericParameter(string propertyName, out ComponentGenericParamDescriptor parameter)
    {
        for (int i = 0; i < GenericParameters.Length; i++)
        {
            if (string.Equals(GenericParameters[i].PropertyName, propertyName, StringComparison.Ordinal))
            {
                parameter = GenericParameters[i];
                return true;
            }
        }

        parameter = default;
        return false;
    }

    public bool TryGetSelfMemberType(string memberName, out MemberTypeDescriptor member)
    {
        for (int i = 0; i < SelfMemberTypes.Length; i++)
        {
            if (string.Equals(SelfMemberTypes[i].MemberName, memberName, StringComparison.Ordinal))
            {
                member = SelfMemberTypes[i];
                return true;
            }
        }

        member = default;
        return false;
    }

    public bool IsAsyncOrNonVoidZeroArgMethod(string targetPath)
    {
        for (int i = 0; i < AsyncZeroArgMethods.Length; i++)
        {
            if (string.Equals(AsyncZeroArgMethods[i], targetPath, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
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

    public bool TryGetKeyedMethod(string targetPath, bool takesEvent, out KeyedMethodDescriptor method) =>
        TryGetKeyedMethod(targetPath, 1, takesEvent, out method);

    public bool TryGetKeyedMethod(string targetPath, int argCount, bool takesEvent, out KeyedMethodDescriptor method)
    {
        for (int i = 0; i < KeyedMethods.Length; i++)
        {
            if (KeyedMethods[i].ArgCount == argCount &&
                KeyedMethods[i].TakesEvent == takesEvent &&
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
        string.Equals(AssemblyName ?? string.Empty, other.AssemblyName ?? string.Empty, StringComparison.Ordinal) &&
        IsExternAliasOnly == other.IsExternAliasOnly &&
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
        Di.Equals(other.Di) &&
        TypeParameters.Equals(other.TypeParameters) &&
        GenericParameters.Equals(other.GenericParameters) &&
        SelfMemberTypes.Equals(other.SelfMemberTypes) &&
        AsyncZeroArgMethods.Equals(other.AsyncZeroArgMethods) &&
        string.Equals(InheritsError, other.InheritsError, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is ComponentDescriptor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(AssemblyName ?? string.Empty);
            h = (h * 397) ^ (IsExternAliasOnly ? 1 : 0);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(Namespace);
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
            h = (h * 397) ^ TypeParameters.GetHashCode();
            h = (h * 397) ^ GenericParameters.GetHashCode();
            h = (h * 397) ^ SelfMemberTypes.GetHashCode();
            h = (h * 397) ^ AsyncZeroArgMethods.GetHashCode();
            h = (h * 397) ^ (InheritsError is null ? 0 : StringComparer.Ordinal.GetHashCode(InheritsError));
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
    public static readonly ComponentMetadataTable Empty = new(EquatableArray<ComponentDescriptor>.Empty, string.Empty);

    public readonly EquatableArray<ComponentDescriptor> Components;
    public readonly string CurrentAssemblyName;

    public ComponentMetadataTable(EquatableArray<ComponentDescriptor> components, string currentAssemblyName = "")
    {
        Components = components;
        CurrentAssemblyName = currentAssemblyName ?? string.Empty;
    }

    public bool IsEmpty => Components.IsEmpty;

    public bool Equals(ComponentMetadataTable other) =>
        string.Equals(CurrentAssemblyName ?? string.Empty, other.CurrentAssemblyName ?? string.Empty, StringComparison.Ordinal) &&
        Components.Equals(other.Components);

    public override bool Equals(object? obj) => obj is ComponentMetadataTable other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(CurrentAssemblyName ?? string.Empty);
            return (h * 397) ^ Components.GetHashCode();
        }
    }

    /// <summary>Resolves a component tag name in the scope of <paramref name="currentNamespace"/> and <paramref name="usings"/>.</summary>
    public bool TryResolveComponent(
        string tagName,
        string currentNamespace,
        EquatableArray<string> usings,
        out ComponentDescriptor descriptor) =>
        TryResolveComponent(tagName, currentNamespace, usings, passedAttributeNames: null, out descriptor, out _);

    /// <summary>Resolves a component tag name with arity overload precedence (explicit <c>T*</c> attrs, non-generic preference, or generic-only parameter matching).</summary>
    public bool TryResolveComponent(
        string tagName,
        string currentNamespace,
        EquatableArray<string> usings,
        IReadOnlyCollection<string>? passedAttributeNames,
        out ComponentDescriptor descriptor,
        out bool isAmbiguousGeneric) =>
        TryResolveComponent(tagName, currentNamespace, usings, passedAttributeNames, out descriptor, out isAmbiguousGeneric, out _);

    /// <summary>Resolves a component tag name with arity overload precedence and explicit cross-assembly ambiguity reporting.</summary>
    public bool TryResolveComponent(
        string tagName,
        string currentNamespace,
        EquatableArray<string> usings,
        IReadOnlyCollection<string>? passedAttributeNames,
        out ComponentDescriptor descriptor,
        out bool isAmbiguousGeneric,
        out bool isCrossAssemblyAmbiguous)
    {
        isAmbiguousGeneric = false;
        isCrossAssemblyAmbiguous = false;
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
            return TryFindBestOverload(targetNs, targetName, passedAttributeNames, out descriptor, out isAmbiguousGeneric, out isCrossAssemblyAmbiguous);
        }

        // 1. Exact match in current namespace (or enclosing parent namespaces).
        string nsProbe = currentNamespace;
        while (!string.IsNullOrEmpty(nsProbe))
        {
            bool found = TryFindBestOverload(nsProbe, tagName, passedAttributeNames, out descriptor, out isAmbiguousGeneric, out isCrossAssemblyAmbiguous);
            if (found || isAmbiguousGeneric || isCrossAssemblyAmbiguous)
            {
                return found;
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

            bool found = TryFindBestOverload(usingNs, tagName, passedAttributeNames, out descriptor, out isAmbiguousGeneric, out isCrossAssemblyAmbiguous);
            if (found || isAmbiguousGeneric || isCrossAssemblyAmbiguous)
            {
                return found;
            }
        }

        // 3. Implicit Ravia namespace.
        {
            bool found = TryFindBestOverload("Ravia", tagName, passedAttributeNames, out descriptor, out isAmbiguousGeneric, out isCrossAssemblyAmbiguous);
            if (found || isAmbiguousGeneric || isCrossAssemblyAmbiguous)
            {
                return found;
            }
        }

        // 4. Global namespace.
        {
            bool found = TryFindBestOverload(string.Empty, tagName, passedAttributeNames, out descriptor, out isAmbiguousGeneric, out isCrossAssemblyAmbiguous);
            if (found || isAmbiguousGeneric || isCrossAssemblyAmbiguous)
            {
                return found;
            }
        }

        descriptor = default;
        return false;
    }

    /// <summary>Resolves metadata for the component currently being emitted.</summary>
    public bool TryResolveSelf(string currentNamespace, string componentName, out ComponentDescriptor descriptor) =>
        TryResolveSelf(currentNamespace, componentName, arity: 0, out descriptor);

    /// <summary>Resolves metadata for the component currently being emitted with explicit generic arity.</summary>
    public bool TryResolveSelf(string currentNamespace, string componentName, int arity, out ComponentDescriptor descriptor)
    {
        string currentAsm = CurrentAssemblyName ?? string.Empty;
        if (currentAsm.Length > 0)
        {
            for (int i = 0; i < Components.Length; i++)
            {
                ComponentDescriptor c = Components[i];
                if (c.Arity == arity &&
                    string.Equals(c.AssemblyName, currentAsm, StringComparison.Ordinal) &&
                    string.Equals(c.Name, componentName, StringComparison.Ordinal) &&
                    string.Equals(c.Namespace, currentNamespace, StringComparison.Ordinal))
                {
                    descriptor = c;
                    return true;
                }
            }

            descriptor = default;
            return false;
        }

        for (int i = 0; i < Components.Length; i++)
        {
            ComponentDescriptor c = Components[i];
            if (c.Arity == arity &&
                string.Equals(c.Name, componentName, StringComparison.Ordinal) &&
                string.Equals(c.Namespace, currentNamespace, StringComparison.Ordinal))
            {
                descriptor = c;
                return true;
            }
        }

        descriptor = default;
        return false;
    }

    /// <summary>Extracts fragment and style metadata directly from a single document's <c>@code</c> blocks (used as a fallback when no compilation table was supplied).</summary>
    public static ComponentDescriptor ExtractSelfDescriptor(
        RazorDocumentModel doc,
        EquatableArray<string> generatedLocalizationTypes = default)
    {
        var builder = new ComponentBuilder();
        PopulateDocTypeParams(doc, compilation: null, builder);
        ExtractFromCodeBlocks(doc, compilation: null, builder, CancellationToken.None);
        ExtractDiFromDocument(doc, compilation: null, builder, CancellationToken.None, generatedLocalizationTypes);
        return builder.Build(string.Empty, doc.Namespace, doc.ComponentName);
    }

    /// <summary>Builds a value-equatable <see cref="ComponentMetadataTable"/> from a Roslyn <see cref="Compilation"/> and parsed peer <c>.ravia</c> documents.</summary>
    public static ComponentMetadataTable Build(
        Compilation? compilation,
        IReadOnlyList<RazorDocumentModel> peerDocuments,
        CancellationToken cancellationToken = default,
        EquatableArray<string> generatedLocalizationTypes = default)
    {
        string currentAssemblyName = compilation?.Assembly.Name ?? string.Empty;
        var builders = new Dictionary<(string AssemblyName, string Namespace, string Name, int Arity), ComponentBuilder>(16);

        // 1. Collect all peer .ravia component names (always scoped to the current compilation assembly).
        var knownRaviaPartials = new HashSet<(string Namespace, string Name, int Arity)>();
        var peerRaviaInjectOwners = new HashSet<(string Namespace, string Name, int Arity)>();
        var peerDocMap = new Dictionary<(string Namespace, string Name, int Arity), RazorDocumentModel>(peerDocuments.Count);
        for (int i = 0; i < peerDocuments.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RazorDocumentModel doc = peerDocuments[i];
            if (doc.IsImportsFile)
            {
                continue;
            }

            var localKey = (doc.Namespace, doc.ComponentName, doc.TypeParams.Length);
            knownRaviaPartials.Add(localKey);
            peerDocMap[localKey] = doc;
            ComponentBuilder builder = GetOrCreate(builders, (currentAssemblyName, doc.Namespace, doc.ComponentName, doc.TypeParams.Length));
            PopulateDocTypeParams(doc, compilation, builder);
            ExtractFromCodeBlocks(doc, compilation, builder, cancellationToken);
            ExtractDiFromDocument(doc, compilation, builder, cancellationToken, generatedLocalizationTypes);
            if (builder.HasInjectProperties)
            {
                peerRaviaInjectOwners.Add(localKey);
            }
        }

        // 2. Scan Roslyn Compilation symbols (current assembly + all referenced assemblies, including extern aliases).
        KnownMetadataSymbols symbols = default;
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
                symbols = new KnownMetadataSymbols(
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
                ScanCompilationAssemblies(
                    compilation,
                    in symbols,
                    knownRaviaPartials,
                    peerRaviaInjectOwners,
                    builders,
                    cancellationToken);
            }
        }

        // 3. Walk @inherits base classes (peer .ravia or C# symbols) with cycle & validity checks.
        for (int i = 0; i < peerDocuments.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RazorDocumentModel doc = peerDocuments[i];
            if (doc.IsImportsFile || doc.Inherits is null)
            {
                continue;
            }

            ComponentBuilder builder = GetOrCreate(builders, (currentAssemblyName, doc.Namespace, doc.ComponentName, doc.TypeParams.Length));
            ResolveAndWalkInheritsBase(
                doc,
                compilation,
                in symbols,
                peerDocMap,
                knownRaviaPartials,
                peerRaviaInjectOwners,
                builder,
                cancellationToken);
        }

        if (builders.Count == 0)
        {
            return currentAssemblyName.Length == 0
                ? Empty
                : new ComponentMetadataTable(EquatableArray<ComponentDescriptor>.Empty, currentAssemblyName);
        }

        var list = new List<ComponentDescriptor>(builders.Count);
        foreach (KeyValuePair<(string AssemblyName, string Namespace, string Name, int Arity), ComponentBuilder> kvp in builders)
        {
            list.Add(kvp.Value.Build(kvp.Key.AssemblyName, kvp.Key.Namespace, kvp.Key.Name));
        }

        list.Sort(static (a, b) =>
        {
            int cmp = StringComparer.Ordinal.Compare(a.AssemblyName, b.AssemblyName);
            if (cmp != 0) return cmp;
            cmp = StringComparer.Ordinal.Compare(a.Namespace, b.Namespace);
            if (cmp != 0) return cmp;
            cmp = StringComparer.Ordinal.Compare(a.Name, b.Name);
            return cmp != 0 ? cmp : a.Arity.CompareTo(b.Arity);
        });

        return new ComponentMetadataTable(EquatableArray<ComponentDescriptor>.FromList(list), currentAssemblyName);
    }

    private static void PopulateDocTypeParams(RazorDocumentModel doc, Compilation? compilation, ComponentBuilder builder)
    {
        if (doc.TypeParams.IsEmpty)
        {
            return;
        }

        var list = new List<ComponentTypeParamDescriptor>(doc.TypeParams.Length);
        for (int i = 0; i < doc.TypeParams.Length; i++)
        {
            string? resolvedClause = ResolveConstraintClauseTypes(doc.TypeParams[i].ConstraintClause, doc, compilation);
            list.Add(new ComponentTypeParamDescriptor(doc.TypeParams[i].Name, resolvedClause));
        }

        builder.SetTypeParameters(list);
    }

    private static void ScanNamespace(
        INamespaceSymbol ns,
        Compilation compilation,
        in KnownMetadataSymbols symbols,
        HashSet<(string Namespace, string Name, int Arity)> knownRaviaPartials,
        HashSet<(string Namespace, string Name, int Arity)> peerRaviaInjectOwners,
        Dictionary<(string AssemblyName, string Namespace, string Name, int Arity), ComponentBuilder> builders,
        bool isExternAliasOnly,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        foreach (INamedTypeSymbol type in ns.GetTypeMembers())
        {
            ScanType(type, compilation, in symbols, knownRaviaPartials, peerRaviaInjectOwners, builders, isExternAliasOnly, ct);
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

            ScanNamespace(childNs, compilation, in symbols, knownRaviaPartials, peerRaviaInjectOwners, builders, isExternAliasOnly, ct);
        }
    }

    private static void ScanType(
        INamedTypeSymbol type,
        Compilation compilation,
        in KnownMetadataSymbols symbols,
        HashSet<(string Namespace, string Name, int Arity)> knownRaviaPartials,
        HashSet<(string Namespace, string Name, int Arity)> peerRaviaInjectOwners,
        Dictionary<(string AssemblyName, string Namespace, string Name, int Arity), ComponentBuilder> builders,
        bool isExternAliasOnly,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (type.TypeKind != TypeKind.Class)
        {
            return;
        }

        string nsName = type.ContainingNamespace is { IsGlobalNamespace: false } cns
            ? cns.ToDisplayString()
            : string.Empty;
        bool isCurrentAssembly = SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly);
        if (!isCurrentAssembly && !compilation.IsSymbolAccessibleWithin(type, compilation.Assembly))
        {
            return;
        }

        var localKey = (nsName, type.Name, type.Arity);
        bool isComponent = InheritsFrom(type, symbols.RaviaComponent) ||
            (isCurrentAssembly && knownRaviaPartials.Contains(localKey));
        if (!isComponent)
        {
            return;
        }

        string asmName = type.ContainingAssembly.Name;
        ComponentBuilder builder = GetOrCreate(builders, (asmName, nsName, type.Name, type.Arity));
        if (isExternAliasOnly)
        {
            builder.IsExternAliasOnly = true;
        }
        if (type.Arity > 0)
        {
            var tps = new List<ComponentTypeParamDescriptor>(type.Arity);
            for (int i = 0; i < type.TypeParameters.Length; i++)
            {
                ITypeParameterSymbol tp = type.TypeParameters[i];
                tps.Add(new ComponentTypeParamDescriptor(tp.Name, FormatTypeParameterConstraintClause(tp)));
            }

            builder.SetTypeParameters(tps);
        }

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
            ExtractParametersFromTypeSymbol(cur, in symbols, builder);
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

            string wrapped = FormatProbeClassHeader("__RaviaProbe", doc.TypeParams) + " {\n" + code + "\n}";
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
                string paramTemplate = ResolveTypeSyntaxWithTypeParams(prop.Type, doc, compilation);
                builder.AddGenericParameter(new ComponentGenericParamDescriptor(propName, paramTemplate), preferExisting: true);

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
                else if (TryExtractGenericRenderFragmentArg(propType, out TypeSyntax? ctxTypeSyntax) && ctxTypeSyntax is not null)
                {
                    string resolvedType = ResolveTypeSyntaxWithTypeParams(ctxTypeSyntax, doc, compilation);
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
        if (IsDeclaredTypeParameter(rawTypeName, doc))
        {
            return rawTypeName.Trim();
        }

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

    private static bool TryExtractGenericRenderFragmentArg(TypeSyntax typeSyntax, out TypeSyntax? argType)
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
            argType = generic.TypeArgumentList.Arguments[0];
            return true;
        }

        argType = null;
        return false;
    }

    private static ComponentBuilder GetOrCreate(
        Dictionary<(string AssemblyName, string Namespace, string Name, int Arity), ComponentBuilder> builders,
        (string AssemblyName, string Namespace, string Name, int Arity) key)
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
        public bool IsExternAliasOnly;

        public void AddFragment(FragmentSlotDescriptor slot, bool preferExisting)
        {
            if (!preferExisting || !_fragments.ContainsKey(slot.Name))
            {
                _fragments[slot.Name] = slot;
            }
        }

        public ComponentDescriptor Build(string assemblyName, string ns, string name)
        {
            var frags = new List<FragmentSlotDescriptor>(_fragments.Count);
            foreach (FragmentSlotDescriptor s in _fragments.Values)
            {
                frags.Add(s);
            }

            frags.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));
            return BuildWithM4(assemblyName, ns, name, frags);
        }
    }
}
