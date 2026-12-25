using System.Globalization;
using Ravia.Testing;

namespace Ravia.Diagnostics;

public sealed partial class RaviaDiagnosticsAgent
{
    private const int MaxDroppedOverflowTokens = 64;

    private static readonly HashSet<string> BuiltInPrimitiveNames = new(StringComparer.Ordinal)
    {
        "Box",
        "Row",
        "Col",
        "Text",
        "Button",
        "TextInput",
        "TextArea",
        "ScrollView",
        "Icon",
        "Image",
        "SvgImage",
        "RichText",
        "Popover",
        "Tooltip",
        "SystemMaterial",
        "Canvas",
        "GpuViewport",
        "VideoSurface",
        "NativeHost",
        "LayoutBox",
    };

    private static readonly HashSet<ulong> BuiltInPrimitiveTargetIds = BuildBuiltInPrimitiveTargetIds();

    private static HashSet<ulong> BuildBuiltInPrimitiveTargetIds()
    {
        var set = new HashSet<ulong>();
        foreach (string name in BuiltInPrimitiveNames)
        {
            set.Add(StyleTargetId.ForPrimitive(name).Value);
        }

        return set;
    }

    internal static IReadOnlyCollection<string> BuiltInPrimitiveNamesForTest => BuiltInPrimitiveNames;

    internal static bool IsBuiltInPrimitiveTarget(StyleTargetId targetId) =>
        targetId.IsValid && BuiltInPrimitiveTargetIds.Contains(targetId.Value);

    private static bool TryResolveBuiltInPrimitiveName(string name, out string canonicalName)
    {
        if (string.Equals(name, "Column", StringComparison.Ordinal))
        {
            canonicalName = "Col";
            return true;
        }

        if (BuiltInPrimitiveNames.Contains(name))
        {
            canonicalName = name;
            return true;
        }

        canonicalName = string.Empty;
        return false;
    }

    private static UiTreeNode ResolveOwnerNode(
        UiTreeSnapshot tree,
        UiTreeNode node,
        out uint ownerComp,
        out uint ownerKey)
    {
        UiTreeNode? fallbackNode = null;
        UiTreeNode? walk = node;
        while (walk is not null)
        {
            if (walk.ComponentId != 0u)
            {
                if (walk.StableKey != 0u)
                {
                    ownerComp = walk.ComponentId;
                    ownerKey = walk.StableKey;
                    return walk;
                }

                fallbackNode ??= walk;
            }

            walk = walk.ParentNodeIndex.HasValue ? FindNodeByIndex(tree, walk.ParentNodeIndex.Value) : null;
        }

        if (fallbackNode is not null)
        {
            ownerComp = fallbackNode.ComponentId;
            ownerKey = fallbackNode.StableKey;
            return fallbackNode;
        }

        ownerComp = 0u;
        ownerKey = 0u;
        return node;
    }

