using System.Globalization;
using Ravia.Host;

namespace Ravia.Testing;

public partial class RaviaTestHost
{
    /// <summary>Finds the topmost visible, non-occluded element matching <paramref name="stableKey"/> (in-process helper).</summary>
    public UiElementRef? FindByStableKey(uint stableKey)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        UiTreeSnapshot tree = GetTree();
        UiTreeNode? best = null;
        VisitAll(tree, n =>
        {
            if (n.IsVisible && !n.IsOccludedByModal && n.StableKey == stableKey)
            {
                if (best is null || n.OverlayLayer > best.OverlayLayer)
                {
                    best = n;
                }
            }
        });
        return best?.ToElementRef();
    }

    /// <summary>
    /// Finds the topmost visible, non-occluded element matching (<paramref name="componentId"/>, <paramref name="stableKey"/>),
    /// returning <c>null</c> when either value is <c>0</c> or no matching visible element exists.
    /// </summary>
    public UiElementRef? FindByIdentity(ComponentId componentId, uint stableKey) =>
        FindByIdentity(componentId.Value, stableKey);

    /// <summary>
    /// Finds the topmost visible, non-occluded element matching raw (<paramref name="componentId"/>, <paramref name="stableKey"/>),
    /// returning <c>null</c> when either value is <c>0</c> or no matching visible element exists.
    /// </summary>
    public UiElementRef? FindByIdentity(uint componentId, uint stableKey)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (componentId == 0u || stableKey == 0u)
        {
            return null;
        }

        UiTreeSnapshot tree = GetTree();
        UiTreeNode? best = null;
        VisitAll(tree, n =>
        {
            if (n.IsVisible && !n.IsOccludedByModal && n.ComponentId == componentId && n.StableKey == stableKey)
            {
                if (best is null || n.OverlayLayer > best.OverlayLayer)
                {
                    best = n;
                }
            }
        });
        return best?.ToElementRef();
    }

    /// <summary>
    /// Finds all visible, non-occluded elements matching <paramref name="stableKey"/> in visual tree order,
    /// returning an empty list when <paramref name="stableKey"/> is <c>0</c>.
    /// </summary>
    public IReadOnlyList<UiElementRef> FindAllByStableKey(uint stableKey)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (stableKey == 0u)
        {
            return Array.Empty<UiElementRef>();
        }

        UiTreeSnapshot tree = GetTree();
        var matches = new List<UiElementRef>();
        VisitAll(tree, n =>
        {
            if (n.IsVisible && !n.IsOccludedByModal && n.StableKey == stableKey)
            {
                matches.Add(n.ToElementRef());
            }
        });
        return matches;
    }

    /// <summary>
    /// Scans the active <see cref="FrameArena"/> for the first duplicate interactive or measured-canvas
    /// (<see cref="ElementKind.Canvas"/>) target identity (<c>0 B</c> GC).
    /// </summary>
    public bool TryFindDuplicateTarget(out DuplicateTargetDiagnostic diagnostic)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return DuplicateTargetDiagnostics.TryFind(_arena.ActiveNodes, out diagnostic);
    }

    /// <summary>
    /// Asserts that the active <see cref="FrameArena"/> contains no duplicate interactive or measured-canvas
    /// (<see cref="ElementKind.Canvas"/>) target identities, throwing <see cref="RaviaAssertionException"/> on collision.
    /// </summary>
    public void AssertNoDuplicateTargets()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (DuplicateTargetDiagnostics.TryFind(_arena.ActiveNodes, out DuplicateTargetDiagnostic diag))
        {
            throw new RaviaAssertionException(string.Create(
                CultureInfo.InvariantCulture,
                $"Duplicate target detected for ComponentId={diag.OwnerId.Value}, StableKey={diag.StableKey}: " +
                $"FirstNodeIndex={diag.FirstNodeIndex} ({diag.FirstKind}) collides with " +
                $"DuplicateNodeIndex={diag.DuplicateNodeIndex} ({diag.DuplicateKind})."));
        }
    }

    /// <inheritdoc />
    public Task<UiElementRef?> FindByKeyAsync(string key, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrEmpty(key);
        ObjectDisposedException.ThrowIf(_disposed, this);
        IReadOnlyList<UiElementRef> all = FindAllByKeyCore(key);
        return Task.FromResult(SelectTopmost(all));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<UiElementRef>> FindAllByKeyAsync(string key, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrEmpty(key);
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Task.FromResult(FindAllByKeyCore(key));
    }

    /// <inheritdoc />
    public Task<UiElementRef?> FindByTextAsync(
        string text,
        TextMatchMode matchMode = TextMatchMode.Exact,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrEmpty(text);
        ObjectDisposedException.ThrowIf(_disposed, this);
        IReadOnlyList<UiElementRef> all = FindAllByTextCore(text, matchMode);
        return Task.FromResult(SelectTopmost(all));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<UiElementRef>> FindAllByTextAsync(
        string text,
        TextMatchMode matchMode = TextMatchMode.Exact,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrEmpty(text);
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Task.FromResult(FindAllByTextCore(text, matchMode));
    }

    /// <inheritdoc />
    public Task<UiElementRef?> FindByAriaLabelAsync(string label, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrEmpty(label);
        ObjectDisposedException.ThrowIf(_disposed, this);
        UiTreeSnapshot tree = GetTree();
        var matches = new List<UiElementRef>();
        VisitAll(tree, n =>
        {
            if (n.IsVisible && !n.IsOccludedByModal && string.Equals(n.AriaLabel, label, StringComparison.Ordinal))
            {
                matches.Add(n.ToElementRef());
            }
        });
        return Task.FromResult(SelectTopmost(matches));
    }

    /// <inheritdoc />
    public Task<UiElementRef?> FindByRoleAsync(
        AccessibilityRole role,
        string? label = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        UiTreeSnapshot tree = GetTree();
        var matches = new List<UiElementRef>();
        VisitAll(tree, n =>
        {
            if (!n.IsVisible || n.IsOccludedByModal || n.Role != role)
            {
                return;
            }

            if (label is not null)
            {
                bool labelMatches =
                    string.Equals(n.AriaLabel, label, StringComparison.Ordinal) ||
                    string.Equals(n.Text, label, StringComparison.Ordinal) ||
                    HasDirectOrDescendantTextMatch(n, label, TextMatchMode.Exact);
                if (!labelMatches)
                {
                    return;
                }
            }

            matches.Add(n.ToElementRef());
        });
        return Task.FromResult(SelectTopmost(matches));
    }

    /// <inheritdoc />
    public Task SetViewportAsync(
        float logicalWidth,
        float logicalHeight,
        float dpiScale = 1f,
        InputModality? modality = null,
        SafeAreaInsets? safeArea = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ViewportMetrics currentMetrics = _controller.CurrentMetrics;
        InputModality nextModality = modality ?? _currentModality;
        SafeAreaInsets nextSafeArea = safeArea ?? currentMetrics.SafeArea;
        ViewportMetrics nextMetrics = ViewportMetrics.FromLogical(
            logicalWidth,
            logicalHeight,
            dpiScale,
            nextSafeArea,
            nextModality,
            currentMetrics.PrimaryDisplayFeature,
            currentMetrics.HasDisplayFeature);

        RunWithUiContext(() =>
        {
            _currentModality = nextModality;
            _controller.UpdateActiveInputModality(nextModality);
            FrameStepResult step = _controller.HandleResize(nextMetrics);
            _ = ApplyPendingAutoFallbackCapabilityDowngrade();
            if (step.Kind is FrameStepKind.FullRender or FrameStepKind.CachedThemeRedraw or FrameStepKind.CachedViewportRedraw or FrameStepKind.CachedVideoRedraw)
            {
                _lastStats = step.Stats;
            }

            DrainUiQueue();
            if (_controller.IsDirty)
            {
                _ = StepControllerWithMetrics();
            }
        });

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetThemeAsync(RaviaThemeMode mode, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_appearanceHandle is not null)
        {
            _ = _appearanceHandle.SetColorScheme(mode == RaviaThemeMode.Light ? ColorScheme.Light : ColorScheme.Dark);
            _ = Pump();
            if (_appearanceCoordinator is not null)
            {
                ThemePalette resolved = _appearanceCoordinator.ResolvePalette(
                    _appearanceHandle.ActiveProvider,
                    _appearanceHandle.Current.EffectiveColorScheme);
                ThemePalette current = _controller.ActivePalette;
                if (!HostAppearanceCoordinator.ThemePalettesEqual(in current, in resolved))
                {
                    _ = SetTheme(in resolved);
                }
            }

            return Task.CompletedTask;
        }

        ThemePalette palette = mode == RaviaThemeMode.Light
            ? (_options.LightPalette ?? ThemePalettes.Light)
            : (_options.DarkPalette ?? ThemePalettes.Dark);
        _ = SetTheme(in palette);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Switches <see cref="ILocalization.CurrentCulture"/> on the host's attached localization service
    /// and pumps a frame so reactive culture-epoch invalidation takes effect deterministically.
    /// </summary>
    public FrameStepResult SetCulture(string culture)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ILocalization loc = _componentHost.Localization
            ?? throw new InvalidOperationException("Cannot call SetCulture because no ILocalization is configured on RaviaTestHostOptions.");
        loc.SetCulture(culture);
        return Pump();
    }

    /// <inheritdoc />
    public Task<SettleResult> WaitForSettledAsync(SettleOptions? options = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(PumpAndSettle(options, ct));
    }

    /// <inheritdoc />
    public Task<UiTreeSnapshot> GetTreeAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(GetTree());
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<RuntimeErrorRecord>> GetRuntimeErrorsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_errorLock)
        {
            IReadOnlyList<RuntimeErrorRecord> copy = _runtimeErrors.Count == 0
                ? Array.Empty<RuntimeErrorRecord>()
                : _runtimeErrors.ToArray();
            return Task.FromResult(copy);
        }
    }

    /// <inheritdoc />
    public Task<FrameMetricsSnapshot> GetFrameMetricsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(GetFrameMetrics());
    }

    /// <inheritdoc />
    public Task<RgbaImage> CaptureScreenshotAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        RgbaImage? image = RunWithUiContext(() =>
        {
            DrainUiQueue();
            EnsureRendererActivated(out bool newlyActivated);
            if (newlyActivated || !_renderer.HasValidReadback || _controller.IsDirty)
            {
                _controller.MarkDirty();
                _ = StepControllerWithMetrics();
            }

            return _renderer.CopyReadbackImage();
        });
        if (image is null)
        {
            throw new RaviaAssertionException(
                "CaptureScreenshotAsync failed because a runtime error occurred during headless GPU rendering (inspect GetRuntimeErrorsAsync for details).");
        }

        return Task.FromResult(image);
    }

    /// <inheritdoc />
    public async Task<byte[]> CapturePngAsync(CancellationToken ct = default)
    {
        RgbaImage image = await CaptureScreenshotAsync(ct).ConfigureAwait(false);
        return PngCodec.EncodeRgba8(image);
    }

    private IReadOnlyList<UiElementRef> FindAllByKeyCore(string key)
    {
        UiTreeSnapshot tree = GetTree();
        var matches = new List<UiElementRef>();
        VisitAll(tree, n =>
        {
            if (n.IsVisible && !n.IsOccludedByModal && string.Equals(n.TestId, key, StringComparison.Ordinal))
            {
                matches.Add(n.ToElementRef());
            }
        });
        return matches;
    }

    private IReadOnlyList<UiElementRef> FindAllByTextCore(string text, TextMatchMode mode)
    {
        UiTreeSnapshot tree = GetTree();
        var matches = new List<UiElementRef>();
        VisitAll(tree, n =>
        {
            if (!n.IsVisible || n.IsOccludedByModal)
            {
                return;
            }

            if ((n.Text is not null && MatchesText(n.Text, text, mode)) ||
                (n.IsTextInput && string.IsNullOrEmpty(n.Text) && n.Placeholder is not null && MatchesText(n.Placeholder, text, mode)))
            {
                matches.Add(n.ToElementRef());
            }
        });
        return matches;
    }

    private UiTreeNode? ResolveTargetNode(UiTarget target, UiTreeSnapshot tree)
    {
        UiTreeNode? best = null;
        UiTreeNode? exactMatch = null;
        int bestLayer = -1;
        bool wantsExactIdentityNode = target.Kind == UiTargetKind.Element &&
            target.ComponentId != 0 &&
            target.StableKey != 0 &&
            target.NodeIndex != ElementNode.NoneIndex;

        VisitAll(tree, n =>
        {
            if (!n.IsVisible || n.IsOccludedByModal)
            {
                return;
            }

            bool matched = target.Kind switch
            {
                UiTargetKind.Key => string.Equals(n.TestId, target.Query, StringComparison.Ordinal),
                UiTargetKind.Text => target.Query is not null && (
                    (n.Text is not null && MatchesText(n.Text, target.Query, target.TextMatchMode)) ||
                    (n.IsTextInput && string.IsNullOrEmpty(n.Text) && n.Placeholder is not null && MatchesText(n.Placeholder, target.Query, target.TextMatchMode))),
                UiTargetKind.AriaLabel => string.Equals(n.AriaLabel, target.Query, StringComparison.Ordinal),
                UiTargetKind.Role => n.Role == target.Role && (
                    target.Query is null ||
                    string.Equals(n.AriaLabel, target.Query, StringComparison.Ordinal) ||
                    string.Equals(n.Text, target.Query, StringComparison.Ordinal) ||
                    HasDirectOrDescendantTextMatch(n, target.Query, TextMatchMode.Exact)),
                UiTargetKind.Element => MatchesElementTarget(n, target),
                _ => false,
            };

            if (matched)
            {
                if (wantsExactIdentityNode && n.NodeIndex == target.NodeIndex)
                {
                    exactMatch = n;
                }

                if (best is null || n.OverlayLayer > bestLayer)
                {
                    best = n;
                    bestLayer = n.OverlayLayer;
                }
            }
        });

        return exactMatch ?? best;
    }

    private UiPoint ResolveInteractionPoint(UiTarget target, out UiTreeNode? resolvedNode)
    {
        if (target.Kind == UiTargetKind.Point)
        {
            resolvedNode = null;
            return target.Point;
        }

        UiTreeSnapshot tree = GetTree();
        resolvedNode = ResolveTargetNode(target, tree);
        if (resolvedNode is null)
        {
            // Check whether the node exists in the tree but is hidden/clipped or occluded by a modal focus trap.
            string reason = DiagnoseMissingTarget(target, tree);
            throw new RaviaAssertionException($"Target {target.Describe()} could not be interacted with: {reason}");
        }

        UiRect clip = resolvedNode.ClippedBounds;
        if (clip.IsEmpty)
        {
            throw new RaviaAssertionException(
                $"Target {target.Describe()} (node#{resolvedNode.NodeIndex}) has an empty clipped viewport rect and cannot be tapped.");
        }

        float x = Math.Clamp(clip.CenterX, 0f, MathF.Max(0f, tree.LogicalWidth - 0.5f));
        float y = Math.Clamp(clip.CenterY, 0f, MathF.Max(0f, tree.LogicalHeight - 0.5f));
        return new UiPoint(x, y);
    }

    private static string DiagnoseMissingTarget(UiTarget target, UiTreeSnapshot tree)
    {
        bool foundOccluded = false;
        bool foundClippedOut = false;

        VisitAll(tree, n =>
        {
            bool keyOrTextMatch = target.Kind switch
            {
                UiTargetKind.Key => string.Equals(n.TestId, target.Query, StringComparison.Ordinal),
                UiTargetKind.Text => target.Query is not null && n.Text is not null && MatchesText(n.Text, target.Query, target.TextMatchMode),
                UiTargetKind.AriaLabel => string.Equals(n.AriaLabel, target.Query, StringComparison.Ordinal),
                UiTargetKind.Role => n.Role == target.Role,
                UiTargetKind.Element => MatchesElementTarget(n, target),
                _ => false,
            };

            if (!keyOrTextMatch)
            {
                return;
            }

            if (n.IsOccludedByModal)
            {
                foundOccluded = true;
            }
            else if (!n.IsVisible || n.ClippedBounds.IsEmpty)
            {
                foundClippedOut = true;
            }
        });

        if (foundOccluded)
        {
            return "element is occluded behind an active modal OverlayFocusTrap.";
        }

        if (foundClippedOut)
        {
            return "element is currently clipped or invisible outside the viewport (use ScrollUntilVisibleAsync if inside a ScrollView).";
        }

        return "no matching element was found in the active visual tree.";
    }

    private static bool MatchesElementTarget(UiTreeNode node, UiTarget target)
    {
        if (target.ComponentId != 0 && target.StableKey != 0)
        {
            return node.ComponentId == target.ComponentId && node.StableKey == target.StableKey;
        }

        return target.NodeIndex != ElementNode.NoneIndex && node.NodeIndex == target.NodeIndex;
    }

    private static UiElementRef? SelectTopmost(IReadOnlyList<UiElementRef> matches)
    {
        if (matches.Count == 0)
        {
            return null;
        }

        UiElementRef best = matches[0];
        for (int i = 1; i < matches.Count; i++)
        {
            if (matches[i].OverlayLayer > best.OverlayLayer)
            {
                best = matches[i];
            }
        }

        return best;
    }

    private static bool MatchesText(string candidate, string query, TextMatchMode mode) => mode switch
    {
        TextMatchMode.Exact => string.Equals(candidate, query, StringComparison.Ordinal),
        TextMatchMode.Contains => candidate.Contains(query, StringComparison.Ordinal),
        TextMatchMode.IgnoreCase => string.Equals(candidate, query, StringComparison.OrdinalIgnoreCase),
        TextMatchMode.ContainsIgnoreCase => candidate.Contains(query, StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    private static bool HasDirectOrDescendantTextMatch(UiTreeNode node, string query, TextMatchMode mode)
    {
        for (int i = 0; i < node.Children.Count; i++)
        {
            UiTreeNode child = node.Children[i];
            if (child.Text is not null && MatchesText(child.Text, query, mode))
            {
                return true;
            }

            if (HasDirectOrDescendantTextMatch(child, query, mode))
            {
                return true;
            }
        }

        return false;
    }

    internal static void VisitAll(UiTreeSnapshot tree, Action<UiTreeNode> visitor)
    {
        for (int i = 0; i < tree.Roots.Count; i++)
        {
            VisitNode(tree.Roots[i], visitor);
        }
    }

    private static void VisitNode(UiTreeNode node, Action<UiTreeNode> visitor)
    {
        visitor(node);
        for (int i = 0; i < node.Children.Count; i++)
        {
            VisitNode(node.Children[i], visitor);
        }
    }
}
