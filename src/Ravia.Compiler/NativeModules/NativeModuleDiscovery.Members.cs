using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.NativeModules;

internal static partial class NativeModuleDiscovery
{
    private static void AddDualAttributedFallback(
        INamedTypeSymbol ownerType,
        IMethodSymbol method,
        string reason,
        List<NativeMethodModel> methods,
        List<EventGroupBuilder> eventGroups)
    {
        string access = GetAccessibilityKeyword(method.DeclaredAccessibility);
        if (access.Length == 0)
        {
            access = "private";
        }

        string fallbackSig = FormatPartialFallbackSignature(ownerType, method);
        if (IsEventSubscriptionReturnType(ownerType, method.ReturnType))
        {
            var group = new EventGroupBuilder(
                method.Name,
                new List<NativeParameterModel>(),
                new List<NativeTypeModel>(),
                new List<string>(),
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                isValid: false);
            group.Overloads.Add(new NativeEventOverloadModel(
                AccessibilityKeyword: access,
                IsPartial: true,
                IsGenericState: method.TypeParameters.Length == 1,
                StateTypeParameterName: method.TypeParameters.Length == 1 ? method.TypeParameters[0].Name : null,
                StateParameterName: null,
                CallbackParameterName: "onEvent",
                LeadingParameters: EquatableArray<NativeParameterModel>.Empty,
                IsValid: false,
                ErrorFallbackMessage: reason,
                ErrorFallbackSignature: fallbackSig));
            eventGroups.Add(group);
            return;
        }

        methods.Add(new NativeMethodModel(
            Name: method.Name,
            AccessibilityKeyword: access,
            IsPartial: true,
            IsAsync: false,
            IsValid: false,
            ReturnType: NativeTypeModel.VoidType,
            Parameters: EquatableArray<NativeParameterModel>.Empty,
            HasCancellationToken: false,
            CancellationTokenParamName: null,
            AppleEntryPoint: string.Empty,
            JniMethodName: string.Empty,
            ErrorFallbackMessage: reason,
            ErrorFallbackSignature: fallbackSig));
    }

