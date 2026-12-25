using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ravia.Compiler.Parsing;

internal readonly partial struct ComponentMetadataTable
{
    private struct CollapsedArityMatch
    {
        public ComponentDescriptor Primary;
        public List<ComponentDescriptor>? AllCandidates;
        public bool IsCrossAssemblyAmbiguous;

        public CollapsedArityMatch(ComponentDescriptor primary)
        {
            Primary = primary;
            AllCandidates = null;
            IsCrossAssemblyAmbiguous = false;
        }
    }

    private static void ScanCompilationAssemblies(
        Compilation compilation,
        in KnownMetadataSymbols symbols,
        HashSet<(string Namespace, string Name, int Arity)> knownRaviaPartials,
        HashSet<(string Namespace, string Name, int Arity)> peerRaviaInjectOwners,
        Dictionary<(string AssemblyName, string Namespace, string Name, int Arity), ComponentBuilder> builders,
        CancellationToken cancellationToken)
    {
        HashSet<IAssemblySymbol> globalReferencedAssemblies = CollectGloballyVisibleReferencedAssemblies(compilation);
        var scannedAssemblies = new HashSet<IAssemblySymbol>(SymbolEqualityComparer.Default)
        {
            compilation.Assembly,
        };
        ScanNamespace(
            compilation.Assembly.GlobalNamespace,
            compilation,
            in symbols,
            knownRaviaPartials,
            peerRaviaInjectOwners,
            builders,
            isExternAliasOnly: false,
            cancellationToken);
        foreach (IAssemblySymbol refAsm in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            if (!scannedAssemblies.Add(refAsm))
            {
                continue;
            }

            ScanNamespace(
                refAsm.GlobalNamespace,
                compilation,
                in symbols,
                knownRaviaPartials,
                peerRaviaInjectOwners,
                builders,
                isExternAliasOnly: !globalReferencedAssemblies.Contains(refAsm),
                cancellationToken);
        }
    }

    private static HashSet<IAssemblySymbol> CollectGloballyVisibleReferencedAssemblies(Compilation compilation)
    {
        var globalAssemblies = new HashSet<IAssemblySymbol>(SymbolEqualityComparer.Default);
        foreach (MetadataReference reference in compilation.References)
        {
            bool isGlobal = reference.Properties.Aliases.IsEmpty;
            if (!isGlobal)
            {
                for (int i = 0; i < reference.Properties.Aliases.Length; i++)
                {
                    if (string.Equals(
                            reference.Properties.Aliases[i],
                            MetadataReferenceProperties.GlobalAlias,
                            StringComparison.Ordinal))
                    {
                        isGlobal = true;
                        break;
                    }
                }
            }

            if (isGlobal && compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol asm)
            {
                globalAssemblies.Add(asm);
            }
        }

        return globalAssemblies;
    }

    private bool TryFindBestOverload(
        string ns,
        string name,
        IReadOnlyCollection<string>? passedAttrs,
        out ComponentDescriptor descriptor,
        out bool isAmbiguousGeneric,
        out bool isCrossAssemblyAmbiguous)
    {
        isAmbiguousGeneric = false;
        isCrossAssemblyAmbiguous = false;
        List<ComponentDescriptor>? rawMatches = null;
        for (int i = 0; i < Components.Length; i++)
        {
            ComponentDescriptor c = Components[i];
            if (c.IsExternAliasOnly)
            {
                continue;
            }

            if (string.Equals(c.Name, name, StringComparison.Ordinal) &&
                string.Equals(c.Namespace, ns, StringComparison.Ordinal))
            {
                rawMatches ??= new List<ComponentDescriptor>(2);
                rawMatches.Add(c);
            }
        }

        if (rawMatches is null || rawMatches.Count == 0)
        {
            descriptor = default;
            return false;
        }

        string currentAsm = CurrentAssemblyName ?? string.Empty;
        var matches = new List<CollapsedArityMatch>(rawMatches.Count);
        for (int i = 0; i < rawMatches.Count; i++)
        {
            ComponentDescriptor candidate = rawMatches[i];
            int existingIdx = -1;
            for (int j = 0; j < matches.Count; j++)
            {
                if (matches[j].Primary.Arity == candidate.Arity)
                {
                    existingIdx = j;
                    break;
                }
            }

            if (existingIdx < 0)
            {
                matches.Add(new CollapsedArityMatch(candidate));
                continue;
            }

            CollapsedArityMatch existing = matches[existingIdx];
            bool existingIsCurrent = currentAsm.Length > 0 &&
                string.Equals(existing.Primary.AssemblyName, currentAsm, StringComparison.Ordinal);
            bool candidateIsCurrent = currentAsm.Length > 0 &&
                string.Equals(candidate.AssemblyName, currentAsm, StringComparison.Ordinal);
            if (candidateIsCurrent && !existingIsCurrent)
            {
                matches[existingIdx] = new CollapsedArityMatch(candidate);
            }
            else if (!existingIsCurrent &&
                     !string.Equals(existing.Primary.AssemblyName, candidate.AssemblyName, StringComparison.Ordinal))
            {
                existing.AllCandidates ??= new List<ComponentDescriptor>(2) { existing.Primary };
                existing.AllCandidates.Add(candidate);
                existing.IsCrossAssemblyAmbiguous = true;
                matches[existingIdx] = existing;
            }
        }

        if (matches.Count == 1)
        {
            if (matches[0].IsCrossAssemblyAmbiguous)
            {
                isCrossAssemblyAmbiguous = true;
                descriptor = default;
                return false;
            }

            descriptor = matches[0].Primary;
            return true;
        }

        // 1. Explicit T* type-argument attributes match generic overloads first.
        if (passedAttrs is not null && passedAttrs.Count > 0)
        {
            int bestTypeParamMatches = 0;
            int bestIdx = -1;
            int tieCount = 0;
            for (int i = 0; i < matches.Count; i++)
            {
                int tpCount = CountMatchedTypeParamsForBucket(matches[i], passedAttrs);
                if (tpCount > bestTypeParamMatches)
                {
                    bestTypeParamMatches = tpCount;
                    bestIdx = i;
                    tieCount = 1;
                }
                else if (tpCount > 0 && tpCount == bestTypeParamMatches)
                {
                    tieCount++;
                }
            }

            if (bestTypeParamMatches > 0)
            {
                if (tieCount == 1)
                {
                    if (matches[bestIdx].IsCrossAssemblyAmbiguous)
                    {
                        isCrossAssemblyAmbiguous = true;
                        descriptor = default;
                        return false;
                    }

                    descriptor = matches[bestIdx].Primary;
                    return true;
                }

                isAmbiguousGeneric = true;
                descriptor = default;
                return false;
            }
        }

        // 2. If Arity == 0 exists, prefer it unless a passed attribute matches a [Parameter] only on a generic overload.
        int nonGenericIdx = -1;
        for (int i = 0; i < matches.Count; i++)
        {
            if (matches[i].Primary.Arity == 0)
            {
                nonGenericIdx = i;
                break;
            }
        }

        if (nonGenericIdx >= 0)
        {
            if (passedAttrs is not null && passedAttrs.Count > 0)
            {
                CollapsedArityMatch nonGenericBucket = matches[nonGenericIdx];
                int genericOnlyMatchIdx = -1;
                int genericOnlyTie = 0;
                for (int i = 0; i < matches.Count; i++)
                {
                    if (i == nonGenericIdx) continue;
                    if (HasGenericOnlyParameterMatchForBucket(matches[i], nonGenericBucket, passedAttrs))
                    {
                        genericOnlyMatchIdx = i;
                        genericOnlyTie++;
                    }
                }

                if (genericOnlyTie == 1)
                {
                    if (matches[genericOnlyMatchIdx].IsCrossAssemblyAmbiguous)
                    {
                        isCrossAssemblyAmbiguous = true;
                        descriptor = default;
                        return false;
                    }

                    descriptor = matches[genericOnlyMatchIdx].Primary;
                    return true;
                }

                if (genericOnlyTie > 1)
                {
                    isAmbiguousGeneric = true;
                    descriptor = default;
                    return false;
                }
            }

            if (matches[nonGenericIdx].IsCrossAssemblyAmbiguous)
            {
                isCrossAssemblyAmbiguous = true;
                descriptor = default;
                return false;
            }

            descriptor = matches[nonGenericIdx].Primary;
            return true;
        }

        // 3. Multiple generic arities with no disambiguating T* attrs.
        isAmbiguousGeneric = true;
        descriptor = default;
        return false;
    }

    private static int CountMatchedTypeParamsForBucket(in CollapsedArityMatch bucket, IReadOnlyCollection<string> passedAttrs)
    {
        if (!bucket.IsCrossAssemblyAmbiguous || bucket.AllCandidates is null)
        {
            return CountMatchedTypeParams(bucket.Primary, passedAttrs);
        }

        int max = 0;
        for (int i = 0; i < bucket.AllCandidates.Count; i++)
        {
            int c = CountMatchedTypeParams(bucket.AllCandidates[i], passedAttrs);
            if (c > max)
            {
                max = c;
            }
        }

        return max;
    }

    private static int CountMatchedTypeParams(ComponentDescriptor desc, IReadOnlyCollection<string> passedAttrs)
    {
        int count = 0;
        for (int i = 0; i < desc.TypeParameters.Length; i++)
        {
            if (passedAttrs.Contains(desc.TypeParameters[i].Name))
            {
                count++;
            }
        }

        return count;
    }

    private static bool BucketHasGenericParameter(in CollapsedArityMatch bucket, string propName)
    {
        if (!bucket.IsCrossAssemblyAmbiguous || bucket.AllCandidates is null)
        {
            return bucket.Primary.TryGetGenericParameter(propName, out _);
        }

        for (int i = 0; i < bucket.AllCandidates.Count; i++)
        {
            if (bucket.AllCandidates[i].TryGetGenericParameter(propName, out _))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasGenericOnlyParameterMatchForBucket(
        in CollapsedArityMatch genericBucket,
        in CollapsedArityMatch nonGenericBucket,
        IReadOnlyCollection<string> passedAttrs)
    {
        foreach (string attr in passedAttrs)
        {
            string propName = attr.StartsWith("@bind-", StringComparison.Ordinal)
                ? attr.Substring("@bind-".Length)
                : attr;
            if (BucketHasGenericParameter(in genericBucket, propName) &&
                !BucketHasGenericParameter(in nonGenericBucket, propName))
            {
                return true;
            }
        }

        return false;
    }

    private static void ExtractParametersFromTypeSymbol(
        INamedTypeSymbol cur,
        in KnownMetadataSymbols symbols,
        ComponentBuilder builder)
    {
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

            string fullTemplate = prop.Type.ToDisplayString(FullyQualifiedWithNullability);
            builder.AddGenericParameter(new ComponentGenericParamDescriptor(prop.Name, fullTemplate), preferExisting: false);

            ITypeSymbol propType = prop.Type;
            if (propType is INamedTypeSymbol nullable &&
                nullable.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
                nullable.TypeArguments.Length == 1)
            {
                propType = nullable.TypeArguments[0];
            }

            RecordStyleSelectorParameterFromSymbol(prop.Name, propType, in symbols, builder);
            if (string.Equals(prop.Name, "Style", StringComparison.Ordinal) &&
                symbols.StyleOverride is not null &&
                SymbolEqualityComparer.Default.Equals(propType, symbols.StyleOverride))
            {
                builder.HasStyleOverrideParameter = true;
            }
            else if (string.Equals(prop.Name, "PublicClass", StringComparison.Ordinal) &&
                     symbols.StyleClassId is not null &&
                     SymbolEqualityComparer.Default.Equals(propType, symbols.StyleClassId))
            {
                builder.HasStylePublicClassParameter = true;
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

    private static void ResolveAndWalkInheritsBase(
        RazorDocumentModel doc,
        Compilation? compilation,
        in KnownMetadataSymbols symbols,
        IReadOnlyDictionary<(string Namespace, string Name, int Arity), RazorDocumentModel> peerDocMap,
        HashSet<(string Namespace, string Name, int Arity)> knownRaviaPartials,
        HashSet<(string Namespace, string Name, int Arity)> peerRaviaInjectOwners,
        ComponentBuilder builder,
        CancellationToken ct)
    {
        if (doc.Inherits is null)
        {
            return;
        }

        string currentAsm = compilation?.Assembly.Name ?? string.Empty;
        var visited = new HashSet<(string AssemblyName, string Namespace, string Name, int Arity)>
        {
            (currentAsm, doc.Namespace, doc.ComponentName, doc.TypeParams.Length),
        };
        WalkInheritsChain(
            doc,
            doc.Inherits.BaseTypeName,
            typeArgSubstitution: null,
            compilation,
            in symbols,
            peerDocMap,
            knownRaviaPartials,
            peerRaviaInjectOwners,
            builder,
            visited,
            ct);
    }

    private static void WalkInheritsChain(
        RazorDocumentModel currentDoc,
        string baseTypeExpr,
        IReadOnlyDictionary<string, string>? typeArgSubstitution,
        Compilation? compilation,
        in KnownMetadataSymbols symbols,
        IReadOnlyDictionary<(string Namespace, string Name, int Arity), RazorDocumentModel> peerDocMap,
        HashSet<(string Namespace, string Name, int Arity)> knownRaviaPartials,
        HashSet<(string Namespace, string Name, int Arity)> peerRaviaInjectOwners,
        ComponentBuilder builder,
        HashSet<(string AssemblyName, string Namespace, string Name, int Arity)> visited,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string effectiveExpr = typeArgSubstitution is not null
            ? SubstituteTypeParameters(baseTypeExpr, typeArgSubstitution)
            : baseTypeExpr;

        if (!TryParseBaseTypeNameAndArgs(effectiveExpr, currentDoc, compilation, out string baseSimpleOrQual, out List<string> typeArgs))
        {
            return;
        }

        if (IsSimpleOrQualifiedType(baseSimpleOrQual, "RaviaComponent") && typeArgs.Count == 0)
        {
            return;
        }

        builder.HasCustomBaseClass = true;
        int arity = typeArgs.Count;
        string currentAsm = compilation?.Assembly.Name ?? string.Empty;

        // 1. Check peer .ravia base document first (supports .ravia -> .ravia @inherits chains & cycle detection).
        if (TryResolvePeerDoc(baseSimpleOrQual, arity, currentDoc, peerDocMap, out RazorDocumentModel? peerBase) &&
            peerBase is not null)
        {
            var peerKey = (peerBase.Namespace, peerBase.ComponentName, peerBase.TypeParams.Length);
            if (!visited.Add((currentAsm, peerBase.Namespace, peerBase.ComponentName, peerBase.TypeParams.Length)))
            {
                builder.InheritsError ??= $"circular '@inherits' inheritance chain involving '{peerBase.ComponentName}'";
                return;
            }

            Dictionary<string, string>? nextMap = BuildTypeParamSubstitutionMap(peerBase.TypeParams, typeArgs);
            var tempBuilder = new ComponentBuilder();
            ExtractFromCodeBlocks(peerBase, compilation, tempBuilder, ct);
            ExtractDiFromDocument(peerBase, compilation, tempBuilder, ct, symbols.GeneratedLocalizationTypes);
            if (tempBuilder.HasInjectProperties || peerRaviaInjectOwners.Contains(peerKey))
            {
                builder.HasBaseInjectServicesOverride = true;
            }

            if (tempBuilder.IsScoped)
            {
                builder.IsScoped = true;
            }

            MergeInheritedBuilderInto(tempBuilder, nextMap, builder, sourceIsRaviaComponent: true);

            if (peerBase.Inherits is not null)
            {
                WalkInheritsChain(
                    peerBase,
                    peerBase.Inherits.BaseTypeName,
                    nextMap,
                    compilation,
                    in symbols,
                    peerDocMap,
                    knownRaviaPartials,
                    peerRaviaInjectOwners,
                    builder,
                    visited,
                    ct);
            }

            if (compilation is not null && symbols.RaviaComponent is not null)
            {
                string peerMeta = string.IsNullOrEmpty(peerBase.Namespace)
                    ? peerBase.ComponentName
                    : peerBase.Namespace + "." + peerBase.ComponentName;
                if (arity > 0) peerMeta += "`" + arity;
                INamedTypeSymbol? peerSym = compilation.Assembly.GetTypeByMetadataName(peerMeta);
                if (peerSym is not null)
                {
                    WalkSymbolBaseHierarchy(peerSym, typeArgs, compilation, in symbols, knownRaviaPartials, peerRaviaInjectOwners, builder, ct);
                }
            }

            return;
        }

        // 2. Resolve C# base type from Compilation.
        if (compilation is null || symbols.RaviaComponent is null)
        {
            return;
        }

        string lookupMeta = arity > 0 ? baseSimpleOrQual + "`" + arity : baseSimpleOrQual;
        if (lookupMeta.StartsWith("global::", StringComparison.Ordinal))
        {
            lookupMeta = lookupMeta.Substring("global::".Length);
        }

        INamedTypeSymbol? baseSym = ResolveMetadataTypeByName(lookupMeta, currentDoc, compilation);
        if (baseSym is null)
        {
            return;
        }

        string baseAsm = baseSym.ContainingAssembly?.Name ?? string.Empty;
        string baseNs = baseSym.ContainingNamespace is { IsGlobalNamespace: false } bns
            ? bns.ToDisplayString()
            : string.Empty;
        if (!visited.Add((baseAsm, baseNs, baseSym.Name, baseSym.Arity)))
        {
            builder.InheritsError ??= $"circular '@inherits' inheritance chain involving '{baseSym.Name}'";
            return;
        }

        if (baseSym.TypeKind != TypeKind.Class)
        {
            builder.InheritsError ??= $"base type '{baseTypeExpr}' must be a class inheriting from 'Ravia.RaviaComponent' (found {baseSym.TypeKind.ToString().ToLowerInvariant()})";
            return;
        }

        if (baseSym.IsStatic)
        {
            builder.InheritsError ??= $"base type '{baseTypeExpr}' is static and cannot be inherited";
            return;
        }

        if (baseSym.IsSealed)
        {
            builder.InheritsError ??= $"base type '{baseTypeExpr}' is sealed and cannot be inherited";
            return;
        }

        bool isRaviaBase = SymbolEqualityComparer.Default.Equals(baseSym, symbols.RaviaComponent) ||
            InheritsFrom(baseSym, symbols.RaviaComponent);
        if (!isRaviaBase)
        {
            builder.InheritsError ??= $"base type '{baseTypeExpr}' does not inherit from 'Ravia.RaviaComponent'";
            return;
        }

        WalkSymbolBaseHierarchy(baseSym, typeArgs, compilation, in symbols, knownRaviaPartials, peerRaviaInjectOwners, builder, ct);
    }

    private static void WalkSymbolBaseHierarchy(
        INamedTypeSymbol baseSym,
        List<string> typeArgs,
        Compilation compilation,
        in KnownMetadataSymbols symbols,
        HashSet<(string Namespace, string Name, int Arity)> knownRaviaPartials,
        HashSet<(string Namespace, string Name, int Arity)> peerRaviaInjectOwners,
        ComponentBuilder builder,
        CancellationToken ct)
    {
        Dictionary<string, string>? subMap = null;
        if (baseSym.Arity > 0 && baseSym.Arity == typeArgs.Count)
        {
            subMap = new Dictionary<string, string>(baseSym.Arity, StringComparer.Ordinal);
            for (int i = 0; i < baseSym.Arity; i++)
            {
                subMap[baseSym.TypeParameters[i].Name] = typeArgs[i];
            }
        }

        var tempBuilder = new ComponentBuilder();
        ExtractDiFromTypeSymbol(baseSym, compilation, in symbols, knownRaviaPartials, peerRaviaInjectOwners, tempBuilder, isInheritedBaseWalk: true);
        if (tempBuilder.IsScoped)
        {
            builder.IsScoped = true;
        }

        if (tempBuilder.HasBaseInjectServicesOverride || DeclaresInjectServicesOverride(baseSym))
        {
            builder.HasBaseInjectServicesOverride = true;
        }

        for (INamedTypeSymbol? cur = baseSym; cur is not null && !SymbolEqualityComparer.Default.Equals(cur, symbols.RaviaComponent); cur = cur.BaseType)
        {
            ct.ThrowIfCancellationRequested();
            ExtractM4TypeMembers(cur, isSelfType: false, in symbols, tempBuilder);
            ExtractParametersFromTypeSymbol(cur, in symbols, tempBuilder);
        }

        MergeInheritedBuilderInto(tempBuilder, subMap, builder, sourceIsRaviaComponent: false);
    }

    private static bool TryParseBaseTypeNameAndArgs(
        string baseTypeExpr,
        RazorDocumentModel doc,
        Compilation? compilation,
        out string typeName,
        out List<string> typeArgs)
    {
        typeName = string.Empty;
        typeArgs = new List<string>(2);
        TypeSyntax parsed = SyntaxFactory.ParseTypeName(baseTypeExpr);
        if (parsed is GenericNameSyntax g)
        {
            typeName = g.Identifier.ValueText;
            for (int i = 0; i < g.TypeArgumentList.Arguments.Count; i++)
            {
                typeArgs.Add(ResolveTypeSyntaxWithTypeParams(g.TypeArgumentList.Arguments[i], doc, compilation));
            }

            return true;
        }

        if (parsed is QualifiedNameSyntax { Right: GenericNameSyntax qg } q)
        {
            typeName = q.Left.ToString().Trim() + "." + qg.Identifier.ValueText;
            for (int i = 0; i < qg.TypeArgumentList.Arguments.Count; i++)
            {
                typeArgs.Add(ResolveTypeSyntaxWithTypeParams(qg.TypeArgumentList.Arguments[i], doc, compilation));
            }

            return true;
        }

        if (parsed is AliasQualifiedNameSyntax { Name: GenericNameSyntax ag } a)
        {
            typeName = a.Alias.Identifier.ValueText + "::" + ag.Identifier.ValueText;
            for (int i = 0; i < ag.TypeArgumentList.Arguments.Count; i++)
            {
                typeArgs.Add(ResolveTypeSyntaxWithTypeParams(ag.TypeArgumentList.Arguments[i], doc, compilation));
            }

            return true;
        }

        string trimmed = baseTypeExpr.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        typeName = trimmed;
        return true;
    }

    private static bool TryResolvePeerDoc(
        string baseTypeName,
        int arity,
        RazorDocumentModel currentDoc,
        IReadOnlyDictionary<(string Namespace, string Name, int Arity), RazorDocumentModel> peerDocMap,
        out RazorDocumentModel? resolved)
    {
        string name = baseTypeName.StartsWith("global::", StringComparison.Ordinal)
            ? baseTypeName.Substring("global::".Length)
            : baseTypeName;

        int lastDot = name.LastIndexOf('.');
        if (lastDot > 0)
        {
            string ns = name.Substring(0, lastDot);
            string simple = name.Substring(lastDot + 1);
            return peerDocMap.TryGetValue((ns, simple, arity), out resolved);
        }

        string nsProbe = currentDoc.Namespace;
        while (!string.IsNullOrEmpty(nsProbe))
        {
            if (peerDocMap.TryGetValue((nsProbe, name, arity), out resolved))
            {
                return true;
            }

            int dot = nsProbe.LastIndexOf('.');
            nsProbe = dot > 0 ? nsProbe.Substring(0, dot) : string.Empty;
        }

        for (int i = 0; i < currentDoc.Usings.Length; i++)
        {
            string u = currentDoc.Usings[i];
            if (u.StartsWith("global::", StringComparison.Ordinal))
            {
                u = u.Substring("global::".Length);
            }

            if (peerDocMap.TryGetValue((u, name, arity), out resolved))
            {
                return true;
            }
        }

        if (peerDocMap.TryGetValue((string.Empty, name, arity), out resolved))
        {
            return true;
        }

        resolved = null;
        return false;
    }

    private static Dictionary<string, string>? BuildTypeParamSubstitutionMap(
        EquatableArray<RazorTypeParamDirective> formalParams,
        List<string> actualArgs)
    {
        if (formalParams.IsEmpty || formalParams.Length != actualArgs.Count)
        {
            return null;
        }

        var map = new Dictionary<string, string>(formalParams.Length, StringComparer.Ordinal);
        for (int i = 0; i < formalParams.Length; i++)
        {
            map[formalParams[i].Name] = actualArgs[i];
        }

        return map;
    }

    private static void MergeInheritedBuilderInto(
        ComponentBuilder source,
        IReadOnlyDictionary<string, string>? subMap,
        ComponentBuilder target,
        bool sourceIsRaviaComponent)
    {
        string Sub(string t) => subMap is null ? t : SubstituteTypeParameters(t, subMap);

        if (source.HasStyleOverrideParameter) target.HasStyleOverrideParameter = true;
        if (source.HasStylePublicClassParameter) target.HasStylePublicClassParameter = true;
        if (source.HasStyleVariantParameter) target.HasStyleVariantParameter = true;
        if (source.HasVariantAsStyleVariantParameter) target.HasVariantAsStyleVariantParameter = true;
        if (source.HasNonStyleVariantParameter) target.HasNonStyleVariantParameter = true;
        if (source.HasUnstyledParameter) target.HasUnstyledParameter = true;
        if (source.HasInheritedCascadingParameters || (sourceIsRaviaComponent && source.HasAnyCascadingParameters))
        {
            target.HasInheritedCascadingParameters = true;
        }

        source.CopyInheritedMembersTo(target, Sub, copyCascadingParams: !sourceIsRaviaComponent);
    }

    private static string FormatDefaultValueLiteral(IParameterSymbol param)
    {
        string typeName = param.Type.ToDisplayString(FullyQualifiedWithNullability);
        object? val = param.ExplicitDefaultValue;
        if (val is null)
        {
            return $"default({typeName})";
        }

        ITypeSymbol underlying = UnwrapNullable(param.Type);
        if (underlying.TypeKind == TypeKind.Enum)
        {
            string enumType = underlying.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            string rawNum = Convert.ToString(val, CultureInfo.InvariantCulture) ?? "0";
            return $"({enumType})({rawNum})";
        }

        return val switch
        {
            bool b => b ? "true" : "false",
            string s => SymbolDisplay.FormatLiteral(s, quote: true),
            char c => SymbolDisplay.FormatLiteral(c, quote: true),
            float f => float.IsNaN(f) ? "float.NaN"
                : float.IsPositiveInfinity(f) ? "float.PositiveInfinity"
                : float.IsNegativeInfinity(f) ? "float.NegativeInfinity"
                : f.ToString("R", CultureInfo.InvariantCulture) + "f",
            double d => double.IsNaN(d) ? "double.NaN"
                : double.IsPositiveInfinity(d) ? "double.PositiveInfinity"
                : double.IsNegativeInfinity(d) ? "double.NegativeInfinity"
                : d.ToString("R", CultureInfo.InvariantCulture) + "d",
            decimal m => m.ToString(CultureInfo.InvariantCulture) + "m",
            long l => l.ToString(CultureInfo.InvariantCulture) + "L",
            ulong ul => ul.ToString(CultureInfo.InvariantCulture) + "UL",
            uint ui => ui.ToString(CultureInfo.InvariantCulture) + "u",
            byte by => "(byte)" + by.ToString(CultureInfo.InvariantCulture),
            sbyte sb => "(sbyte)" + sb.ToString(CultureInfo.InvariantCulture),
            short sh => "(short)" + sh.ToString(CultureInfo.InvariantCulture),
            ushort us => "(ushort)" + us.ToString(CultureInfo.InvariantCulture),
            int i => i.ToString(CultureInfo.InvariantCulture),
            _ => $"default({typeName})",
        };
    }

    private static string? ResolveConstraintClauseTypes(
        string? constraintClause,
        RazorDocumentModel doc,
        Compilation? compilation)
    {
        if (string.IsNullOrWhiteSpace(constraintClause) || compilation is null)
        {
            return constraintClause;
        }

        int colonIdx = constraintClause!.IndexOf(':');
        if (colonIdx < 0)
        {
            return constraintClause;
        }

        string header = constraintClause.Substring(0, colonIdx + 1);
        string body = constraintClause.Substring(colonIdx + 1);
        List<string> items = SplitTopLevelComma(body);
        if (items.Count == 0)
        {
            return constraintClause;
        }

        var sb = new StringBuilder(constraintClause.Length + 32);
        sb.Append(header).Append(' ');
        for (int i = 0; i < items.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            string item = items[i].Trim();
            if (item is "class" or "class?" or "struct" or "notnull" or "unmanaged" or "default" or "new()" ||
                item.StartsWith("new(", StringComparison.Ordinal))
            {
                sb.Append(item);
                continue;
            }

            TypeSyntax parsed = SyntaxFactory.ParseTypeName(item);
            sb.Append(ResolveTypeSyntaxWithTypeParams(parsed, doc, compilation));
        }

        return sb.ToString();
    }

    private static List<string> SplitTopLevelComma(string text)
    {
        var result = new List<string>(3);
        int depth = 0;
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '<' or '(' or '[') depth++;
            else if (c is '>' or ')' or ']') depth--;
            else if (c == ',' && depth == 0)
            {
                string part = text.Substring(start, i - start).Trim();
                if (part.Length > 0) result.Add(part);
                start = i + 1;
            }
        }

        string tail = text.Substring(start).Trim();
        if (tail.Length > 0) result.Add(tail);
        return result;
    }
}
