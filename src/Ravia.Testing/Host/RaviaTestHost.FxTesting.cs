using Ravia.Host;

namespace Ravia.Testing;

public partial class RaviaTestHost
{
    internal TestFrameRenderer Renderer => _renderer;

    /// <summary>
    /// Updates the active <see cref="RenderCapabilities"/> mask on the test host's <see cref="FrameArena"/>
    /// and steps a full frame synchronously when changed (<c>0 B</c> steady-state GC, zero closure allocation).
    /// </summary>
    /// <remarks>
    /// Stepping a full render also synchronizes <see cref="GpuViewportManager"/> capabilities on active
    /// <c>&lt;GpuViewport&gt;</c> nodes. <see cref="NotSupportedException"/> is rethrown directly even when
    /// <see cref="RaviaTestHostOptions.CaptureExceptions"/> is enabled.
    /// </remarks>
    public FrameStepResult SetRenderCapabilities(RenderCapabilities capabilities)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_syncContext);
        try
        {
            _ = _controller.SetRenderCapabilities(capabilities);
            _ = DrainUiQueue();
            return StepControllerWithMetrics();
        }
        catch (Exception ex) when (_options.CaptureExceptions && ex is not RaviaAssertionException && ex is not NotSupportedException)
        {
            RecordRuntimeError(ex, "HostDispatch");
            return default;
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>
    /// Captures a deterministic multi-frame horizontal strip image across <paramref name="frameTimesSeconds"/>
    /// at the specified <paramref name="seed"/>, restoring descriptor overrides and refreshing cached GPU
    /// batches in <c>finally</c> so subsequent <see cref="SetTheme"/> / <c>TryRedrawCached</c> calls never
    /// replay stale test-strip state.
    /// </summary>
    public Task<FxFrameStrip> CaptureFrameStripAsync(
        float[] frameTimesSeconds,
        float seed = 0f,
        FxFrameStripOptions? options = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(frameTimesSeconds);
        return CaptureFrameStripCoreAsync(frameTimesSeconds, seed, options, ct);
    }

    /// <summary>
    /// Captures a deterministic multi-frame horizontal strip PNG across <paramref name="frameTimesSeconds"/>
    /// at the specified <paramref name="seed"/>.
    /// </summary>
    public async Task<byte[]> CaptureFrameStripPngAsync(
        float[] frameTimesSeconds,
        float seed = 0f,
        FxFrameStripOptions? options = null,
        CancellationToken ct = default)
    {
        FxFrameStrip strip = await CaptureFrameStripAsync(frameTimesSeconds, seed, options, ct).ConfigureAwait(false);
        return strip.ToPngBytes();
    }

    /// <summary>
    /// Captures a deterministic multi-frame FX strip and compares it against <paramref name="goldenPath"/>
    /// using <see cref="ImageDiffer.AssertMatchesGolden"/>.
    /// </summary>
    public async Task<ImageDiffReport> AssertMatchesGoldenFrameStripAsync(
        string goldenPath,
        float[] frameTimesSeconds,
        float seed = 0f,
        FxFrameStripOptions? stripOptions = null,
        GoldenDiffOptions? diffOptions = null,
        CancellationToken ct = default)
    {
        FxFrameStrip strip = await CaptureFrameStripAsync(frameTimesSeconds, seed, stripOptions, ct).ConfigureAwait(false);
        UiTreeSnapshot tree = GetTree();
        return ImageDiffer.AssertMatchesGolden(goldenPath, strip.StripImage, tree, diffOptions);
    }

    /// <summary>
    /// Enables <see cref="AccessibilityPreferences.PrefersReducedMotion"/>, verifies active animation leases
    /// drop to <c>0</c>, captures frames at <paramref name="t0"/> and <paramref name="t1"/> with
    /// <paramref name="seed"/>, asserts pixel equality (<c>MaxChannelDelta = 0</c> by default), and restores
    /// prior preferences and clean GPU batch state in <c>finally</c>.
    /// </summary>
    public Task<ImageDiffReport> AssertReducedMotionStaticPhaseAsync(
        float t0 = 0f,
        float t1 = 1f,
        float seed = 0f,
        ImageDiffOptions? diffOptions = null,
        CancellationToken ct = default) =>
        AssertStaticPhaseUnderPreferenceAsync(
            enableReducedMotion: true,
            enableLowPowerMode: false,
            t0: t0,
            t1: t1,
            seed: seed,
            diffOptions: diffOptions,
            label: "ReducedMotion",
            ct: ct);

    /// <summary>
    /// Enables <see cref="AccessibilityPreferences.LowPowerMode"/>, verifies active animation leases drop to
    /// <c>0</c>, captures frames at <paramref name="t0"/> and <paramref name="t1"/> with
    /// <paramref name="seed"/>, asserts pixel equality (<c>MaxChannelDelta = 0</c> by default), and restores
    /// prior preferences and clean GPU batch state in <c>finally</c>.
    /// </summary>
    public Task<ImageDiffReport> AssertLowPowerStaticPhaseAsync(
        float t0 = 0f,
        float t1 = 1f,
        float seed = 0f,
        ImageDiffOptions? diffOptions = null,
        CancellationToken ct = default) =>
        AssertStaticPhaseUnderPreferenceAsync(
            enableReducedMotion: false,
            enableLowPowerMode: true,
            t0: t0,
            t1: t1,
            seed: seed,
            diffOptions: diffOptions,
            label: "LowPowerMode",
            ct: ct);

    /// <summary>
    /// Verifies that enabling <see cref="AccessibilityPreferences.PrefersReducedTransparency"/> sets
    /// <see cref="FramePacketFlags.ReducedTransparency"/>, degrades <c>&lt;SystemMaterial&gt;</c> underlays
    /// to opaque containers, renders non-vacuous opaque fallback pixels with clean <see cref="VisualLinter"/>
    /// contrast, and schedules <c>0</c> idle frames, restoring prior preferences in <c>finally</c>.
    /// </summary>
    public async Task<ReducedTransparencyReport> AssertReducedTransparencyFallbackAsync(
        VisualLintOptions? lintOptions = null,
        int idleChecks = 5,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(idleChecks);

        AccessibilityPreferences originalPrefs = _controller.AccessibilityPreferences;
        bool succeeded = false;
        try
        {
            AccessibilityPreferences livePrefs = new(
                prefersReducedMotion: originalPrefs.PrefersReducedMotion,
                prefersReducedTransparency: false,
                prefersHighContrast: false,
                invertColors: false,
                systemColorScheme: originalPrefs.SystemColorScheme,
                osTextScale: originalPrefs.OsTextScale,
                lowPowerMode: originalPrefs.LowPowerMode);
            _ = SetAccessibilityPreferences(in livePrefs);
            _ = PumpAndSettle(new SettleOptions { ThrowOnTimeout = false }, ct);
            RgbaImage liveShot = await CaptureScreenshotAsync(ct).ConfigureAwait(false);
            int initialUnderlays = CountNativeHostUnderlays(_arena);

            AccessibilityPreferences degradedPrefs = new(
                prefersReducedMotion: originalPrefs.PrefersReducedMotion,
                prefersReducedTransparency: true,
                prefersHighContrast: originalPrefs.PrefersHighContrast,
                invertColors: originalPrefs.InvertColors,
                systemColorScheme: originalPrefs.SystemColorScheme,
                osTextScale: originalPrefs.OsTextScale,
                lowPowerMode: originalPrefs.LowPowerMode);
            _ = SetAccessibilityPreferences(in degradedPrefs);
            _ = PumpAndSettle(new SettleOptions { ThrowOnTimeout = false }, ct);
            RgbaImage fallbackShot = await CaptureScreenshotAsync(ct).ConfigureAwait(false);

            FramePacket packet = _arena.BuildPacket();
            if ((packet.FrameFlags & FramePacketFlags.ReducedTransparency) == 0)
            {
                throw new RaviaAssertionException(
                    "Expected FramePacketFlags.ReducedTransparency to be active when PrefersReducedTransparency is true.");
            }

            int fallbackUnderlays = CountNativeHostUnderlays(_arena);
            if (fallbackUnderlays != 0)
            {
                throw new RaviaAssertionException(
                    $"Expected 0 NativeHost underlays under ReducedTransparency, but found {fallbackUnderlays}.");
            }

            UiTreeSnapshot tree = GetTree();
            bool opaqueOk = VerifyOpaqueFallbackPixels(_arena, tree, fallbackShot, out int degradedNodes, out string opaqueReason);
            if (!opaqueOk)
            {
                throw new RaviaAssertionException($"ReducedTransparency opaque fallback pixel check failed: {opaqueReason}");
            }

            VisualLintReport lint = RunVisualLint(lintOptions);
            if (lint.HasViolations)
            {
                throw new RaviaAssertionException(
                    $"ReducedTransparency fallback failed VisualLinter legibility check:\n{lint.FormatSummary()}",
                    lintViolations: lint.Violations);
            }

            int idleSubmitted = MeasureIdleSubmissions(idleChecks);
            if (idleSubmitted != 0)
            {
                throw new RaviaAssertionException(
                    $"Expected 0 idle GPU submissions under ReducedTransparency, but observed {idleSubmitted}.");
            }

            succeeded = true;
            return new ReducedTransparencyReport(
                initialUnderlays,
                fallbackUnderlays,
                degradedNodes,
                opaqueOk,
                lint.Violations.Count,
                idleSubmitted,
                liveShot,
                fallbackShot);
        }
        finally
        {
            RestorePreferencesAndRefreshCleanFrame(in originalPrefs, suppressRenderErrors: !succeeded);
        }
    }

    /// <summary>
    /// Advances virtual time in fixed steps up to <paramref name="maxDecaySeconds"/> until all decaying/cooling
    /// FX animations settle, then verifies <c>0</c> idle GPU submissions across <paramref name="idleChecks"/>.
    /// </summary>
    public Task<FxDecayReport> AssertZeroIdleTicksAfterDecayAsync(
        float maxDecaySeconds = 5f,
        float? stepSeconds = null,
        int idleChecks = 5,
        bool requireInitiallyActive = false,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!float.IsFinite(maxDecaySeconds) || maxDecaySeconds <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDecaySeconds), "maxDecaySeconds must be finite and positive.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(idleChecks);

        float dt = stepSeconds.HasValue && float.IsFinite(stepSeconds.Value) && stepSeconds.Value > 0f
            ? stepSeconds.Value
            : _options.VirtualFrameStepSeconds;

        bool wasInitiallyActive = _controller.HasActiveAnimations || _controller.IsDirty;
        if (requireInitiallyActive && !wasInitiallyActive)
        {
            throw new RaviaAssertionException(
                "Expected the scene to have an active animation or dirty decay tick before AssertZeroIdleTicksAfterDecayAsync, but it was already idle.");
        }

        int steps = 0;
        float elapsed = 0f;
        while ((_controller.HasActiveAnimations || _controller.IsDirty) && elapsed < maxDecaySeconds)
        {
            ct.ThrowIfCancellationRequested();
            float slice = MathF.Min(dt, maxDecaySeconds - elapsed);
            if (slice <= 1e-5f)
            {
                break;
            }

            int ticked = AdvanceTime(slice, slice);
            if (ticked == 0)
            {
                break;
            }

            elapsed += slice;
            steps++;
        }

        if (_controller.HasActiveAnimations || _controller.IsDirty)
        {
            throw new RaviaAssertionException(
                $"FX animation did not settle within {maxDecaySeconds:F2}s ({steps} steps): " +
                $"HasActiveAnimations={_controller.HasActiveAnimations}, IsDirty={_controller.IsDirty}.");
        }

        int idleSubmitted = MeasureIdleSubmissions(idleChecks);
        if (idleSubmitted != 0)
        {
            throw new RaviaAssertionException(
                $"Expected 0 idle renders after FX decay settled, but {idleSubmitted} frame(s) rendered.");
        }

        return Task.FromResult(new FxDecayReport(wasInitiallyActive, steps, elapsed, idleSubmitted));
    }

    /// <summary>
    /// Verifies the <c>M13</c>/<c>M14</c> capability-disabled compatibility contract: disables
    /// <paramref name="disabledCapabilities"/>, asserts <see cref="FramePacket.CapabilityMask"/> and
    /// <see cref="FramePacketFlags.CapabilityMaskValid"/>, verifies <c>&lt;SystemMaterial&gt;</c> degrades cleanly,
    /// asserts <see cref="VisualLinter"/> legibility and non-vacuous opaque fallback pixels, verifies an optional
    /// <paramref name="interactiveControlTarget"/> remains hit-testable, and enforces <c>0</c> idle GPU submissions.
    /// Restores prior <see cref="RenderCapabilities"/> and clean GPU batch state in <c>finally</c>.
    /// </summary>
    public async Task<CapabilityFallbackReport> AssertCapabilityDisabledFallbackAsync(
        RenderCapabilities disabledCapabilities,
        UiTarget? interactiveControlTarget = null,
        VisualLintOptions? lintOptions = null,
        int idleChecks = 5,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(idleChecks);

        RenderCapabilities originalCaps = _arena.ActiveCapabilities;
        int initialUnderlays = CountNativeHostUnderlays(_arena);
        RenderCapabilities remainingCaps = originalCaps & ~disabledCapabilities;

        bool succeeded = false;
        try
        {
            _ = SetRenderCapabilities(remainingCaps);
            _ = PumpAndSettle(new SettleOptions { ThrowOnTimeout = false }, ct);
            RgbaImage fallbackShot = await CaptureScreenshotAsync(ct).ConfigureAwait(false);

            FramePacket packet = _arena.BuildPacket();
            if ((packet.FrameFlags & FramePacketFlags.CapabilityMaskValid) == 0)
            {
                throw new RaviaAssertionException(
                    "Expected FramePacketFlags.CapabilityMaskValid to be set on emitted FramePacket.");
            }

            if ((packet.CapabilityMask & disabledCapabilities) != 0)
            {
                throw new RaviaAssertionException(
                    $"Expected disabled capabilities ({disabledCapabilities}) to be cleared in FramePacket.CapabilityMask ({packet.CapabilityMask}).");
            }

            int fallbackUnderlays = CountNativeHostUnderlays(_arena);
            if ((disabledCapabilities & RenderCapabilities.SystemMaterial) != 0 && fallbackUnderlays != 0)
            {
                throw new RaviaAssertionException(
                    $"Expected 0 NativeHost underlays when RenderCapabilities.SystemMaterial is disabled, but found {fallbackUnderlays}.");
            }

            if (_controller.HasActiveAnimations)
            {
                throw new RaviaAssertionException(
                    "Expected 0 active animations for static/disabled-capability fallback scene, but Controller.HasActiveAnimations is true.");
            }

            UiTreeSnapshot tree = GetTree();
            bool opaqueOk = VerifyOpaqueFallbackPixels(_arena, tree, fallbackShot, out int degradedNodes, out string opaqueReason);
            if (!opaqueOk)
            {
                throw new RaviaAssertionException($"Capability-disabled opaque fallback pixel check failed: {opaqueReason}");
            }

            VisualLintReport lint = RunVisualLint(lintOptions);
            if (lint.HasViolations)
            {
                throw new RaviaAssertionException(
                    $"Capability-disabled fallback failed VisualLinter legibility check:\n{lint.FormatSummary()}",
                    lintViolations: lint.Violations);
            }

            bool hitTestable = true;
            if (interactiveControlTarget is UiTarget target)
            {
                UiPoint pt = ResolveInteractionPoint(target, out UiTreeNode? resolvedNode);
                InteractionFlags probeFlags = InteractionFlags.Clickable;
                if (resolvedNode is not null && resolvedNode.NodeIndex < _arena.NodeCount)
                {
                    InteractionFlags nodeFlags = _arena.ActiveNodes[(int)resolvedNode.NodeIndex].InteractionFlags;
                    if ((nodeFlags & InteractionFlags.Clickable) != 0)
                    {
                        probeFlags = InteractionFlags.Clickable;
                    }
                    else if ((nodeFlags & InteractionFlags.Focusable) != 0)
                    {
                        probeFlags = InteractionFlags.Focusable;
                    }
                    else
                    {
                        probeFlags = InteractionFlags.None;
                    }
                }

                HitTestMatch hit = HitTester.HitTest(_arena, pt.X, pt.Y, probeFlags);
                if (!hit.Found || hit.NodeIndex >= _arena.NodeCount)
                {
                    throw new RaviaAssertionException(
                        $"Interactive control target ({target.Describe()}) was not hit-testable at ({pt.X:F1}, {pt.Y:F1}) under disabled capabilities.");
                }

                if (resolvedNode is not null &&
                    !IsHitTargetMatch(_arena.ActiveNodes, hit.NodeIndex, resolvedNode.NodeIndex))
                {
                    throw new RaviaAssertionException(
                        $"Interactive control target ({target.Describe()}, node #{resolvedNode.NodeIndex}) was occluded at ({pt.X:F1}, {pt.Y:F1}) by node #{hit.NodeIndex} under disabled capabilities.");
                }

                hitTestable = true;
            }

            int idleSubmitted = MeasureIdleSubmissions(idleChecks);
            if (idleSubmitted != 0)
            {
                throw new RaviaAssertionException(
                    $"Expected 0 idle GPU submissions under disabled capabilities ({disabledCapabilities}), but observed {idleSubmitted}.");
            }

            succeeded = true;
            return new CapabilityFallbackReport(
                disabledCapabilities,
                remainingCaps,
                initialUnderlays,
                fallbackUnderlays,
                degradedNodes,
                opaqueOk,
                hitTestable,
                lint.Violations.Count,
                idleSubmitted,
                fallbackShot);
        }
        finally
        {
            RestoreCapabilitiesAndRefreshCleanFrame(originalCaps, suppressRenderErrors: !succeeded);
        }
    }

    private async Task<FxFrameStrip> CaptureFrameStripCoreAsync(
        float[] frameTimesSeconds,
        float seed,
        FxFrameStripOptions? options,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (frameTimesSeconds.Length == 0)
        {
            throw new ArgumentException("At least one frame timestamp is required.", nameof(frameTimesSeconds));
        }

        if (!float.IsFinite(seed))
        {
            throw new ArgumentOutOfRangeException(nameof(seed), "Seed must be finite.");
        }

        FxFrameStripOptions opts = options ?? FxFrameStripOptions.Default;
        ArgumentOutOfRangeException.ThrowIfNegative(opts.TileGapPx);

        float[] timesCopy = new float[frameTimesSeconds.Length];
        for (int i = 0; i < frameTimesSeconds.Length; i++)
        {
            float t = frameTimesSeconds[i];
            if (!float.IsFinite(t))
            {
                throw new ArgumentOutOfRangeException(nameof(frameTimesSeconds), $"Frame timestamp at index {i} must be finite.");
            }

            if (opts.ClockMode == FxClockMode.VirtualClock)
            {
                if (t < 0f)
                {
                    throw new ArgumentOutOfRangeException(nameof(frameTimesSeconds), $"VirtualClock timestamp at index {i} ({t}) must be non-negative.");
                }

                if (i > 0 && t < frameTimesSeconds[i - 1])
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(frameTimesSeconds),
                        $"VirtualClock timestamps must be monotonically non-decreasing (index {i}: {t} < {frameTimesSeconds[i - 1]}).");
                }
            }

            timesCopy[i] = t;
        }

        var tiles = new RgbaImage[timesCopy.Length];
        bool succeeded = false;
        try
        {
            float prevTime = 0f;
            for (int i = 0; i < timesCopy.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                float sampleTime = timesCopy[i];

                if (opts.ClockMode == FxClockMode.VirtualClock)
                {
                    float delta = sampleTime - prevTime;
                    if (delta > 1e-5f)
                    {
                        _ = AdvanceTime(delta, opts.VirtualStepSeconds);
                    }

                    prevTime = sampleTime;
                }

                var fxState = new TestFxOverrideState(
                    sampleTime,
                    seed,
                    opts.OverrideDescriptorTime,
                    opts.OverrideDescriptorSeed);
                _renderer.SetFxOverride(in fxState);
                try
                {
                    tiles[i] = await CaptureForcedDirtyScreenshotAsync(ct).ConfigureAwait(false);
                }
                finally
                {
                    _renderer.ClearFxOverride();
                }
            }

            succeeded = true;
        }
        finally
        {
            _renderer.ClearFxOverride();
            RefreshCleanGpuFrame(suppressRenderErrors: !succeeded);
        }

        RgbaImage strip = FrameStripComposer.ComposeHorizontal(tiles, opts.TileGapPx, opts.GapRgba8);
        return new FxFrameStrip(strip, tiles, timesCopy, seed, opts.ClockMode);
    }

    private async Task<ImageDiffReport> AssertStaticPhaseUnderPreferenceAsync(
        bool enableReducedMotion,
        bool enableLowPowerMode,
        float t0,
        float t1,
        float seed,
        ImageDiffOptions? diffOptions,
        string label,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!float.IsFinite(t0) || !float.IsFinite(t1) || !float.IsFinite(seed))
        {
            throw new ArgumentOutOfRangeException(nameof(t0), "Timestamps and seed must be finite.");
        }

        AccessibilityPreferences originalPrefs = _controller.AccessibilityPreferences;
        ImageDiffOptions effectiveDiff = diffOptions ?? new ImageDiffOptions
        {
            MaxChannelDelta = 0,
            MaxDiffPixelRatio = 0.0,
        };

        bool succeeded = false;
        try
        {
            AccessibilityPreferences nextPrefs = new(
                prefersReducedMotion: enableReducedMotion || originalPrefs.PrefersReducedMotion,
                prefersReducedTransparency: originalPrefs.PrefersReducedTransparency,
                prefersHighContrast: originalPrefs.PrefersHighContrast,
                invertColors: originalPrefs.InvertColors,
                systemColorScheme: originalPrefs.SystemColorScheme,
                osTextScale: originalPrefs.OsTextScale,
                lowPowerMode: enableLowPowerMode || originalPrefs.LowPowerMode);
            _ = SetAccessibilityPreferences(in nextPrefs);
            _ = PumpAndSettle(new SettleOptions { ThrowOnTimeout = false }, ct);

            if (_controller.HasActiveAnimations)
            {
                throw new RaviaAssertionException(
                    $"Expected 0 active animations under {label}, but Controller.HasActiveAnimations remained true.");
            }

            var s0 = new TestFxOverrideState(t0, seed, overrideTime: true, overrideSeed: true);
            _renderer.SetFxOverride(in s0);
            RgbaImage img0 = await CaptureForcedDirtyScreenshotAsync(ct).ConfigureAwait(false);

            var s1 = new TestFxOverrideState(t1, seed, overrideTime: true, overrideSeed: true);
            _renderer.SetFxOverride(in s1);
            RgbaImage img1 = await CaptureForcedDirtyScreenshotAsync(ct).ConfigureAwait(false);

            ImageDiffReport diff = ImageDiffer.Compare(img0, img1, effectiveDiff);
            if (!diff.Passed)
            {
                throw new RaviaAssertionException(
                    $"{label} static-phase check failed between t0={t0:F3}s and t1={t1:F3}s (seed={seed:F3}): " +
                    $"diffPixels={diff.DiffPixelCount}/{diff.EvaluatedPixelCount}, maxChannelDelta={diff.MaxChannelDelta}.");
            }

            succeeded = true;
            return diff;
        }
        finally
        {
            _renderer.ClearFxOverride();
            RestorePreferencesAndRefreshCleanFrame(in originalPrefs, suppressRenderErrors: !succeeded);
        }
    }

    private Task<RgbaImage> CaptureForcedDirtyScreenshotAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        RgbaImage? image = RunWithUiContext(() =>
        {
            _ = DrainUiQueue();
            _renderer.EnsureGpuRenderer(out _);
            _controller.MarkDirty();
            _ = StepControllerWithMetrics();
            return _renderer.CopyReadbackImage();
        });
        if (image is null)
        {
            throw new RaviaAssertionException(
                "Forced headless GPU screenshot capture failed due to a runtime error (inspect GetRuntimeErrorsAsync for details).");
        }

        return Task.FromResult(image);
    }

    private void RefreshCleanGpuFrame(bool suppressRenderErrors = false)
    {
        if (_disposed)
        {
            return;
        }

        _renderer.InvalidateReadback();
        try
        {
            if (_renderer.IsGpuActive)
            {
                _ = StepFrame();
            }
            else
            {
                _controller.MarkDirty();
                _ = Pump();
            }
        }
        catch when (suppressRenderErrors)
        {
            // Keep the primary exception visible when unwinding from a failing render.
        }
    }

    private void RestorePreferencesAndRefreshCleanFrame(in AccessibilityPreferences originalPrefs, bool suppressRenderErrors)
    {
        if (_disposed)
        {
            return;
        }

        _renderer.InvalidateReadback();
        try
        {
            _ = SetAccessibilityPreferences(in originalPrefs);
            RefreshCleanGpuFrame(suppressRenderErrors);
        }
        catch when (suppressRenderErrors)
        {
            _arena.SetAccessibilityPreferences(in originalPrefs);
        }
    }

    private void RestoreCapabilitiesAndRefreshCleanFrame(RenderCapabilities originalCaps, bool suppressRenderErrors)
    {
        if (_disposed)
        {
            return;
        }

        _renderer.InvalidateReadback();
        try
        {
            _ = SetRenderCapabilities(originalCaps);
            RefreshCleanGpuFrame(suppressRenderErrors);
        }
        catch when (suppressRenderErrors)
        {
            _arena.SetRenderCapabilities(originalCaps);
        }
    }

    private static bool IsHitTargetMatch(ReadOnlySpan<ElementNode> nodes, uint hitNodeIndex, uint targetNodeIndex)
    {
        if (hitNodeIndex == targetNodeIndex)
        {
            return true;
        }

        return IsDescendantOf(nodes, rootIndex: targetNodeIndex, candidateIndex: hitNodeIndex) ||
               IsDescendantOf(nodes, rootIndex: hitNodeIndex, candidateIndex: targetNodeIndex);
    }

    private static bool IsDescendantOf(ReadOnlySpan<ElementNode> nodes, uint rootIndex, uint candidateIndex)
    {
        uint maxNodes = (uint)nodes.Length;
        if (rootIndex >= maxNodes || candidateIndex >= maxNodes)
        {
            return false;
        }

        Span<uint> stack = stackalloc uint[128];
        int sp = 0;
        uint cur = nodes[(int)rootIndex].FirstChildIndex;
        uint visited = 0;
        while (cur != ElementNode.NoneIndex && cur < maxNodes && visited < maxNodes)
        {
            visited++;
            if (cur == candidateIndex)
            {
                return true;
            }

            ref readonly ElementNode node = ref nodes[(int)cur];
            uint nextSibling = node.NextSiblingIndex;
            if (node.FirstChildIndex != ElementNode.NoneIndex && node.FirstChildIndex < maxNodes)
            {
                if (nextSibling != ElementNode.NoneIndex && nextSibling < maxNodes && sp < stack.Length)
                {
                    stack[sp++] = nextSibling;
                }

                cur = node.FirstChildIndex;
                continue;
            }

            if (nextSibling != ElementNode.NoneIndex && nextSibling < maxNodes)
            {
                cur = nextSibling;
            }
            else if (sp > 0)
            {
                cur = stack[--sp];
            }
            else
            {
                break;
            }
        }

        return false;
    }

    private int MeasureIdleSubmissions(int idleChecks)
    {
        int before = _controller.TotalPresentedFrames;
        for (int i = 0; i < idleChecks; i++)
        {
            FrameStepResult step = _controller.StepIfDirty();
            if (step.Kind != FrameStepKind.Idle)
            {
                return Math.Max(1, _controller.TotalPresentedFrames - before);
            }
        }

        return _controller.TotalPresentedFrames - before;
    }

    private static int CountNativeHostUnderlays(FrameArena arena)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        int count = 0;
        for (int i = 0; i < nodes.Length; i++)
        {
            ref readonly ElementNode n = ref nodes[i];
            if (n.Kind == ElementKind.NativeHost && !n.Style.IsDisplayNone)
            {
                count++;
            }
        }

        return count;
    }

    private static bool VerifyOpaqueFallbackPixels(
        FrameArena arena,
        UiTreeSnapshot tree,
        RgbaImage image,
        out int degradedNodeCount,
        out string reason)
    {
        degradedNodeCount = 0;
        byte[] pixels = image.Pixels;
        for (int i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] < 255)
            {
                int pxIdx = i / 4;
                int x = pxIdx % image.Width;
                int y = pxIdx / image.Width;
                reason = $"Found non-opaque pixel (A={pixels[i]}) at ({x}, {y}) indicating an unbacked transparent hole.";
                return false;
            }
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        float dpi = arena.DpiScale;
        RenderCapabilities caps = arena.ActiveCapabilities;
        bool reducedTransparency = arena.AccessibilityPreferences.ShouldDegradeGlass;
        ref readonly ThemePalette palette = ref arena.ActivePalette;
        ThemeColorRgba appBg = palette.Resolve(ColorToken.FromTheme(ThemeColorId.AppBackground));
        byte ar = (byte)Math.Clamp((int)MathF.Round(appBg.R * 255f), 0, 255);
        byte ag = (byte)Math.Clamp((int)MathF.Round(appBg.G * 255f), 0, 255);
        byte ab = (byte)Math.Clamp((int)MathF.Round(appBg.B * 255f), 0, 255);

        var stack = new Stack<UiTreeNode>(Math.Max(4, tree.TotalNodeCount));
        for (int r = tree.Roots.Count - 1; r >= 0; r--)
        {
            stack.Push(tree.Roots[r]);
        }

        while (stack.Count > 0)
        {
            UiTreeNode projected = stack.Pop();
            for (int c = projected.Children.Count - 1; c >= 0; c--)
            {
                stack.Push(projected.Children[c]);
            }

            if (!projected.IsVisible || projected.ClippedBounds.Width <= 2f || projected.ClippedBounds.Height <= 2f)
            {
                continue;
            }

            uint i = projected.NodeIndex;
            if (i >= (uint)nodes.Length)
            {
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)i];
            if (!IsDegradedFxOrBackdropNode(arena, i, caps, reducedTransparency))
            {
                continue;
            }

            degradedNodeCount++;

            ColorToken resolvedFallback = UiTreeProjector.ResolveProjectedBackgroundToken(arena, i, in node);
            if (!resolvedFallback.IsVisible)
            {
                continue;
            }

            ThemeColorRgba expected = palette.Resolve(resolvedFallback);
            if (expected.A < 0.85f)
            {
                continue;
            }

            byte er = (byte)Math.Clamp((int)MathF.Round(expected.R * 255f), 0, 255);
            byte eg = (byte)Math.Clamp((int)MathF.Round(expected.G * 255f), 0, 255);
            byte eb = (byte)Math.Clamp((int)MathF.Round(expected.B * 255f), 0, 255);
            int diffFromAppBg = Math.Abs(er - ar) + Math.Abs(eg - ag) + Math.Abs(eb - ab);
            if (diffFromAppBg < 24)
            {
                continue;
            }

            // Sample 5 interior points (center + 4 inset corners) inside ClippedBounds so containers with
            // children (whose center may be occupied by child content) still verify non-vanishing fallback paint.
            UiRect rect = projected.ClippedBounds;
            float insetX = MathF.Min(4f, rect.Width * 0.2f);
            float insetY = MathF.Min(4f, rect.Height * 0.2f);
            bool foundPaintedPixel =
                MatchesNonAppBackground(image, rect.X + (rect.Width * 0.5f), rect.Y + (rect.Height * 0.5f), dpi, ar, ag, ab) ||
                MatchesNonAppBackground(image, rect.X + insetX, rect.Y + insetY, dpi, ar, ag, ab) ||
                MatchesNonAppBackground(image, rect.Right - insetX, rect.Y + insetY, dpi, ar, ag, ab) ||
                MatchesNonAppBackground(image, rect.X + insetX, rect.Bottom - insetY, dpi, ar, ag, ab) ||
                MatchesNonAppBackground(image, rect.Right - insetX, rect.Bottom - insetY, dpi, ar, ag, ab);

            if (!foundPaintedPixel)
            {
                reason = $"Degraded FX/backdrop node #{i} ({rect.Width:F1}x{rect.Height:F1} at {rect.X:F1},{rect.Y:F1}) " +
                         $"matched AppBackground ({ar},{ag},{ab}) across all interior samples instead of rendering fallback ({er},{eg},{eb}).";
                return false;
            }
        }

        reason = string.Empty;
        return true;
    }

    private static bool IsDegradedFxOrBackdropNode(
        FrameArena arena,
        uint nodeIndex,
        RenderCapabilities caps,
        bool reducedTransparency)
    {
        bool hasEffect = arena.TryGetNodeEffect(nodeIndex, out NodeEffectExt fx);
        ReadOnlySpan<GpuFxDescriptor> fxs = arena.GetNodeFxDescriptors(nodeIndex);

        if (hasEffect && (fx.Flags & NodeEffectFlags.BackdropActive) != 0)
        {
            bool hasRequestedGlass = false;
            for (int f = 0; f < fxs.Length; f++)
            {
                ref readonly GpuFxDescriptor d = ref fxs[f];
                if (d.LayerMode == GpuFxLayerMode.Backdrop &&
                    d.Kind is GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass &&
                    float.IsFinite(d.Intensity) &&
                    d.Intensity > 1e-4f)
                {
                    hasRequestedGlass = true;
                    break;
                }
            }

            bool hasActiveSat = (fx.Flags & NodeEffectFlags.HasBackdropSaturation) != 0 &&
                float.IsFinite(fx.BackdropSaturation) &&
                MathF.Abs(fx.BackdropSaturation - 1f) > 1e-4f;
            bool requestedBlur = fx.BackdropBlurPx > 0f ||
                hasActiveSat ||
                (fx.Flags & NodeEffectFlags.BackdropFallbackSolid) != 0;

            if (requestedBlur || hasRequestedGlass)
            {
                bool hasBlurCap = (caps & RenderCapabilities.BackdropBlur) != 0;
                bool hasActiveGlass = hasRequestedGlass && (caps & RenderCapabilities.LiquidGlass) != 0;
                if (reducedTransparency ||
                    (fx.Flags & NodeEffectFlags.BackdropFallbackSolid) != 0 ||
                    (!hasBlurCap && !hasActiveGlass) ||
                    (hasRequestedGlass && !hasActiveGlass && fx.BackdropBlurPx <= 0f && !hasActiveSat))
                {
                    return true;
                }
            }
        }

        for (int f = 0; f < fxs.Length; f++)
        {
            ref readonly GpuFxDescriptor desc = ref fxs[f];
            if (desc.LayerMode == GpuFxLayerMode.Fill &&
                desc.Kind is not (GpuFxKind.None or GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass) &&
                float.IsFinite(desc.Intensity) &&
                desc.Intensity > 1e-4f &&
                (desc.Flags & GpuFxFlags.ThemeAwareFallback) != 0)
            {
                RenderCapabilities req = UiTreeProjector.GetRequiredCapabilityForFxKind(desc.Kind);
                if (req != RenderCapabilities.None && (caps & req) == 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool MatchesNonAppBackground(
        RgbaImage image,
        float logicalX,
        float logicalY,
        float dpi,
        byte ar,
        byte ag,
        byte ab)
    {
        int px = Math.Clamp((int)MathF.Round(logicalX * dpi), 0, image.Width - 1);
        int py = Math.Clamp((int)MathF.Round(logicalY * dpi), 0, image.Height - 1);
        (byte r, byte g, byte b, byte _) = image.ReadPixel(px, py);
        int diff = Math.Abs(r - ar) + Math.Abs(g - ag) + Math.Abs(b - ab);
        return diff >= 6;
    }
}