    private static NativeMethodModel AnalyzeNativeMethod(
        IMethodSymbol method,
        AttributeData attr,
        string moduleName,
        bool targetsAndroid,
        HashSet<string> claimedMemberNames,
        HashSet<string> appleEntryPoints,
        HashSet<string> jniSignatures,
        List<NativeModuleDiagnostic> diagnostics)
    {
        Location loc = GetPrimaryLocation(method);
        bool isPartial = IsDeclaredPartialMethod(method);
        bool hasBody = HasExistingPartialBody(method);
        string extraModifiers = ExtractExtendedPartialModifiers(method);
        bool isValid = true;
        string? fallbackError = null;
        string access = GetAccessibilityKeyword(method.DeclaredAccessibility);
        if (access.Length == 0)
        {
            access = "private";
        }

        if (hasBody)
        {
            const string bodyReason = "cannot already provide a method body; [RaviaNativeMethod] generates the implementation";
            diagnostics.Add(NativeModuleDiagnostic.Create("RAV075", loc, method.Name, bodyReason));
            isValid = false;
            fallbackError = bodyReason;
            isPartial = false;
        }
        else if (method.IsStatic || !isPartial || method.IsGenericMethod)
        {
            string reason = method.IsStatic
                ? "must be an instance (non-static) partial method"
                : method.IsGenericMethod
                    ? "[RaviaNativeMethod] cannot be generic"
                    : "must be declared with the 'partial' modifier";
            diagnostics.Add(NativeModuleDiagnostic.Create("RAV075", loc, method.Name, reason));
            isValid = false;
            fallbackError = reason;
        }

        string? rawEntry = GetNamedString(attr, "EntryPoint");
        string? rawJni = GetNamedString(attr, "JniMethod");
        string entryPoint = string.IsNullOrWhiteSpace(rawEntry)
            ? $"ravia_{ToSnakeCase(moduleName)}_{ToSnakeCase(method.Name)}"
            : rawEntry!.Trim();
        string jniMethod = string.IsNullOrWhiteSpace(rawJni)
            ? ToCamelCase(method.Name)
            : rawJni!.Trim();

        if (!IsValidIdentifier(entryPoint))
        {
            string reason = $"EntryPoint '{entryPoint}' is not a valid C identifier";
            diagnostics.Add(NativeModuleDiagnostic.Create("RAV074", loc, method.Name, reason));
            isValid = false;
            fallbackError ??= reason;
        }

        if (!IsValidJavaIdentifier(jniMethod))
        {
            string reason = $"JniMethod '{jniMethod}' is not a valid Java/Kotlin identifier";
            diagnostics.Add(NativeModuleDiagnostic.Create("RAV074", loc, method.Name, reason));
            isValid = false;
            fallbackError ??= reason;
        }

        // Analyze return type (sync vs ValueTask / ValueTask<T>).
        bool isAsync = false;
        NativeTypeModel returnType;
        ITypeSymbol rawRet = method.ReturnType;
        if (IsTaskType(rawRet))
        {
            string reason = "Task/Task<T> allocates per call; use ValueTask or ValueTask<T> for zero-GC async pooling";
            diagnostics.Add(NativeModuleDiagnostic.Create("RAV072", loc, rawRet.ToDisplayString(), method.Name, reason));
            isValid = false;
            fallbackError ??= reason;
            returnType = new NativeTypeModel(NativeTypeKind.Unsupported, rawRet.ToDisplayString(GlobalTypeFormat), NativeTypeKind.Unsupported, false);
        }
        else if (TryUnwrapValueTask(rawRet, out ITypeSymbol? valueTaskResult))
        {
            isAsync = true;
            if (valueTaskResult is null)
            {
                returnType = NativeTypeModel.VoidType;
            }
            else
            {
                returnType = ClassifyType(valueTaskResult, allowSpan: false, allowVoid: false, targetsAndroid, out string? typeErr);
                if (typeErr is not null)
                {
                    diagnostics.Add(NativeModuleDiagnostic.Create("RAV072", loc, valueTaskResult.ToDisplayString(), method.Name, typeErr));
                    isValid = false;
                    fallbackError ??= typeErr;
                }
            }
        }
        else
        {
            returnType = ClassifyType(rawRet, allowSpan: false, allowVoid: true, targetsAndroid, out string? typeErr);
            if (typeErr is not null)
            {
                diagnostics.Add(NativeModuleDiagnostic.Create("RAV072", loc, rawRet.ToDisplayString(), method.Name, typeErr));
                isValid = false;
                fallbackError ??= typeErr;
            }
        }

        // Analyze parameters.
        var parameters = new List<NativeParameterModel>(method.Parameters.Length);
        bool hasCt = false;
        string? ctName = null;
        for (int p = 0; p < method.Parameters.Length; p++)
        {
            IParameterSymbol param = method.Parameters[p];
            if (param.RefKind != RefKind.None || param.IsParams)
            {
                string reason = "parameter modifiers (ref/out/in/params) are not supported in [RaviaNativeMethod]";
                diagnostics.Add(NativeModuleDiagnostic.Create("RAV072", GetPrimaryLocation(param), param.Type.ToDisplayString(), method.Name, reason));
                isValid = false;
                fallbackError ??= reason;
            }

            if (IsCancellationToken(param.Type))
            {
                if (p != method.Parameters.Length - 1)
                {
                    string reason = "CancellationToken must be the final parameter of a [RaviaNativeMethod]";
                    diagnostics.Add(NativeModuleDiagnostic.Create("RAV072", GetPrimaryLocation(param), param.Type.ToDisplayString(), method.Name, reason));
                    isValid = false;
                    fallbackError ??= reason;
                }
                else
                {
                    hasCt = true;
                    ctName = param.Name;
                    if (!isAsync && isValid)
                    {
                        diagnostics.Add(NativeModuleDiagnostic.Create("RAV076", GetPrimaryLocation(param), method.Name));
                    }
                }

                parameters.Add(new NativeParameterModel(
                    param.Name,
                    new NativeTypeModel(NativeTypeKind.Void, "global::System.Threading.CancellationToken", NativeTypeKind.Void, false),
                    param.HasExplicitDefaultValue,
                    null,
                    IsCancellationToken: true));
                continue;
            }

            NativeTypeModel pType = ClassifyType(param.Type, allowSpan: true, allowVoid: false, targetsAndroid, out string? pErr);
            if (pErr is not null)
            {
                diagnostics.Add(NativeModuleDiagnostic.Create("RAV072", GetPrimaryLocation(param), param.Type.ToDisplayString(), method.Name, pErr));
                isValid = false;
                fallbackError ??= pErr;
            }

            parameters.Add(new NativeParameterModel(
                param.Name,
                pType,
                param.HasExplicitDefaultValue,
                null,
                IsCancellationToken: false,
                IsScoped: !param.IsParams && param.ScopedKind is ScopedKind.ScopedValue or ScopedKind.ScopedRef));
        }

        // Duplicate C# member name, entry-point, and JNI signature detection.
        if (isValid)
        {
            if (!claimedMemberNames.Add(method.Name))
            {
                string reason = $"C# member name '{method.Name}' is already claimed by another native member in '{moduleName}'";
                diagnostics.Add(NativeModuleDiagnostic.Create("RAV073", loc, method.Name, moduleName, reason));
                isValid = false;
                fallbackError ??= reason;
            }
            else if (!appleEntryPoints.Add(entryPoint))
            {
                string reason = $"Apple entry point '{entryPoint}' is already claimed by another member";
                diagnostics.Add(NativeModuleDiagnostic.Create("RAV073", loc, entryPoint, moduleName, reason));
                isValid = false;
                fallbackError ??= reason;
            }
            else
            {
                string jniSig = BuildMethodJniSignature(jniMethod, isAsync, returnType, parameters);
                if (!jniSignatures.Add(jniSig))
                {
                    string reason = $"Android JNI signature '{jniSig}' is already claimed by another member";
                    diagnostics.Add(NativeModuleDiagnostic.Create("RAV073", loc, jniSig, moduleName, reason));
                    isValid = false;
                    fallbackError ??= reason;
                }
                else if (isAsync)
                {
                    string cbName = "__raviaOn" + method.Name;
                    string cbSig = BuildAsyncCallbackJniSignature(cbName, returnType);
                    if (!jniSignatures.Add(cbSig))
                    {
                        string reason = $"Android async callback signature '{cbSig}' collides with another member";
                        diagnostics.Add(NativeModuleDiagnostic.Create("RAV073", loc, cbSig, moduleName, reason));
                        isValid = false;
                        fallbackError ??= reason;
                    }
                }
            }
        }

        string? fallbackSig = !isValid && isPartial
            ? FormatPartialFallbackSignature(method.ContainingType, method)
            : null;

        return new NativeMethodModel(
            Name: method.Name,
            AccessibilityKeyword: access,
            IsPartial: isPartial,
            IsAsync: isAsync,
            IsValid: isValid,
            ReturnType: returnType,
            Parameters: EquatableArray<NativeParameterModel>.FromList(parameters),
            HasCancellationToken: hasCt,
            CancellationTokenParamName: ctName,
            AppleEntryPoint: entryPoint,
            JniMethodName: jniMethod,
            ErrorFallbackMessage: fallbackError,
            ErrorFallbackSignature: fallbackSig,
            ExtraModifiers: extraModifiers);
    }

