using System.Text.Json;
using Ravia.Testing;

namespace Ravia.Diagnostics;

public sealed partial class RaviaDiagnosticsAgent
{
    private const int MaxScopeEntries = 64;
    private const int MaxPublicClasses = 64;
    private const int MaxTailwindLength = 8_192;
    private const int MaxTailwindTokens = 256;

    private async Task<JsonElement> HandleInspectEffectiveStyleRpcAsync(JsonElement? rawParams, CancellationToken ct)
    {
        DiagnosticsInspectEffectiveStyleParams p;
        try
        {
            p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.DiagnosticsInspectEffectiveStyleParams);
        }
        catch (JsonException ex)
        {
            throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, "Invalid parameters: " + ex.Message);
        }

        DiagnosticsEffectiveStyleInspection? result = await RunOnUiAsync(() => InspectEffectiveStyleOnUi(p), ct).ConfigureAwait(false);
        return ToNullableElement(result, RaviaDiagnosticsJsonContext.Default.DiagnosticsEffectiveStyleInspection);
    }

    private DiagnosticsEffectiveStyleInspection? InspectEffectiveStyleOnUi(DiagnosticsInspectEffectiveStyleParams p)
    {
        if (p.Target is null && p.TargetName is null && !p.TargetId.HasValue)
        {
            throw new RaviaRpcDispatchException(
                DiagnosticsRpcErrorCodes.InvalidParams,
                "Either 'target' or explicit 'targetName'/'targetId' must be supplied.");
        }

        ComponentHost? host = _controller.Scene.DiagnosticsComponentHost;
        IAppearanceService? appearance = _controller.Appearance;
        var names = new EffectiveStyleNameTable();

        // 1. Resolve provider (explicit DesignSystemName/DesignSystemId or active host provider).
        IStyleProvider? provider = ResolveRequestedProviderOnUi(p, appearance, host);

        // 2. Resolve optional explicit target, part, variant, scopes, and public classes with strict Name/Id checks.
        StyleTargetId targetId = ResolveTargetIdParam(p.TargetName, p.TargetId, names);
        StylePartId partId = ResolvePartIdParam(p.PartName, p.PartId, names);
        StyleVariantId variantId = ResolveVariantIdParam(p.VariantName, p.VariantId, names);
        StyleScopeChain scopes = ResolveScopesParam(p.ScopeNames, p.ScopeIds, names);
        StyleClassId[]? explicitPublicClasses = ResolvePublicClassesParam(p.PublicClassNames, p.PublicClassIds, partId, names);

        // 3. Parse explicit patches (strict InvalidParams on malformed tokens).
        StyleOverride visualDefaults = ParseOptionalPatchParam(p.VisualDefaultsPatch, "visualDefaultsPatch");
        StyleOverride localStyleOverride = ParseOptionalPatchParam(p.LocalStylePatch, "localStylePatch");
        StyleOverride localClassBase = StyleOverride.None;
        var localBuckets = new List<EffectiveStyleLocalBucketEntry>();
        if (p.LocalClassTailwind is not null)
        {
            ParseStrictTailwindWithBuckets(p.LocalClassTailwind, StyleOrigin.LocalClass, ref localClassBase, localBuckets);
        }

        // 4. Resolve live node snapshot when Target is specified.
        bool hasLiveNode = false;
        uint? liveNodeIndex = null;
        uint ownerComp = 0u;
        uint ownerKey = 0u;
        ulong ownerStyleTargetId = 0UL;
        string? ownerStyleTargetName = null;
        uint? styledRootNodeIndex = null;
        UiRect? layoutBounds = null;
        DiagnosticsSourceInfo? elementSource = null;
        StyleOverride? liveDiagOverride = null;
        bool isInteractive = false;
        bool isFocused = false;
        bool isKeyboardFocus = false;
        StyleConditionFlags inferredConditions = StyleConditionFlags.None;
        List<StyleClassId>? mergedPublicClasses = explicitPublicClasses is not null ? new List<StyleClassId>(explicitPublicClasses) : null;
        List<string>? unparsedRawTokens = null;
        List<string>? unobservedLiveInputs = null;

        if (p.Target is { } uiTarget)
        {
            EnsureFreshFrameIfDirtyOnUi();
            UiTreeSnapshot tree = ProjectCurrentTreeOnUi();
            UiTreeNode? node = uiTarget.Kind == UiTargetKind.Point
                ? ResolvePointNodeOnUi(uiTarget.Point, tree)
                : ResolveTargetNode(uiTarget, tree, includeHiddenOrOccluded: uiTarget.Kind == UiTargetKind.Element);
            if (node is null && uiTarget.Kind == UiTargetKind.Element && uiTarget.ComponentId != 0u && uiTarget.StableKey != 0u)
            {
                node = TryBuildHiddenArenaNode(uiTarget.ComponentId, uiTarget.StableKey, _controller.Arena.ActiveNodes, uiTarget.NodeIndex);
            }

            if (node is null)
            {
                return null;
            }

            hasLiveNode = true;
            liveNodeIndex = node.NodeIndex;
            uint activeArenaGen = _controller.Arena.ActiveGeneration;
            bool isStyledRootNode = false;
            UiTreeNode ownerNode;
            if (host is not null &&
                host.TryFindComponentByStyledRootNode(
                    node.NodeIndex,
                    out ComponentId styledOwnerId,
                    out StyleTargetId styledOwnerTarget,
                    out string? styledOwnerName,
                    nodeComponentId: node.ComponentId,
                    activeArenaGeneration: activeArenaGen))
            {
                isStyledRootNode = true;
                ownerNode = node;
                ownerComp = styledOwnerId.Value;
                ownerKey = node.ComponentId == styledOwnerId.Value ? node.StableKey : 0u;
                layoutBounds = node.Bounds;
                isInteractive = node.IsInteractive;
                ownerStyleTargetId = styledOwnerTarget.Value;
                ownerStyleTargetName = styledOwnerName;
                styledRootNodeIndex = node.NodeIndex;
            }
            else
            {
                ownerNode = ResolveOwnerNode(tree, node, out ownerComp, out ownerKey);
                layoutBounds = ownerNode.Bounds;
                isInteractive = ownerNode.IsInteractive || node.IsInteractive;
                if (host is not null &&
                    ownerComp != 0u &&
                    host.TryGetComponentStyleTarget(new ComponentId(ownerComp), out StyleTargetId compTarget, out string? compName))
                {
                    ownerStyleTargetId = compTarget.Value;
                    ownerStyleTargetName = compName;
                    if (host.TryGetComponentStyledRootNodeIndex(new ComponentId(ownerComp), out uint compStyledRootIdx))
                    {
                        styledRootNodeIndex = compStyledRootIdx;
                        if (ownerNode.NodeIndex == compStyledRootIdx)
                        {
                            isStyledRootNode = true;
                        }
                    }
                }
            }

            if (p.ScopeNames is null && p.ScopeIds is null)
            {
                unobservedLiveInputs ??= new List<string>(4);
                unobservedLiveInputs.Add("scopes");
            }

            if (p.VariantName is null && !p.VariantId.HasValue)
            {
                unobservedLiveInputs ??= new List<string>(4);
                unobservedLiveInputs.Add("variant");
            }

            if (!p.IsUnstyled.HasValue)
            {
                unobservedLiveInputs ??= new List<string>(4);
                unobservedLiveInputs.Add("unstyled");
            }

            if (p.VisualDefaultsPatch is null)
            {
                unobservedLiveInputs ??= new List<string>(4);
                unobservedLiveInputs.Add("visualDefaults");
            }

            RaviaSourceLocation? elemSrc = null;
            RaviaSourceLocation? callSrc = null;
            if (host is not null && ownerComp != 0u &&
                host.TryResolveNodeSource(ownerComp, ownerKey, out _, out elemSrc, out callSrc))
            {
                RaviaSourceLocation? primary = elemSrc ?? callSrc;
                if (primary.HasValue)
                {
                    elementSource = DiagnosticsSourceInfo.FromCore(primary.Value);
                }
            }

            if (ownerStyleTargetId != 0UL &&
                string.IsNullOrWhiteSpace(ownerStyleTargetName) &&
                callSrc.HasValue &&
                !string.IsNullOrWhiteSpace(callSrc.Value.TagName))
            {
                string callTag = callSrc.Value.TagName.Trim();
                if (callTag.Contains('/', StringComparison.Ordinal) &&
                    StyleTargetId.ForQualified(callTag).Value == ownerStyleTargetId)
                {
                    ownerStyleTargetName = callTag;
                }
            }

            if (!targetId.IsValid)
            {
                targetId = InferLiveTargetId(node, ownerNode, ownerComp, host, elemSrc, callSrc, names);
            }

            InteractionSnapshot snap = _controller.Scene.DiagnosticsInteractionController?.Snapshot ?? default;
            bool usedRecordedStyledRootConditions = false;
            if (isStyledRootNode &&
                targetId.IsValid &&
                targetId.Value == ownerStyleTargetId &&
                host is not null &&
                ownerComp != 0u &&
                host.TryGetComponentStyledRootConditions(new ComponentId(ownerComp), out StyleConditionFlags recordedConditions))
            {
                inferredConditions = recordedConditions;
                usedRecordedStyledRootConditions = true;
                if ((recordedConditions & StyleConditionFlags.Focus) != 0)
                {
                    isFocused = true;
                    isKeyboardFocus = snap.IsKeyboardFocus;
                }
            }

            if (ownerComp != 0u && ownerKey != 0u)
            {
                if (!usedRecordedStyledRootConditions)
                {
                    if (snap.IsHovered(ownerComp, ownerKey))
                    {
                        inferredConditions |= StyleConditionFlags.Hover;
                    }

                    if (snap.IsFocused(ownerComp, ownerKey))
                    {
                        inferredConditions |= StyleConditionFlags.Focus;
                        isFocused = true;
                        isKeyboardFocus = snap.IsKeyboardFocus;
                    }

                    if (snap.IsPressed(ownerComp, ownerKey))
                    {
                        inferredConditions |= StyleConditionFlags.Active;
                    }
                }

                if (p.IncludeLiveOverrides && host is not null && host.TryGetDiagnosticsStyleOverride(ownerComp, ownerKey, out StyleOverride foundOverride))
                {
                    liveDiagOverride = foundOverride;
                }
            }

            // Built-in primitives never pass StyleConditionFlags.Disabled at runtime (R4), so only infer
            // Disabled from AccessibilityMetadata when targeting a non-primitive component that did not
            // already record explicit root style conditions (R22).
            if (!usedRecordedStyledRootConditions &&
                host is not null &&
                targetId.IsValid &&
                !IsBuiltInPrimitiveTarget(targetId) &&
                (host.AccessibilityMetadata.IsNodeDisabled(ownerNode.NodeIndex) ||
                 host.AccessibilityMetadata.IsNodeDisabled(node.NodeIndex)))
            {
                inferredConditions |= StyleConditionFlags.Disabled;
            }

            // When explicit LocalClassTailwind was not supplied, parse live RawClass (routing hover:/md: prefixes & surfacing unparsed tokens).
            // Skip component call-site RawClass when inspecting an inner part whose own target is None so outer classes do not leak onto inner parts.
            if (p.LocalClassTailwind is null &&
                !string.IsNullOrWhiteSpace(elementSource?.RawClass) &&
                (targetId.IsValid || elemSrc.HasValue))
            {
                ParseLiveRawClass(
                    elementSource.RawClass,
                    provider,
                    allowPublicClasses: !partId.IsValid,
                    names,
                    ref localClassBase,
                    localBuckets,
                    ref mergedPublicClasses,
                    ref unparsedRawTokens);
            }
        }

        // 5. Populate appearance / color scheme / live context (resolving palette with exact host precedence, R10).
        ThemePalette activePalette = _controller.ActivePalette;
        ColorScheme requestedScheme;
        SystemColorScheme effectiveScheme;
        bool inheritsSystem;
        bool inheritsScheme;
        if (appearance is not null)
        {
            AppearanceSnapshot snap = appearance.Current;
            requestedScheme = snap.RequestedColorScheme;
            effectiveScheme = snap.EffectiveColorScheme;
            inheritsSystem = snap.InheritsSystem;
            inheritsScheme = snap.InheritsColorScheme;
        }
        else
        {
            requestedScheme = ColorScheme.System;
            effectiveScheme = InferEffectiveColorScheme(in activePalette, _controller.AccessibilityPreferences.SystemColorScheme);
            inheritsSystem = true;
            inheritsScheme = true;
        }

        // Use the live ActivePalette when inspecting the active design system so runtime palette swaps
        // (SwapThemePalette / driver.setTheme / developer menu) are preserved (R21). Resolve via host
        // precedence only when inspecting a different design system (R10).
        IStyleProvider? activeProvider = appearance?.ActiveProvider ?? host?.ActiveStyleProvider;
        bool inspectingActiveProvider =
            (p.DesignSystemName is null && !p.DesignSystemId.HasValue) ||
            ReferenceEquals(provider, activeProvider) ||
            (provider is not null && activeProvider is not null && provider.Id == activeProvider.Id);

        ThemePalette effectivePalette = inspectingActiveProvider
            ? activePalette
            : _controller.ResolvePaletteFor(provider, effectiveScheme);

        StyleConditionFlags finalConditions = p.ActiveConditions ?? inferredConditions;
        StyleBreakpointBucket finalBreakpoint = p.Breakpoint ?? EffectiveStyleInspector.BreakpointFromFlags(_controller.Arena.ActiveBreakpoints);

        var liveCtx = new EffectiveStyleLiveContext
        {
            Palette = effectivePalette,
            RequestedColorScheme = requestedScheme,
            EffectiveColorScheme = effectiveScheme,
            InheritsSystem = inheritsSystem,
            InheritsColorScheme = inheritsScheme,
            ActiveCapabilities = _controller.Arena.ActiveCapabilities,
            ActiveBackend = _controller.RendererInfo.ActiveBackend,
            AccessibilityPreferences = _controller.AccessibilityPreferences,
            FocusRingMode = host?.FocusRingMode ?? FocusRingMode.Always,
            IsInteractive = p.OverrideIsInteractive ?? isInteractive,
            IsFocused = p.OverrideIsFocused ?? isFocused,
            IsKeyboardFocus = p.OverrideIsKeyboardFocus ?? isKeyboardFocus,
            HasLiveNode = hasLiveNode,
            LiveNodeIndex = liveNodeIndex,
            OwnerComponentId = ownerComp,
            OwnerStableKey = ownerKey,
            OwnerStyleTargetId = ownerStyleTargetId,
            OwnerStyleTargetName = ownerStyleTargetName,
            StyledRootNodeIndex = styledRootNodeIndex,
            LayoutBounds = layoutBounds,
            ElementSource = elementSource,
            LiveDiagnosticsOverride = liveDiagOverride,
            UnparsedRawClassTokens = unparsedRawTokens is { Count: > 0 } ? unparsedRawTokens.ToArray() : null,
            UnobservedLiveInputs = unobservedLiveInputs is { Count: > 0 } ? unobservedLiveInputs.ToArray() : null,
        };

        bool effectiveIsRtl = host is not null && host.ResolveEffectiveRootRtl(_controller.Arena.DefaultRtl);
        if (liveNodeIndex.HasValue && liveNodeIndex.Value < _controller.Arena.NodeCount)
        {
            _controller.Arena.ResolveNodeDirectionAndBorders(
                liveNodeIndex.Value,
                out _,
                out effectiveIsRtl,
                out _,
                out _,
                out _,
                out _);
        }

        var request = new EffectiveStyleInspectionRequest
        {
            Provider = provider,
            Target = targetId,
            Part = partId,
            Scopes = scopes,
            Variant = variantId,
            IsUnstyled = p.IsUnstyled ?? false,
            ActiveConditions = finalConditions,
            Breakpoint = finalBreakpoint,
            IsRtl = effectiveIsRtl,
            PublicClasses = mergedPublicClasses is { Count: > 0 } ? mergedPublicClasses.ToArray() : null,
            VisualDefaults = visualDefaults,
            LocalClassOverride = localClassBase,
            LocalStyleOverride = localStyleOverride,
            LocalBucketOverrides = localBuckets.Count > 0 ? localBuckets.ToArray() : null,
            Names = names,
            LiveContext = liveCtx,
        };

        return EffectiveStyleInspector.Inspect(request);
    }

    private static IStyleProvider? ResolveRequestedProviderOnUi(
        DiagnosticsInspectEffectiveStyleParams p,
        IAppearanceService? appearance,
        ComponentHost? host)
    {
        IStyleProvider? active = appearance?.ActiveProvider ?? host?.ActiveStyleProvider;
        if (p.DesignSystemName is null && !p.DesignSystemId.HasValue)
        {
            return active;
        }

        DesignSystemId requestedId = DesignSystemId.None;
        if (p.DesignSystemName is not null)
        {
            if (string.IsNullOrWhiteSpace(p.DesignSystemName))
            {
                throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, "designSystemName cannot be empty or whitespace.");
            }

            requestedId = DesignSystemId.FromName(p.DesignSystemName.Trim());
        }

        if (p.DesignSystemId.HasValue)
        {
            if (p.DesignSystemId.Value == 0UL)
            {
                throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, "designSystemId must be non-zero.");
            }

            var supplied = new DesignSystemId(p.DesignSystemId.Value);
            if (requestedId.IsValid && requestedId != supplied)
            {
                throw new RaviaRpcDispatchException(
                    DiagnosticsRpcErrorCodes.InvalidParams,
                    $"Conflicting designSystemName '{p.DesignSystemName}' and designSystemId {p.DesignSystemId.Value}.");
            }

            requestedId = supplied;
        }

        if (appearance is not null && appearance.TryGetProvider(requestedId, out IStyleProvider? resolved))
        {
            return resolved;
        }

        if (active is not null && active.Id == requestedId)
        {
            return active;
        }

        throw new RaviaRpcDispatchException(
            DiagnosticsRpcErrorCodes.InvalidParams,
            $"Unknown design system '{p.DesignSystemName ?? requestedId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}'.");
    }

    private static StyleTargetId ResolveTargetIdParam(string? name, ulong? id, EffectiveStyleNameTable names)
    {
        StyleTargetId fromName = StyleTargetId.None;
        if (name is not null)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, "targetName cannot be empty or whitespace.");
            }

            string trimmed = name.Trim();
            fromName = trimmed.Contains('/', StringComparison.Ordinal)
                ? StyleTargetId.ForQualified(trimmed)
                : StyleTargetId.ForPrimitive(trimmed);
            names.AddTarget(fromName, trimmed);
        }

        if (id.HasValue)
        {
            if (id.Value == 0UL)
            {
                throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, "targetId must be non-zero.");
            }

            var supplied = new StyleTargetId(id.Value);
            if (fromName.IsValid && fromName != supplied)
            {
                throw new RaviaRpcDispatchException(
                    DiagnosticsRpcErrorCodes.InvalidParams,
                    $"Conflicting targetName '{name}' and targetId {id.Value}.");
            }

            return supplied;
        }

        return fromName;
    }

    private static StylePartId ResolvePartIdParam(string? name, ulong? id, EffectiveStyleNameTable names)
    {
        StylePartId fromName = StylePartId.None;
        if (name is not null)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, "partName cannot be empty or whitespace.");
            }

            string trimmed = name.Trim();
            fromName = StylePartId.FromName(trimmed);
            names.AddPart(fromName, trimmed);
        }

        if (id.HasValue)
        {
            if (id.Value == 0UL)
            {
                throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, "partId must be non-zero.");
            }

            var supplied = new StylePartId(id.Value);
            if (fromName.IsValid && fromName != supplied)
            {
                throw new RaviaRpcDispatchException(
                    DiagnosticsRpcErrorCodes.InvalidParams,
                    $"Conflicting partName '{name}' and partId {id.Value}.");
            }

            return supplied;
        }

        return fromName;
    }

    private static StyleVariantId ResolveVariantIdParam(string? name, ulong? id, EffectiveStyleNameTable names)
    {
        StyleVariantId fromName = StyleVariantId.None;
        if (name is not null)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, "variantName cannot be empty or whitespace.");
            }

            string trimmed = name.Trim();
            fromName = StyleVariantId.FromName(trimmed);
            names.AddVariant(fromName, trimmed);
        }

        if (id.HasValue)
        {
            if (id.Value == 0UL)
            {
                throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, "variantId must be non-zero.");
            }

            var supplied = new StyleVariantId(id.Value);
            if (fromName.IsValid && fromName != supplied)
            {
                throw new RaviaRpcDispatchException(
                    DiagnosticsRpcErrorCodes.InvalidParams,
                    $"Conflicting variantName '{name}' and variantId {id.Value}.");
            }

            return supplied;
        }

        return fromName;
    }

    private static StyleScopeChain ResolveScopesParam(string[]? scopeNames, ulong[]? scopeIds, EffectiveStyleNameTable names)
    {
        if (scopeNames is not null && scopeIds is not null && scopeNames.Length != scopeIds.Length)
        {
            throw new RaviaRpcDispatchException(
                DiagnosticsRpcErrorCodes.InvalidParams,
                "scopeNames and scopeIds must have equal lengths when both are provided.");
        }

        int scopeCount = scopeNames?.Length ?? scopeIds?.Length ?? 0;
        if (scopeCount > MaxScopeEntries)
        {
            throw new RaviaRpcDispatchException(
                DiagnosticsRpcErrorCodes.InvalidParams,
                $"At most {MaxScopeEntries} scope entries are allowed per inspection query.");
        }

        StyleScopeChain chain = StyleScopeChain.Empty;
        if (scopeNames is not null)
        {
            for (int i = 0; i < scopeNames.Length; i++)
            {
                string raw = scopeNames[i];
                if (string.IsNullOrWhiteSpace(raw))
                {
                    throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, $"scopeNames[{i}] cannot be empty or whitespace.");
                }

                string trimmed = raw.Trim();
                StyleScopeId sid = StyleScopeId.FromName(trimmed);
                if (scopeIds is not null && scopeIds[i] != sid.Value)
                {
                    throw new RaviaRpcDispatchException(
                        DiagnosticsRpcErrorCodes.InvalidParams,
                        $"Conflicting scopeNames[{i}] '{trimmed}' and scopeIds[{i}] {scopeIds[i]}.");
                }

                names.AddScope(sid, trimmed);
                chain = chain.Push(sid);
            }
        }
        else if (scopeIds is not null)
        {
            for (int i = 0; i < scopeIds.Length; i++)
            {
                if (scopeIds[i] == 0UL)
                {
                    throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, $"scopeIds[{i}] must be non-zero.");
                }

                chain = chain.Push(new StyleScopeId(scopeIds[i]));
            }
        }

        return chain;
    }

    private static StyleClassId[]? ResolvePublicClassesParam(
        string[]? classNames,
        ulong[]? classIds,
        StylePartId partId,
        EffectiveStyleNameTable names)
    {
        bool hasAny = (classNames is { Length: > 0 }) || (classIds is { Length: > 0 });
        if (hasAny && partId.IsValid)
        {
            throw new RaviaRpcDispatchException(
                DiagnosticsRpcErrorCodes.InvalidParams,
                "publicClassNames/publicClassIds cannot be combined with partName/partId.");
        }

        if (classNames is not null && classIds is not null && classNames.Length != classIds.Length)
        {
            throw new RaviaRpcDispatchException(
                DiagnosticsRpcErrorCodes.InvalidParams,
                "publicClassNames and publicClassIds must have equal lengths when both are provided.");
        }

        if (!hasAny)
        {
            return null;
        }

        int count = classNames?.Length ?? classIds!.Length;
        if (count > MaxPublicClasses)
        {
            throw new RaviaRpcDispatchException(
                DiagnosticsRpcErrorCodes.InvalidParams,
                $"At most {MaxPublicClasses} public classes are allowed per inspection query.");
        }
        var result = new StyleClassId[count];
        for (int i = 0; i < count; i++)
        {
            if (classNames is not null)
            {
                string raw = classNames[i];
                if (string.IsNullOrWhiteSpace(raw))
                {
                    throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, $"publicClassNames[{i}] cannot be empty or whitespace.");
                }

                string trimmed = raw.Trim();
                StyleClassId cid = StyleClassId.FromName(trimmed);
                if (classIds is not null && classIds[i] != cid.Value)
                {
                    throw new RaviaRpcDispatchException(
                        DiagnosticsRpcErrorCodes.InvalidParams,
                        $"Conflicting publicClassNames[{i}] '{trimmed}' and publicClassIds[{i}] {classIds[i]}.");
                }

                names.AddClass(cid, trimmed);
                result[i] = cid;
            }
            else
            {
                if (classIds![i] == 0UL)
                {
                    throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, $"publicClassIds[{i}] must be non-zero.");
                }

                result[i] = new StyleClassId(classIds[i]);
            }
        }

        return result;
    }
}
