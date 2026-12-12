using System.Reflection;
using System.Reflection.Metadata;
using System.Text.Json;

namespace Ravia.Diagnostics;

public sealed partial class RaviaDiagnosticsAgent
{
    private const int MaxMetadataDeltaBytes = 4 * 1024 * 1024;

    private async Task<JsonElement> HandleGetHotReloadStatusRpcAsync(CancellationToken ct)
    {
        DiagnosticsHotReloadStatus status = await RunOnUiAsync(BuildHotReloadStatusOnUi, ct).ConfigureAwait(false);
        return ToElement(status, RaviaDiagnosticsJsonContext.Default.DiagnosticsHotReloadStatus);
    }

    private async Task<JsonElement> HandleTriggerHotReloadRpcAsync(CancellationToken ct)
    {
        RpcHotReloadTriggerResult result = await RunOnUiAsync(TriggerHotReloadOnUi, ct).ConfigureAwait(false);
        return ToElement(result, RaviaDiagnosticsJsonContext.Default.RpcHotReloadTriggerResult);
    }

    private async Task<JsonElement> HandleApplyMetadataDeltaRpcAsync(JsonElement? rawParams, CancellationToken ct)
    {
        RpcApplyMetadataDeltaParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcApplyMetadataDeltaParams);
        if (p.Mvid == Guid.Empty)
        {
            throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, "Parameter 'mvid' must be a non-empty GUID.");
        }

        byte[] metadataBytes = DecodeBase64Delta(p.MetadataDeltaBase64, "metadataDeltaBase64", required: true);
        byte[] ilBytes = DecodeBase64Delta(p.IlDeltaBase64, "ilDeltaBase64", required: true);
        byte[] pdbBytes = DecodeBase64Delta(p.PdbDeltaBase64, "pdbDeltaBase64", required: false);

        Assembly? targetAssembly = FindLoadedAssemblyByMvid(p.Mvid);
        if (targetAssembly is null)
        {
            throw new RaviaRpcDispatchException(
                DiagnosticsRpcErrorCodes.InvalidParams,
                $"No loaded assembly matches MVID '{p.Mvid:D}'.");
        }

        if (!MetadataUpdater.IsSupported)
        {
            throw new RaviaRpcDispatchException(
                DiagnosticsRpcErrorCodes.NotSupported,
                "MetadataUpdater.IsSupported is false in this runtime; metadata deltas require a Debug/CoreCLR host.");
        }

        RpcHotReloadTriggerResult result = await RunOnUiAsync(() =>
        {
            MetadataUpdater.ApplyUpdate(targetAssembly, metadataBytes, ilBytes, pdbBytes);
            return TriggerHotReloadOnUi();
        }, ct).ConfigureAwait(false);

        return ToElement(result, RaviaDiagnosticsJsonContext.Default.RpcHotReloadTriggerResult);
    }

    private async Task<JsonElement> HandleApplySourceStylePatchRpcAsync(JsonElement? rawParams, CancellationToken ct)
    {
        RpcApplySourceStylePatchParams p = ReadParams(rawParams, RaviaDiagnosticsJsonContext.Default.RpcApplySourceStylePatchParams);
        if (string.IsNullOrWhiteSpace(p.FilePath))
        {
            throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, "Parameter 'filePath' must be non-empty.");
        }

        if (p.Line <= 0)
        {
            throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, "Parameter 'line' must be >= 1.");
        }

        string newClasses = p.NewClasses ?? string.Empty;
        RpcApplySourceStylePatchResult result = await RunOnUiAsync(
            () => ApplySourceStylePatchOnUi(p.FilePath, p.Line, newClasses, p.BaselineClasses),
            ct).ConfigureAwait(false);
        return ToElement(result, RaviaDiagnosticsJsonContext.Default.RpcApplySourceStylePatchResult);
    }

    private DiagnosticsHotReloadStatus BuildHotReloadStatusOnUi()
    {
        ComponentHost? host = _controller.Scene.DiagnosticsComponentHost;
        return new DiagnosticsHotReloadStatus(
            UpdateCount: RaviaHotReloadRegistry.UpdateCount,
            HotReloadGeneration: host?.HotReloadGeneration ?? 0L,
            MetadataUpdaterSupported: MetadataUpdater.IsSupported,
            ActiveComponentCount: host?.ActiveCount ?? 0);
    }

    private RpcHotReloadTriggerResult TriggerHotReloadOnUi()
    {
        RaviaHotReloadRegistry.NotifyHotReload(null);

        ComponentHost? host = _controller.Scene.DiagnosticsComponentHost;
        int invalidated = 0;
        if (host is not null)
        {
            long genBefore = host.HotReloadGeneration;
            if (!host.DrainPendingHotReload())
            {
                invalidated = host.InvalidateForHotReload(null);
            }
            else
            {
                invalidated = host.HotReloadGeneration > genBefore ? host.ActiveCount : 0;
            }
        }

        _controller.MarkDirty();
        StepIfManualClockOnUi();

        return new RpcHotReloadTriggerResult(
            UpdateCount: RaviaHotReloadRegistry.UpdateCount,
            HotReloadGeneration: host?.HotReloadGeneration ?? 0L,
            InvalidatedComponentCount: invalidated);
    }

    private RpcApplySourceStylePatchResult ApplySourceStylePatchOnUi(
        string filePath,
        int line,
        string newClasses,
        string? explicitBaselineClasses)
    {
        ComponentHost? host = _controller.Scene.DiagnosticsComponentHost;
        if (host is null)
        {
            return new RpcApplySourceStylePatchResult(0, RequiresRebuild: true, Reason: "Hosted scene does not expose a ComponentHost.");
        }

        // If an explicit baseline was supplied, classify up front so non-resettable edits fail fast even when no node is mounted.
        if (explicitBaselineClasses is not null &&
            !TryBuildResettableSourcePatch(explicitBaselineClasses, newClasses, out _, out _, out _, out string? earlyReason))
        {
            return new RpcApplySourceStylePatchResult(0, RequiresRebuild: true, Reason: earlyReason);
        }

        EnsureFreshFrameIfDirtyOnUi();
        string normalizedQueryPath = NormalizeSourcePath(filePath);
        ReadOnlySpan<ElementNode> nodes = _controller.Arena.ActiveNodes;

        var matchedTargets = new List<(uint CompId, uint StableKey, string BaselineClasses)>(4);
        var seen = new HashSet<(uint CompId, uint StableKey)>();

        for (int i = 0; i < nodes.Length; i++)
        {
            ref readonly ElementNode node = ref nodes[i];
            if (node.ComponentId == 0 || node.StableKey == 0)
            {
                continue;
            }

            if (!seen.Add((node.ComponentId, node.StableKey)))
            {
                continue;
            }

            if (!host.TryResolveNodeSource(node.ComponentId, node.StableKey, out _, out RaviaSourceLocation? elemSrc, out _))
            {
                continue;
            }

            if (elemSrc is not { } src || src.Line != line)
            {
                continue;
            }

            if (!SourcePathsMatch(normalizedQueryPath, NormalizeSourcePath(src.FilePath)))
            {
                continue;
            }

            string baseline = explicitBaselineClasses ?? src.RawClass ?? string.Empty;
            matchedTargets.Add((node.ComponentId, node.StableKey, baseline));
        }

        if (matchedTargets.Count == 0)
        {
            return new RpcApplySourceStylePatchResult(
                0,
                RequiresRebuild: false,
                Reason: $"No mounted elements matched '{filePath}:{line}'.");
        }

        // Validate every matched target before mutating any node so partial failures stay atomic.
        var compiledPatches = new List<(uint CompId, uint StableKey, bool Clear, StyleOverride Override, StyleOverridePatch? Wire)>(matchedTargets.Count);
        for (int i = 0; i < matchedTargets.Count; i++)
        {
            (uint compId, uint stableKey, string baseline) = matchedTargets[i];
            if (!TryBuildResettableSourcePatch(baseline, newClasses, out StyleOverride ov, out StyleOverridePatch? wire, out bool clear, out string? reason))
            {
                return new RpcApplySourceStylePatchResult(0, RequiresRebuild: true, Reason: reason);
            }

            compiledPatches.Add((compId, stableKey, clear, ov, wire));
        }

        for (int i = 0; i < compiledPatches.Count; i++)
        {
            (uint compId, uint stableKey, bool clear, StyleOverride ov, StyleOverridePatch? wire) = compiledPatches[i];
            if (clear)
            {
                _ = host.ClearDiagnosticsStyleOverride(new ComponentId(compId), stableKey);
                _ = _activeOverridePatches.Remove((compId, stableKey));
                PublishStyleOverrideChanged(compId, stableKey, clearedAll: false, hasOverride: false, patch: null);
            }
            else
            {
                host.SetDiagnosticsStyleOverride(new ComponentId(compId), stableKey, in ov);
                if (wire is not null)
                {
                    _activeOverridePatches[(compId, stableKey)] = wire;
                }

                PublishStyleOverrideChanged(compId, stableKey, clearedAll: false, hasOverride: true, patch: wire);
            }
        }

        _controller.MarkDirty();
        StepIfManualClockOnUi();
        return new RpcApplySourceStylePatchResult(compiledPatches.Count, RequiresRebuild: false, Reason: null);
    }

    /// <summary>
    /// Classifies a <c>Class="..."</c> diff from <paramref name="baselineClasses"/> to <paramref name="newClasses"/>
    /// into either a resettable live <see cref="StyleOverride"/> (explicitly zeroing/clearing removed scalar tokens)
    /// or a rebuild requirement when non-resettable flex/alignment/shadow/variant tokens changed.
    /// </summary>
    /// <param name="baselineClasses">Original compiled Tailwind classes.</param>
    /// <param name="newClasses">Updated Tailwind classes.</param>
    /// <param name="styleOverride">Compiled <see cref="StyleOverride"/> when fast-patchable.</param>
    /// <param name="wirePatch">Wire-serializable <see cref="StyleOverridePatch"/> when fast-patchable.</param>
    /// <param name="clearOverride"><c>true</c> when <paramref name="newClasses"/> matches <paramref name="baselineClasses"/> and any active override should be cleared.</param>
    /// <param name="requiresRebuildReason">Human-readable reason when returning <c>false</c>.</param>
    /// <returns><c>true</c> when the diff is safely representable as a resettable scalar live override; otherwise <c>false</c>.</returns>
    public static bool TryBuildResettableSourcePatch(
        string baselineClasses,
        string newClasses,
        out StyleOverride styleOverride,
        out StyleOverridePatch? wirePatch,
        out bool clearOverride,
        out string? requiresRebuildReason)
    {
        styleOverride = StyleOverride.Empty;
        wirePatch = null;
        clearOverride = false;
        requiresRebuildReason = null;

        string[] baselineTokens = SplitClassTokens(baselineClasses);
        string[] newTokens = SplitClassTokens(newClasses);

        var baselineSet = new HashSet<string>(baselineTokens, StringComparer.Ordinal);
        var newSet = new HashSet<string>(newTokens, StringComparer.Ordinal);

        var removed = new List<string>();
        for (int i = 0; i < baselineTokens.Length; i++)
        {
            if (!newSet.Contains(baselineTokens[i]))
            {
                removed.Add(baselineTokens[i]);
            }
        }

        var added = new List<string>();
        for (int i = 0; i < newTokens.Length; i++)
        {
            if (!baselineSet.Contains(newTokens[i]))
            {
                added.Add(newTokens[i]);
            }
        }

        if (added.Count == 0 && removed.Count == 0)
        {
            clearOverride = true;
            return true;
        }

        var touchedGroups = new HashSet<ScalarPropertyGroup>();
        var resetTokens = new List<string>();
        var newGroupsPresent = new HashSet<ScalarPropertyGroup>();

        for (int i = 0; i < newTokens.Length; i++)
        {
            if (TryClassifyResettableScalarToken(newTokens[i], out ScalarPropertyGroup grp, out _))
            {
                newGroupsPresent.Add(grp);
            }
        }

        for (int i = 0; i < removed.Count; i++)
        {
            string tok = removed[i];
            if (tok.IndexOf(':') >= 0)
            {
                requiresRebuildReason = $"Removed variant token '{tok}' requires rebuild.";
                return false;
            }

            if (!TryClassifyResettableScalarToken(tok, out ScalarPropertyGroup grp, out string? resetToken))
            {
                requiresRebuildReason = $"Removed token '{tok}' is outside the resettable scalar subset.";
                return false;
            }

            if (!TailwindStylePatchParser.TryParseClasses(tok, out _, out string? removedErr))
            {
                requiresRebuildReason = removedErr ?? $"Removed token '{tok}' is outside StyleOverridePatch's supported scalar grammar.";
                return false;
            }

            if (resetToken is null && !newGroupsPresent.Contains(grp))
            {
                requiresRebuildReason = $"Removed token '{tok}' cannot be reset without a replacement token; requires rebuild.";
                return false;
            }

            touchedGroups.Add(grp);
            if (resetToken is not null && !resetTokens.Contains(resetToken, StringComparer.Ordinal))
            {
                resetTokens.Add(resetToken);
            }
        }

        for (int i = 0; i < added.Count; i++)
        {
            string tok = added[i];
            if (tok.IndexOf(':') >= 0)
            {
                requiresRebuildReason = $"Added variant token '{tok}' requires rebuild.";
                return false;
            }

            if (!TryClassifyResettableScalarToken(tok, out ScalarPropertyGroup grp, out _))
            {
                requiresRebuildReason = $"Added token '{tok}' is outside the resettable scalar subset.";
                return false;
            }

            if (!TailwindStylePatchParser.TryParseClasses(tok, out _, out string? singleErr))
            {
                requiresRebuildReason = singleErr ?? $"Added token '{tok}' is unsupported for live hot-patch.";
                return false;
            }

            touchedGroups.Add(grp);
        }

        var combined = new List<string>(resetTokens.Count + newTokens.Length);
        combined.AddRange(resetTokens);

        for (int i = 0; i < newTokens.Length; i++)
        {
            string tok = newTokens[i];
            if (TryClassifyResettableScalarToken(tok, out ScalarPropertyGroup grp, out _) &&
                touchedGroups.Contains(grp))
            {
                combined.Add(tok);
            }
        }

        if (combined.Count == 0)
        {
            clearOverride = true;
            return true;
        }

        string combinedClasses = string.Join(' ', combined);
        if (!TailwindStylePatchParser.TryParseClasses(combinedClasses, out styleOverride, out string? parseError))
        {
            requiresRebuildReason = parseError ?? $"Failed to parse style patch '{combinedClasses}'.";
            return false;
        }

        wirePatch = new StyleOverridePatch { TailwindClasses = combinedClasses };
        return true;
    }

    internal static string NormalizeSourcePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        string normalized = path.Trim().Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        if (normalized.StartsWith("/private/var/", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("/private/tmp/", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized["/private".Length..];
        }

        return normalized;
    }

    internal static bool SourcePathsMatch(string normalizedQuery, string normalizedSource)
    {
        if (normalizedQuery.Length == 0 || normalizedSource.Length == 0)
        {
            return false;
        }

        if (string.Equals(normalizedQuery, normalizedSource, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return EndsWithSegment(normalizedQuery, normalizedSource) ||
            EndsWithSegment(normalizedSource, normalizedQuery);
    }

    private static bool EndsWithSegment(string fullPath, string suffix)
    {
        if (fullPath.Length <= suffix.Length || !fullPath.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        char boundary = fullPath[fullPath.Length - suffix.Length - 1];
        return boundary == '/';
    }

    private static byte[] DecodeBase64Delta(string? base64, string paramName, bool required)
    {
        if (string.IsNullOrEmpty(base64))
        {
            if (required)
            {
                throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, $"Parameter '{paramName}' must be a non-empty Base64 string.");
            }

            return Array.Empty<byte>();
        }

        // Upper-bound decoded size check before allocation (4 Base64 chars -> 3 bytes).
        long maxEncodedLen = ((long)MaxMetadataDeltaBytes / 3L + 2L) * 4L;
        if (base64.Length > maxEncodedLen)
        {
            throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, $"Parameter '{paramName}' exceeds the 4 MiB delta limit.");
        }

        byte[] buffer = new byte[((base64.Length * 3) / 4) + 3];
        if (!Convert.TryFromBase64String(base64, buffer, out int bytesWritten))
        {
            throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, $"Parameter '{paramName}' is not valid Base64.");
        }

        if (bytesWritten > MaxMetadataDeltaBytes)
        {
            throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, $"Parameter '{paramName}' exceeds the 4 MiB decoded limit.");
        }

        if (bytesWritten == 0 && required)
        {
            throw new RaviaRpcDispatchException(DiagnosticsRpcErrorCodes.InvalidParams, $"Parameter '{paramName}' decoded to 0 bytes.");
        }

        if (bytesWritten == buffer.Length)
        {
            return buffer;
        }

        byte[] trimmed = new byte[bytesWritten];
        Buffer.BlockCopy(buffer, 0, trimmed, 0, bytesWritten);
        return trimmed;
    }

    private static Assembly? FindLoadedAssemblyByMvid(Guid mvid)
    {
        Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
        for (int i = 0; i < assemblies.Length; i++)
        {
            try
            {
                if (assemblies[i].ManifestModule.ModuleVersionId == mvid)
                {
                    return assemblies[i];
                }
            }
            catch
            {
                // Ignore dynamic or partially loaded modules without a stable manifest MVID.
            }
        }

        return null;
    }

    private static string[] SplitClassTokens(string classes) =>
        string.IsNullOrWhiteSpace(classes)
            ? Array.Empty<string>()
            : classes.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    internal enum ScalarPropertyGroup : byte
    {
        Padding,
        Margin,
        Gap,
        Width,
        Height,
        BorderRadius,
        BorderWidth,
        Background,
        BorderColor,
        TextColor,
        FontSize,
        FontWeight,
        Opacity,
        Display,
    }

    internal static bool TryClassifyResettableScalarToken(
        string token,
        out ScalarPropertyGroup group,
        out string? resetToken)
    {
        group = default;
        resetToken = null;
        if (string.IsNullOrWhiteSpace(token) || token.IndexOf(':') >= 0)
        {
            return false;
        }

        if (token.StartsWith("p-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Padding; resetToken = "p-0"; return true; }
        if (token.StartsWith("px-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Padding; resetToken = "px-0"; return true; }
        if (token.StartsWith("py-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Padding; resetToken = "py-0"; return true; }
        if (token.StartsWith("pt-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Padding; resetToken = "pt-0"; return true; }
        if (token.StartsWith("pr-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Padding; resetToken = "pr-0"; return true; }
        if (token.StartsWith("pb-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Padding; resetToken = "pb-0"; return true; }
        if (token.StartsWith("pl-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Padding; resetToken = "pl-0"; return true; }

        if (token.StartsWith("m-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Margin; resetToken = "m-0"; return true; }
        if (token.StartsWith("mx-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Margin; resetToken = "mx-0"; return true; }
        if (token.StartsWith("my-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Margin; resetToken = "my-0"; return true; }
        if (token.StartsWith("mt-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Margin; resetToken = "mt-0"; return true; }
        if (token.StartsWith("mr-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Margin; resetToken = "mr-0"; return true; }
        if (token.StartsWith("mb-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Margin; resetToken = "mb-0"; return true; }
        if (token.StartsWith("ml-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Margin; resetToken = "ml-0"; return true; }

        if (token.StartsWith("gap-x-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Gap; resetToken = "gap-x-0"; return true; }
        if (token.StartsWith("gap-y-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Gap; resetToken = "gap-y-0"; return true; }
        if (token.StartsWith("gap-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Gap; resetToken = "gap-0"; return true; }

        if (token.StartsWith("w-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Width; resetToken = "w-auto"; return true; }
        if (token.StartsWith("h-", StringComparison.Ordinal)) { group = ScalarPropertyGroup.Height; resetToken = "h-auto"; return true; }

        if (token == "rounded" || token.StartsWith("rounded-", StringComparison.Ordinal))
        {
            group = ScalarPropertyGroup.BorderRadius;
            resetToken = "rounded-none";
            return true;
        }

        if (token is "border" or "border-0" or "border-2" or "border-4" ||
            IsBracketPxOrPtToken(token, "border-["))
        {
            group = ScalarPropertyGroup.BorderWidth;
            resetToken = "border-0";
            return true;
        }

        if (token.StartsWith("border-", StringComparison.Ordinal))
        {
            // Directional border widths/colors (border-t-*, border-b-*, etc.) and non-color bracket tokens are outside uniform BorderColor.
            if ((token.StartsWith("border-[", StringComparison.Ordinal) && !token.StartsWith("border-[#", StringComparison.Ordinal)) ||
                token.StartsWith("border-t", StringComparison.Ordinal) && (token.Length == 8 || token[8] == '-') ||
                token.StartsWith("border-r", StringComparison.Ordinal) && (token.Length == 8 || token[8] == '-') ||
                token.StartsWith("border-b", StringComparison.Ordinal) && (token.Length == 8 || token[8] == '-') ||
                token.StartsWith("border-l", StringComparison.Ordinal) && (token.Length == 8 || token[8] == '-') ||
                token.StartsWith("border-s", StringComparison.Ordinal) && (token.Length == 8 || token[8] == '-') ||
                token.StartsWith("border-e", StringComparison.Ordinal) && (token.Length == 8 || token[8] == '-'))
            {
                return false;
            }

            group = ScalarPropertyGroup.BorderColor;
            resetToken = "border-transparent";
            return true;
        }

        if (token.StartsWith("bg-", StringComparison.Ordinal))
        {
            if (token.StartsWith("bg-gradient-", StringComparison.Ordinal) ||
                token.StartsWith("bg-linear-", StringComparison.Ordinal) ||
                token.StartsWith("bg-radial-", StringComparison.Ordinal) ||
                token is "bg-radial" or "bg-none")
            {
                return false;
            }

            group = ScalarPropertyGroup.Background;
            resetToken = "bg-transparent";
            return true;
        }

        if (token.StartsWith("opacity-", StringComparison.Ordinal))
        {
            group = ScalarPropertyGroup.Opacity;
            resetToken = "opacity-100";
            return true;
        }

        if (token is "hidden" or "block")
        {
            group = ScalarPropertyGroup.Display;
            resetToken = "block";
            return true;
        }

        if (token is "font-thin" or "font-extralight" or "font-light" or "font-normal" or "font-medium" or "font-semibold" or "font-bold" or "font-extrabold" or "font-black")
        {
            group = ScalarPropertyGroup.FontWeight;
            resetToken = "font-normal";
            return true;
        }

        if (token is "text-xs" or "text-sm" or "text-base" or "text-lg" or "text-xl" or "text-2xl" or "text-3xl" ||
            IsBracketPxOrPtToken(token, "text-["))
        {
            group = ScalarPropertyGroup.FontSize;
            resetToken = null;
            return true;
        }

        if (token.StartsWith("text-", StringComparison.Ordinal))
        {
            if ((token.StartsWith("text-[", StringComparison.Ordinal) && !token.StartsWith("text-[#", StringComparison.Ordinal)) ||
                token is "text-left" or "text-center" or "text-right" or "text-start" or "text-end" or "text-fade" or "text-ellipsis" or "text-clip" or "text-nowrap" or "text-wrap" or "text-scale-none")
            {
                return false;
            }

            group = ScalarPropertyGroup.TextColor;
            resetToken = null;
            return true;
        }

        return false;
    }

    private static bool IsBracketPxOrPtToken(string token, string prefix)
    {
        if (!token.StartsWith(prefix, StringComparison.Ordinal) || !token.EndsWith(']') || token.Length <= prefix.Length + 1)
        {
            return false;
        }

        ReadOnlySpan<char> inner = token.AsSpan(prefix.Length, token.Length - prefix.Length - 1);
        if (inner.EndsWith("px", StringComparison.Ordinal) || inner.EndsWith("pt", StringComparison.Ordinal))
        {
            inner = inner[..^2];
        }

        return float.TryParse(inner, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) &&
            float.IsFinite(v) && v >= 0f;
    }
}