    private static void AnalyzeNativeEvent(
        INamedTypeSymbol ownerType,
        IMethodSymbol method,
        AttributeData attr,
        string moduleName,
        bool targetsAndroid,
        List<EventGroupBuilder> eventGroups,
        HashSet<string> claimedMemberNames,
        HashSet<string> appleEntryPoints,
        HashSet<string> jniSignatures,
        List<NativeModuleDiagnostic> diagnostics)
    {
        Location loc = GetPrimaryLocation(method);
        bool isPartial = IsDeclaredPartialMethod(method);
        bool hasBody = HasExistingPartialBody(method);
        string extraModifiers = ExtractExtendedPartialModifiers(method);
        bool isValid = true;
        string? fallbackError = null;
        string access = GetAccessibilityKeyword(method.DeclaredAccessibility);
        if (access.Length == 0)
        {
            access = "private";
        }

        if (hasBody)
        {
            const string bodyReason = "cannot already provide a method body; [RaviaNativeEvent] generates the implementation";
            diagnostics.Add(NativeModuleDiagnostic.Create("RAV075", loc, method.Name, bodyReason));
            isValid = false;
            fallbackError = bodyReason;
            isPartial = false;
        }
        else if (method.IsStatic || !isPartial)
        {
            string reason = method.IsStatic
                ? "must be an instance (non-static) partial method"
                : "must be declared with the 'partial' modifier";
            diagnostics.Add(NativeModuleDiagnostic.Create("RAV075", loc, method.Name, reason));
            isValid = false;
            fallbackError = reason;
        }

        if (!IsEventSubscriptionReturnType(ownerType, method.ReturnType))
        {
            string reason = "[RaviaNativeEvent] methods must return the generated nested 'EventSubscription' struct";
            diagnostics.Add(NativeModuleDiagnostic.Create("RAV074", loc, method.Name, reason));
            isValid = false;
            fallbackError ??= reason;
        }

        bool isGenericState = false;
        bool isStateNullable = false;
        string? stateTypeParamName = null;
        string? stateTypeParamConstraints = null;
        string? stateParamName = null;
        string callbackParamName = "onEvent";
        var leadingParams = new List<NativeParameterModel>();
        var payloadTypes = new List<NativeTypeModel>();
        var payloadNames = new List<string>();

        if (method.TypeParameters.Length > 1)
        {
            string reason = "[RaviaNativeEvent] supports at most one generic state type parameter (<TState>)";
            diagnostics.Add(NativeModuleDiagnostic.Create("RAV074", loc, method.Name, reason));
            isValid = false;
            fallbackError ??= reason;
        }
        else if (method.TypeParameters.Length == 1)
        {
            isGenericState = true;
            ITypeParameterSymbol stateTp = method.TypeParameters[0];
            stateTypeParamName = stateTp.Name;
            if (stateTp.AllowsRefLikeType)
            {
                string reason = $"generic [RaviaNativeEvent] state type parameter '{stateTp.Name}' cannot allow ref struct";
                diagnostics.Add(NativeModuleDiagnostic.Create("RAV074", loc, method.Name, reason));
                isValid = false;
                fallbackError ??= reason;
            }
            else
            {
                var constraintSb = new StringBuilder();
                AppendTypeParameterConstraintClause(constraintSb, stateTp);
                if (constraintSb.Length > 0)
                {
                    stateTypeParamConstraints = constraintSb.ToString();
                }
            }

            if (method.Parameters.Length < 2)
            {
                string reason = $"generic [RaviaNativeEvent] '{method.Name}<{stateTp.Name}>' must end with '({stateTp.Name} state, Action<{stateTp.Name}, ...> callback)'";
                diagnostics.Add(NativeModuleDiagnostic.Create("RAV074", loc, method.Name, reason));
                isValid = false;
                fallbackError ??= reason;
            }
            else
            {
                IParameterSymbol stateParam = method.Parameters[method.Parameters.Length - 2];
                IParameterSymbol cbParam = method.Parameters[method.Parameters.Length - 1];
                stateParamName = stateParam.Name;
                callbackParamName = cbParam.Name;

                if (!SymbolEqualityComparer.Default.Equals(stateParam.Type, stateTp) || stateParam.RefKind != RefKind.None)
                {
                    string reason = $"parameter '{stateParam.Name}' must have type '{stateTp.Name}' immediately preceding the callback";
                    diagnostics.Add(NativeModuleDiagnostic.Create("RAV074", GetPrimaryLocation(stateParam), method.Name, reason));
                    isValid = false;
                    fallbackError ??= reason;
                }

                if (cbParam.RefKind != RefKind.None || cbParam.IsParams)
                {
                    string reason = $"callback parameter '{cbParam.Name}' cannot use ref/out/in/params";
                    diagnostics.Add(NativeModuleDiagnostic.Create("RAV074", GetPrimaryLocation(cbParam), method.Name, reason));
                    isValid = false;
                    fallbackError ??= reason;
                }

                if (!TryExtractActionPayloadTypes(cbParam.Type, stateTp, out List<ITypeSymbol>? actionPayloads, out NullableAnnotation cbStateNullability))
                {
                    string reason = $"callback parameter '{cbParam.Name}' must be Action<{stateTp.Name}> or Action<{stateTp.Name}, T0, ...>";
                    diagnostics.Add(NativeModuleDiagnostic.Create("RAV074", GetPrimaryLocation(cbParam), method.Name, reason));
                    isValid = false;
                    fallbackError ??= reason;
                }
                else
                {
                    bool stateAnnotated = stateParam.Type.NullableAnnotation == NullableAnnotation.Annotated;
                    bool cbStateAnnotated = cbStateNullability == NullableAnnotation.Annotated;
                    if (stateAnnotated != cbStateAnnotated)
                    {
                        string reason = $"nullability of state parameter '{stateParam.Name}' must match the state argument of '{cbParam.Name}'";
                        diagnostics.Add(NativeModuleDiagnostic.Create("RAV074", GetPrimaryLocation(cbParam), method.Name, reason));
                        isValid = false;
                        fallbackError ??= reason;
                    }
                    else
                    {
                        isStateNullable = stateAnnotated;
                    }

                    ValidateEventLeadingAndPayloads(
                        method,
                        method.Parameters.Length - 2,
                        actionPayloads!,
                        targetsAndroid,
                        leadingParams,
                        payloadTypes,
                        payloadNames,
                        diagnostics,
                        ref isValid,
                        ref fallbackError);
                }
            }
        }
        else
        {
            if (method.Parameters.Length < 1)
            {
                string reason = "[RaviaNativeEvent] must declare a final Action or Action<...> callback parameter";
                diagnostics.Add(NativeModuleDiagnostic.Create("RAV074", loc, method.Name, reason));
                isValid = false;
                fallbackError ??= reason;
            }
            else
            {
                IParameterSymbol cbParam = method.Parameters[method.Parameters.Length - 1];
                callbackParamName = cbParam.Name;
                if (cbParam.RefKind != RefKind.None || cbParam.IsParams)
                {
                    string reason = $"callback parameter '{cbParam.Name}' cannot use ref/out/in/params";
                    diagnostics.Add(NativeModuleDiagnostic.Create("RAV074", GetPrimaryLocation(cbParam), method.Name, reason));
                    isValid = false;
                    fallbackError ??= reason;
                }

                if (!TryExtractActionPayloadTypes(cbParam.Type, expectedStateTp: null, out List<ITypeSymbol>? actionPayloads, out _))
                {
                    string reason = $"callback parameter '{cbParam.Name}' must be System.Action or System.Action<...>";
                    diagnostics.Add(NativeModuleDiagnostic.Create("RAV074", GetPrimaryLocation(cbParam), method.Name, reason));
                    isValid = false;
                    fallbackError ??= reason;
                }
                else
                {
                    ValidateEventLeadingAndPayloads(
                        method,
                        method.Parameters.Length - 1,
                        actionPayloads!,
                        targetsAndroid,
                        leadingParams,
                        payloadTypes,
                        payloadNames,
                        diagnostics,
                        ref isValid,
                        ref fallbackError);
                }
            }
        }

        string? rawSubEp = GetNamedString(attr, "SubscribeEntryPoint");
        string? rawUnsubEp = GetNamedString(attr, "UnsubscribeEntryPoint");
        string? rawJniSub = GetNamedString(attr, "JniSubscribeMethod");
        string? rawJniUnsub = GetNamedString(attr, "JniUnsubscribeMethod");

        string subEp = string.IsNullOrWhiteSpace(rawSubEp)
            ? $"ravia_{ToSnakeCase(moduleName)}_{ToSnakeCase(method.Name)}"
            : rawSubEp!.Trim();
        string unsubEp = string.IsNullOrWhiteSpace(rawUnsubEp)
            ? DeriveUnsubscribeEntryPoint(moduleName, method.Name)
            : rawUnsubEp!.Trim();
        string jniSub = string.IsNullOrWhiteSpace(rawJniSub)
            ? ToCamelCase(method.Name)
            : rawJniSub!.Trim();
        string jniUnsub = string.IsNullOrWhiteSpace(rawJniUnsub)
            ? DeriveJniUnsubscribeName(method.Name)
            : rawJniUnsub!.Trim();
        string jniCb = "__raviaOn" + method.Name;

        if (!IsValidIdentifier(subEp) || !IsValidIdentifier(unsubEp))
        {
            string reason = $"event entry points ('{subEp}', '{unsubEp}') must be valid C identifiers";
            diagnostics.Add(NativeModuleDiagnostic.Create("RAV074", loc, method.Name, reason));
            isValid = false;
            fallbackError ??= reason;
        }

        if (!IsValidJavaIdentifier(jniSub) || !IsValidJavaIdentifier(jniUnsub))
        {
            string reason = $"event JNI methods ('{jniSub}', '{jniUnsub}') must be valid Java/Kotlin identifiers";
            diagnostics.Add(NativeModuleDiagnostic.Create("RAV074", loc, method.Name, reason));
            isValid = false;
            fallbackError ??= reason;
        }

        string? exactSig = isPartial ? FormatPartialFallbackSignature(ownerType, method) : null;
        var overload = new NativeEventOverloadModel(
            AccessibilityKeyword: access,
            IsPartial: isPartial,
            IsGenericState: isGenericState,
            StateTypeParameterName: stateTypeParamName,
            StateParameterName: stateParamName,
            CallbackParameterName: callbackParamName,
            LeadingParameters: EquatableArray<NativeParameterModel>.FromList(leadingParams),
            IsValid: isValid,
            ErrorFallbackMessage: fallbackError,
            ErrorFallbackSignature: isValid ? null : exactSig,
            StateTypeParameterConstraints: isValid ? stateTypeParamConstraints : null,
            IsStateNullable: isValid && isStateNullable,
            ExtraModifiers: extraModifiers);

        // Check whether this is a paired overload (non-generic + <TState>) of an existing valid event group.
        EventGroupBuilder? existing = null;
        for (int i = 0; i < eventGroups.Count; i++)
        {
            if (eventGroups[i].IsValid &&
                (string.Equals(eventGroups[i].Name, method.Name, StringComparison.Ordinal) ||
                 string.Equals(eventGroups[i].SubscribeEntryPoint, subEp, StringComparison.Ordinal)))
            {
                existing = eventGroups[i];
                break;
            }
        }

        if (existing is not null && isValid)
        {
            bool compatiblePair =
                string.Equals(existing.Name, method.Name, StringComparison.Ordinal) &&
                string.Equals(existing.SubscribeEntryPoint, subEp, StringComparison.Ordinal) &&
                string.Equals(existing.UnsubscribeEntryPoint, unsubEp, StringComparison.Ordinal) &&
                string.Equals(existing.JniSubscribeMethod, jniSub, StringComparison.Ordinal) &&
                string.Equals(existing.JniUnsubscribeMethod, jniUnsub, StringComparison.Ordinal) &&
                !existing.HasOverloadKind(isGenericState) &&
                existing.MatchesSignature(leadingParams, payloadTypes);

            if (compatiblePair)
            {
                existing.Overloads.Add(overload);
                return;
            }

            string reason = $"duplicate [RaviaNativeEvent] member '{method.Name}' / entry point '{subEp}' does not match an existing paired <TState>/Action overload";
            diagnostics.Add(NativeModuleDiagnostic.Create("RAV073", loc, method.Name, moduleName, reason));
            existing.Overloads.Add(overload with { IsValid = false, ErrorFallbackMessage = reason, ErrorFallbackSignature = exactSig });
            return;
        }

        if (isValid)
        {
            if (!claimedMemberNames.Add(method.Name))
            {
                string reason = $"C# member name '{method.Name}' is already claimed by another native member in '{moduleName}'";
                diagnostics.Add(NativeModuleDiagnostic.Create("RAV073", loc, method.Name, moduleName, reason));
                overload = overload with { IsValid = false, ErrorFallbackMessage = reason, ErrorFallbackSignature = exactSig };
                isValid = false;
            }

            if (isValid && !appleEntryPoints.Add(subEp))
            {
                string reason = $"Apple entry point '{subEp}' is already claimed by another member";
                diagnostics.Add(NativeModuleDiagnostic.Create("RAV073", loc, subEp, moduleName, reason));
                overload = overload with { IsValid = false, ErrorFallbackMessage = reason, ErrorFallbackSignature = exactSig };
                isValid = false;
            }

            if (isValid && !appleEntryPoints.Add(unsubEp))
            {
                string reason = $"Apple unsubscribe entry point '{unsubEp}' is already claimed by another member";
                diagnostics.Add(NativeModuleDiagnostic.Create("RAV073", loc, unsubEp, moduleName, reason));
                overload = overload with { IsValid = false, ErrorFallbackMessage = reason, ErrorFallbackSignature = exactSig };
                isValid = false;
            }

            string subJniSig = BuildEventSubJniSignature(jniSub, leadingParams);
            string unsubJniSig = jniUnsub + ":(J)V";
            string cbJniSig = BuildEventCallbackJniSignature(jniCb, payloadTypes);
            if (isValid && (!jniSignatures.Add(subJniSig) || !jniSignatures.Add(unsubJniSig) || !jniSignatures.Add(cbJniSig)))
            {
                string reason = $"Android JNI event signature for '{method.Name}' collides with another member";
                diagnostics.Add(NativeModuleDiagnostic.Create("RAV073", loc, subJniSig, moduleName, reason));
                overload = overload with { IsValid = false, ErrorFallbackMessage = reason, ErrorFallbackSignature = exactSig };
                isValid = false;
            }
        }

        var group = new EventGroupBuilder(
            method.Name,
            leadingParams,
            payloadTypes,
            payloadNames,
            subEp,
            unsubEp,
            jniSub,
            jniUnsub,
            jniCb,
            isValid);
        group.Overloads.Add(overload);
        eventGroups.Add(group);
    }