    private static StyleTargetId InferLiveTargetId(
        UiTreeNode node,
        UiTreeNode ownerNode,
        uint ownerComp,
        ComponentHost? host,
        RaviaSourceLocation? elemSrc,
        RaviaSourceLocation? callSrc,
        EffectiveStyleNameTable names)
    {
        // 1. If the node's own .ravia source tag (elemSrc inside ownerComp) is present, honor it first so
        //    built-in primitives rendered inside a styled component (e.g. <Button> inside Probe/Card)
        //    keep their own primitive target rather than inheriting the enclosing component's StyleTarget.
        if (elemSrc.HasValue && !string.IsNullOrWhiteSpace(elemSrc.Value.TagName))
        {
            string tag = elemSrc.Value.TagName.Trim();
            if (TryResolveBuiltInPrimitiveName(tag, out string canonicalPrim))
            {
                StyleTargetId primId = StyleTargetId.ForPrimitive(canonicalPrim);
                names.AddTarget(primId, canonicalPrim);
                return primId;
            }

            if (tag.Contains('/', StringComparison.Ordinal))
            {
                StyleTargetId qualifiedId = StyleTargetId.ForQualified(tag);
                names.AddTarget(qualifiedId, tag);
                return qualifiedId;
            }

            // Non-primitive bare element tag inside a component: return uncertain unless it is the component's own root below.
        }

        // 2. If ownerComp declares a StyleTarget, apply it ONLY to the component's root styled node.
        //    Inner sub-elements of styled controls (e.g., AccordionItem header carrying RoleButton) return
        //    StyleTargetId.None so neither root-only rules nor stray Button rules are misreported on them.
        if (host is not null &&
            ownerComp != 0u &&
            host.TryGetComponentStyleTarget(new ComponentId(ownerComp), out StyleTargetId compTarget, out string? compName))
        {
            bool isComponentRoot = host.TryGetComponentStyledRootNodeIndex(new ComponentId(ownerComp), out uint compStyledRootIdx) &&
                (ownerNode.NodeIndex == compStyledRootIdx || node.NodeIndex == compStyledRootIdx);
            if (!isComponentRoot)
            {
                return StyleTargetId.None;
            }

            if (!string.IsNullOrWhiteSpace(compName))
            {
                names.AddTarget(compTarget, compName);
            }
            else if (callSrc.HasValue && !string.IsNullOrWhiteSpace(callSrc.Value.TagName))
            {
                string callTag = callSrc.Value.TagName.Trim();
                if (callTag.Contains('/', StringComparison.Ordinal) &&
                    StyleTargetId.ForQualified(callTag) == compTarget)
                {
                    names.AddTarget(compTarget, callTag);
                }
            }

            return compTarget;
        }

        // 3. When ownerComp has no declared StyleTarget and elemSrc was an unknown bare tag, return uncertain (None).
        if (elemSrc.HasValue && !string.IsNullOrWhiteSpace(elemSrc.Value.TagName))
        {
            return StyleTargetId.None;
        }

        // 4. Fallback when no source tag is available (pure C# Render() primitives): infer from ownerNode flags/kind.
        string? inferredPrimitive = null;
        if ((ownerNode.StyleFlags & StyleFlags.RoleButton) != 0)
        {
            inferredPrimitive = "Button";
        }
        else if ((ownerNode.StyleFlags & StyleFlags.RoleTextInput) != 0)
        {
            inferredPrimitive = "TextInput";
        }
        else if ((ownerNode.StyleFlags & StyleFlags.RoleScrollArea) != 0)
        {
            inferredPrimitive = "ScrollView";
        }
        else if (ownerNode.Kind == ElementKind.Text)
        {
            inferredPrimitive = "Text";
        }
        else if (ownerNode.Kind == ElementKind.Image)
        {
            inferredPrimitive = "Image";
        }

        if (inferredPrimitive is null)
        {
            return StyleTargetId.None;
        }

        StyleTargetId id = StyleTargetId.ForPrimitive(inferredPrimitive);
        names.AddTarget(id, inferredPrimitive);
        return id;
    }

    private static StyleOverride ParseOptionalPatchParam(StyleOverridePatch? patch, string paramName)
    {
        if (patch is null)
        {
            return StyleOverride.None;
        }

        if (!string.IsNullOrEmpty(patch.TailwindClasses))
        {
            if (patch.TailwindClasses.Length > MaxTailwindLength)
            {
                throw new RaviaRpcDispatchException(
                    DiagnosticsRpcErrorCodes.InvalidParams,
                    $"Invalid {paramName}: tailwindClasses exceeds maximum length of {MaxTailwindLength} characters.");
            }

            string[] tokens = patch.TailwindClasses.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length > MaxTailwindTokens)
            {
                throw new RaviaRpcDispatchException(
                    DiagnosticsRpcErrorCodes.InvalidParams,
                    $"Invalid {paramName}: tailwindClasses exceeds maximum of {MaxTailwindTokens} tokens.");
            }
        }

        if (!TailwindStylePatchParser.TryParse(patch, out StyleOverride parsed, out string? error))
        {
            throw new RaviaRpcDispatchException(
                DiagnosticsRpcErrorCodes.InvalidParams,
                $"Invalid {paramName}: {error}");
        }