    private static void ValidateEventLeadingAndPayloads(
        IMethodSymbol method,
        int leadingCount,
        List<ITypeSymbol> actionPayloads,
        bool targetsAndroid,
        List<NativeParameterModel> leadingParams,
        List<NativeTypeModel> payloadTypes,
        List<string> payloadNames,
        List<NativeModuleDiagnostic> diagnostics,
        ref bool isValid,
        ref string? fallbackError)
    {
        for (int p = 0; p < leadingCount; p++)
        {
            IParameterSymbol param = method.Parameters[p];
            if (param.RefKind != RefKind.None || param.IsParams || IsCancellationToken(param.Type))
            {
                string reason = $"parameter '{param.Name}' on [RaviaNativeEvent] cannot use ref/out/in/params or CancellationToken";
                diagnostics.Add(NativeModuleDiagnostic.Create("RAV072", GetPrimaryLocation(param), param.Type.ToDisplayString(), method.Name, reason));
                isValid = false;
                fallbackError ??= reason;
                continue;
            }

            NativeTypeModel pType = ClassifyType(param.Type, allowSpan: true, allowVoid: false, targetsAndroid, out string? pErr);
            if (pErr is not null)
            {
                diagnostics.Add(NativeModuleDiagnostic.Create("RAV072", GetPrimaryLocation(param), param.Type.ToDisplayString(), method.Name, pErr));
                isValid = false;
                fallbackError ??= pErr;
            }

            leadingParams.Add(new NativeParameterModel(
                param.Name,
                pType,
                param.HasExplicitDefaultValue,
                null,
                false,
                IsScoped: !param.IsParams && param.ScopedKind is ScopedKind.ScopedValue or ScopedKind.ScopedRef));
        }

        for (int i = 0; i < actionPayloads.Count; i++)
        {
            NativeTypeModel payType = ClassifyType(actionPayloads[i], allowSpan: false, allowVoid: false, targetsAndroid, out string? payErr);
            if (payErr is not null)
            {
                diagnostics.Add(NativeModuleDiagnostic.Create("RAV072", GetPrimaryLocation(method), actionPayloads[i].ToDisplayString(), method.Name, payErr));
                isValid = false;
                fallbackError ??= payErr;
            }

            payloadTypes.Add(payType);
            payloadNames.Add("arg" + i.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static string FormatPartialFallbackSignature(INamedTypeSymbol? ownerType, IMethodSymbol method)
    {
        var sb = new StringBuilder(128);
        string access = GetAccessibilityKeyword(method.DeclaredAccessibility);
        if (access.Length > 0)
        {
            sb.Append(access).Append(' ');
        }

        string extraMods = ExtractExtendedPartialModifiers(method);
        if (extraMods.Length > 0)
        {
            sb.Append(extraMods);
        }

        if (method.IsStatic)
        {
            sb.Append("static ");
        }

        if (SignatureUsesPointerType(method))
        {
            sb.Append("unsafe ");
        }

        sb.Append("partial ");
        if (method.ReturnsByRefReadonly)
        {
            sb.Append("ref readonly ");
        }
        else if (method.ReturnsByRef)
        {
            sb.Append("ref ");
        }

        if (ownerType is not null && IsEventSubscriptionReturnType(ownerType, method.ReturnType))
        {
            sb.Append("EventSubscription");
        }
        else
        {
            sb.Append(method.ReturnType.ToDisplayString(SignatureTypeFormat));
        }

        sb.Append(' ').Append(NativeModuleCSharpEmitterCommon.EscapeId(method.Name));
        if (method.TypeParameters.Length > 0)
        {
            sb.Append('<');
            for (int i = 0; i < method.TypeParameters.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }

                sb.Append(method.TypeParameters[i].Name);
            }

            sb.Append('>');
        }

        sb.Append('(');
        for (int i = 0; i < method.Parameters.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            IParameterSymbol p = method.Parameters[i];
            if (!p.IsParams && p.ScopedKind is ScopedKind.ScopedRef or ScopedKind.ScopedValue)
            {
                sb.Append("scoped ");
            }

            if (p.IsParams)
            {
                sb.Append("params ");
            }

            switch (p.RefKind)
            {
                case RefKind.Ref:
                    sb.Append("ref ");
                    break;
                case RefKind.Out:
                    sb.Append("out ");
                    break;
                case RefKind.In:
                    sb.Append("in ");
                    break;
                case RefKind.RefReadOnlyParameter:
                    sb.Append("ref readonly ");
                    break;
            }

            sb.Append(p.Type.ToDisplayString(SignatureTypeFormat)).Append(" @").Append(p.Name);
        }

        sb.Append(')');

        // Preserve generic type parameter constraints so implementing partial declarations never trigger CS0761.
        for (int i = 0; i < method.TypeParameters.Length; i++)
        {
            AppendTypeParameterConstraintClause(sb, method.TypeParameters[i]);
        }

        return sb.ToString();
    }

    private static void AppendTypeParameterConstraintClause(StringBuilder sb, ITypeParameterSymbol tp)
    {
        var parts = new List<string>();
        if (tp.HasUnmanagedTypeConstraint)
        {
            parts.Add("unmanaged");
        }
        else if (tp.HasValueTypeConstraint)
        {
            parts.Add("struct");
        }
        else if (tp.HasReferenceTypeConstraint)
        {
            parts.Add(tp.ReferenceTypeConstraintNullableAnnotation == NullableAnnotation.Annotated ? "class?" : "class");
        }
        else if (tp.HasNotNullConstraint)
        {
            parts.Add("notnull");
        }

        for (int i = 0; i < tp.ConstraintTypes.Length; i++)
        {
            parts.Add(tp.ConstraintTypes[i].ToDisplayString(SignatureTypeFormat));
        }

        if (tp.HasConstructorConstraint)
        {
            parts.Add("new()");
        }

        if (tp.AllowsRefLikeType)
        {
            parts.Add("allows ref struct");
        }

        if (parts.Count == 0)
        {
            return;
        }

        sb.Append(" where ").Append(tp.Name).Append(" : ");
        for (int i = 0; i < parts.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append(parts[i]);
        }
    }

    private static bool SignatureUsesPointerType(IMethodSymbol method)
    {
        if (ContainsPointerType(method.ReturnType))
        {
            return true;
        }

        for (int i = 0; i < method.Parameters.Length; i++)
        {
            if (ContainsPointerType(method.Parameters[i].Type))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsPointerType(ITypeSymbol type) => type switch
    {
        IPointerTypeSymbol or IFunctionPointerTypeSymbol => true,
        IArrayTypeSymbol arr => ContainsPointerType(arr.ElementType),
        _ => false,
    };

    private sealed class EventGroupBuilder
    {
        public string Name { get; }
        public List<NativeParameterModel> LeadingParameters { get; }
        public List<NativeTypeModel> PayloadTypes { get; }
        public List<string> PayloadNames { get; }
        public string SubscribeEntryPoint { get; }
        public string UnsubscribeEntryPoint { get; }
        public string JniSubscribeMethod { get; }
        public string JniUnsubscribeMethod { get; }
        public string JniCallbackMethod { get; }
        public bool IsValid { get; }
        public List<NativeEventOverloadModel> Overloads { get; } = new();

        public EventGroupBuilder(
            string name,
            List<NativeParameterModel> leadingParameters,
            List<NativeTypeModel> payloadTypes,
            List<string> payloadNames,
            string subscribeEntryPoint,
            string unsubscribeEntryPoint,
            string jniSubscribeMethod,
            string jniUnsubscribeMethod,
            string jniCallbackMethod,
            bool isValid)
        {
            Name = name;
            LeadingParameters = leadingParameters;
            PayloadTypes = payloadTypes;
            PayloadNames = payloadNames;
            SubscribeEntryPoint = subscribeEntryPoint;
            UnsubscribeEntryPoint = unsubscribeEntryPoint;
            JniSubscribeMethod = jniSubscribeMethod;
            JniUnsubscribeMethod = jniUnsubscribeMethod;
            JniCallbackMethod = jniCallbackMethod;
            IsValid = isValid;
        }

        public bool HasOverloadKind(bool isGenericState)
        {
            for (int i = 0; i < Overloads.Count; i++)
            {
                if (Overloads[i].IsValid && Overloads[i].IsGenericState == isGenericState)
                {
                    return true;
                }
            }

            return false;
        }

        public bool MatchesSignature(List<NativeParameterModel> leading, List<NativeTypeModel> payloads)
        {
            if (leading.Count != LeadingParameters.Count || payloads.Count != PayloadTypes.Count)
            {
                return false;
            }

            for (int i = 0; i < leading.Count; i++)
            {
                if (!leading[i].Type.Equals(LeadingParameters[i].Type))
                {
                    return false;
                }
            }

            for (int i = 0; i < payloads.Count; i++)
            {
                if (!payloads[i].Equals(PayloadTypes[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public NativeEventModel Build(int eventId) => new(
            EventId: eventId,
            Name: Name,
            LeadingParameters: EquatableArray<NativeParameterModel>.FromList(LeadingParameters),
            PayloadTypes: EquatableArray<NativeTypeModel>.FromList(PayloadTypes),
            PayloadNames: EquatableArray<string>.FromList(PayloadNames),
            SubscribeEntryPoint: SubscribeEntryPoint,
            UnsubscribeEntryPoint: UnsubscribeEntryPoint,
            JniSubscribeMethod: JniSubscribeMethod,
            JniUnsubscribeMethod: JniUnsubscribeMethod,
            JniCallbackMethod: JniCallbackMethod,
            Overloads: EquatableArray<NativeEventOverloadModel>.FromList(Overloads),
            IsValid: IsValid);
    }
}