        return parsed;
    }

    private static void ParseStrictTailwindWithBuckets(
        string tailwindClasses,
        StyleOrigin origin,
        ref StyleOverride basePatch,
        List<EffectiveStyleLocalBucketEntry> buckets)
    {
        if (tailwindClasses.Length > MaxTailwindLength)
        {
            throw new RaviaRpcDispatchException(
                DiagnosticsRpcErrorCodes.InvalidParams,
                $"localClassTailwind exceeds maximum length of {MaxTailwindLength} characters.");
        }

        string[] rawTokens = tailwindClasses.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (rawTokens.Length > MaxTailwindTokens)
        {
            throw new RaviaRpcDispatchException(
                DiagnosticsRpcErrorCodes.InvalidParams,
                $"localClassTailwind exceeds maximum of {MaxTailwindTokens} tokens.");
        }

        var bucketOrder = new List<(StyleConditionBucket State, StyleBreakpointBucket Breakpoint)>();
        var bucketTokens = new Dictionary<(StyleConditionBucket State, StyleBreakpointBucket Breakpoint), List<string>>();
        var bucketOriginals = new Dictionary<(StyleConditionBucket State, StyleBreakpointBucket Breakpoint), List<string>>();

        for (int i = 0; i < rawTokens.Length; i++)
        {
            string token = rawTokens[i];
            if (!TrySplitVariantPrefixes(token, out StyleConditionBucket state, out StyleBreakpointBucket bp, out string coreToken, out _, out string? prefixError))
            {
                throw new RaviaRpcDispatchException(
                    DiagnosticsRpcErrorCodes.InvalidParams,
                    $"Invalid localClassTailwind token '{token}': {prefixError}");
            }

            var key = (state, bp);
            if (!bucketTokens.TryGetValue(key, out List<string>? list))
            {
                list = new List<string>();
                bucketTokens[key] = list;
                bucketOriginals[key] = new List<string>();
                bucketOrder.Add(key);
            }

            list.Add(coreToken);
            bucketOriginals[key].Add(token);
        }

        for (int i = 0; i < bucketOrder.Count; i++)
        {
            (StyleConditionBucket state, StyleBreakpointBucket bp) = bucketOrder[i];
            string combined = string.Join(' ', bucketTokens[(state, bp)]);
            if (!TailwindStylePatchParser.TryParseClasses(combined, out StyleOverride parsed, out string? err))
            {
                throw new RaviaRpcDispatchException(
                    DiagnosticsRpcErrorCodes.InvalidParams,
                    $"Invalid localClassTailwind bucket ({state}/{bp}): {err}");
            }

            if (state == StyleConditionBucket.Base && bp == StyleBreakpointBucket.None)
            {
                basePatch = StyleOverride.Merge(in basePatch, in parsed);
            }
            else
            {
                buckets.Add(new EffectiveStyleLocalBucketEntry(state, bp, origin, parsed, string.Join(' ', bucketOriginals[(state, bp)])));
            }
        }
    }

    private static void ParseLiveRawClass(
        string rawClass,
        IStyleProvider? provider,
        bool allowPublicClasses,
        EffectiveStyleNameTable names,
        ref StyleOverride basePatch,
        List<EffectiveStyleLocalBucketEntry> buckets,
        ref List<StyleClassId>? publicClasses,
        ref List<string>? unparsedTokens)
    {
        var bucketOrder = new List<(StyleConditionBucket State, StyleBreakpointBucket Breakpoint)>();
        var bucketTokens = new Dictionary<(StyleConditionBucket State, StyleBreakpointBucket Breakpoint), List<(string Core, string Raw)>>();

        int parsedTokenCount = 0;
        int droppedCount = 0;
        int droppedOmitted = 0;
        bool limitReached = false;

        // Scan whitespace-delimited tokens cleanly at token boundaries (never splitting a token mid-word, R15).
        int pos = 0;
        int len = rawClass.Length;
        while (pos < len)
        {
            while (pos < len && char.IsWhiteSpace(rawClass[pos]))
            {
                pos++;
            }

            if (pos >= len)
            {
                break;
            }

            int start = pos;
            while (pos < len && !char.IsWhiteSpace(rawClass[pos]))
            {
                pos++;
            }

            int end = pos;
            string token = rawClass.Substring(start, end - start);

            if (limitReached || end > MaxTailwindLength || parsedTokenCount >= MaxTailwindTokens)
            {
                limitReached = true;
                if (droppedCount < MaxDroppedOverflowTokens)
                {
                    unparsedTokens ??= new List<string>();
                    unparsedTokens.Add(token);
                    droppedCount++;
                }
                else
                {
                    droppedOmitted++;
                }

                continue;
            }

            parsedTokenCount++;
            if (!TrySplitVariantPrefixes(token, out StyleConditionBucket state, out StyleBreakpointBucket bp, out string coreToken, out bool hadPrefix, out _))
            {
                unparsedTokens ??= new List<string>();
                unparsedTokens.Add(token);
                continue;
            }

            if (!hadPrefix && allowPublicClasses && provider is not null)
            {
                StyleClassId candidate = StyleClassId.FromName(token);
                if (provider.HasPublicClass(candidate))
                {
                    names.AddClass(candidate, token);
                    publicClasses ??= new List<StyleClassId>();
                    if (!publicClasses.Contains(candidate))
                    {
                        publicClasses.Add(candidate);
                    }

                    continue;
                }
            }

            var key = (state, bp);
            if (!bucketTokens.TryGetValue(key, out List<(string Core, string Raw)>? list))
            {
                list = new List<(string Core, string Raw)>();
                bucketTokens[key] = list;
                bucketOrder.Add(key);
            }

            list.Add((coreToken, token));
        }

        if (droppedOmitted > 0)
        {
            unparsedTokens ??= new List<string>();
            unparsedTokens.Add(string.Create(CultureInfo.InvariantCulture, $"... (+{droppedOmitted} more truncated)"));
        }

        for (int i = 0; i < bucketOrder.Count; i++)
        {
            (StyleConditionBucket state, StyleBreakpointBucket bp) = bucketOrder[i];
            List<(string Core, string Raw)> items = bucketTokens[(state, bp)];

            // Fast path: parse the full bucket together so multi-token gradients and token-order FX clears work verbatim.
            string combined = JoinCoreTokens(items);
            if (TailwindStylePatchParser.TryParseClasses(combined, out StyleOverride parsed, out _))
            {
                RecordLiveRawBucket(state, bp, in parsed, JoinRawTokens(items), ref basePatch, buckets);
                continue;
            }

            // Mixed bucket fallback: retain valid tokens (preserving order & multi-token groups) and surface unrecognized ones.
            var validItems = new List<(string Core, string Raw)>(items.Count);
            for (int t = 0; t < items.Count; t++)
            {
                if (TailwindStylePatchParser.TryParseClasses(items[t].Core, out _, out _))
                {
                    validItems.Add(items[t]);
                }
                else
                {
                    unparsedTokens ??= new List<string>();
                    unparsedTokens.Add(items[t].Raw);
                }
            }

            if (validItems.Count > 0 &&
                TailwindStylePatchParser.TryParseClasses(JoinCoreTokens(validItems), out StyleOverride partialParsed, out _))
            {
                RecordLiveRawBucket(state, bp, in partialParsed, JoinRawTokens(validItems), ref basePatch, buckets);
            }
        }
    }

    private static void RecordLiveRawBucket(
        StyleConditionBucket state,
        StyleBreakpointBucket bp,
        in StyleOverride parsed,
        string selectorText,
        ref StyleOverride basePatch,
        List<EffectiveStyleLocalBucketEntry> buckets)
    {
        if (state == StyleConditionBucket.Base && bp == StyleBreakpointBucket.None)
        {
            basePatch = StyleOverride.Merge(in basePatch, in parsed);
        }
        else
        {
            buckets.Add(new EffectiveStyleLocalBucketEntry(state, bp, StyleOrigin.LocalClass, parsed, selectorText));
        }
    }

    private static string JoinCoreTokens(List<(string Core, string Raw)> items)
    {
        string[] arr = new string[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            arr[i] = items[i].Core;
        }

        return string.Join(' ', arr);
    }

    private static string JoinRawTokens(List<(string Core, string Raw)> items)
    {
        string[] arr = new string[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            arr[i] = items[i].Raw;
        }

        return string.Join(' ', arr);
    }

    private static bool TrySplitVariantPrefixes(
        string token,
        out StyleConditionBucket state,
        out StyleBreakpointBucket breakpoint,
        out string coreToken,
        out bool hadPrefix,
        out string? error)
    {
        state = StyleConditionBucket.Base;
        breakpoint = StyleBreakpointBucket.None;
        hadPrefix = false;
        error = null;
        bool hasState = false;
        bool hasBreakpoint = false;
        ReadOnlySpan<char> remaining = token.AsSpan();

        while (true)
        {
            int colon = remaining.IndexOf(':');
            if (colon < 0)
            {
                break;
            }

            if (colon == 0)
            {
                coreToken = string.Empty;
                error = "Empty variant prefix before ':'.";
                return false;
            }

            ReadOnlySpan<char> prefix = remaining.Slice(0, colon);
            if (prefix.SequenceEqual("hover".AsSpan()) ||
                prefix.SequenceEqual("focus".AsSpan()) ||
                prefix.SequenceEqual("active".AsSpan()) ||
                prefix.SequenceEqual("disabled".AsSpan()))
            {
                if (hasState)
                {
                    coreToken = string.Empty;
                    error = "Duplicate interactive state prefix.";
                    return false;
                }

                hasState = true;
                state = prefix.SequenceEqual("hover".AsSpan()) ? StyleConditionBucket.Hover
                    : prefix.SequenceEqual("focus".AsSpan()) ? StyleConditionBucket.Focus
                    : prefix.SequenceEqual("active".AsSpan()) ? StyleConditionBucket.Active
                    : StyleConditionBucket.Disabled;
            }
            else if (prefix.SequenceEqual("sm".AsSpan()) ||
                     prefix.SequenceEqual("md".AsSpan()) ||
                     prefix.SequenceEqual("lg".AsSpan()) ||
                     prefix.SequenceEqual("xl".AsSpan()))
            {
                if (hasBreakpoint)
                {
                    coreToken = string.Empty;
                    error = "Duplicate responsive breakpoint prefix.";
                    return false;
                }

                hasBreakpoint = true;
                breakpoint = prefix.SequenceEqual("sm".AsSpan()) ? StyleBreakpointBucket.Sm
                    : prefix.SequenceEqual("md".AsSpan()) ? StyleBreakpointBucket.Md
                    : prefix.SequenceEqual("lg".AsSpan()) ? StyleBreakpointBucket.Lg
                    : StyleBreakpointBucket.Xl;
            }
            else
            {
                break;
            }

            hadPrefix = true;
            remaining = remaining.Slice(colon + 1);
        }

        if (remaining.IsEmpty)
        {
            coreToken = string.Empty;
            error = "Missing utility token after variant prefix.";
            return false;
        }

        coreToken = hadPrefix ? remaining.ToString() : token;
        return true;
    }

    private static SystemColorScheme InferEffectiveColorScheme(in ThemePalette palette, SystemColorScheme fallbackOsScheme)
    {
        ThemeColorRgba bg = palette.Resolve(ColorToken.FromTheme(ThemeColorId.AppBackground));
        if (!float.IsFinite(bg.R) || !float.IsFinite(bg.G) || !float.IsFinite(bg.B) || bg.A <= 0f)
        {
            return fallbackOsScheme;
        }

        float luma = (0.2126f * bg.R) + (0.7152f * bg.G) + (0.0722f * bg.B);
        return luma < 0.5f ? SystemColorScheme.Dark : SystemColorScheme.Light;
    }
}
