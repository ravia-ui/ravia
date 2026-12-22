using System.Diagnostics;
using System.Text;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Testing;

namespace Ravia.Diagnostics;

public sealed partial class RaviaDiagnosticsAgent
{
    internal static float ValidateGestureDurationSeconds(double? durationSeconds, float defaultSeconds)
    {
        if (!durationSeconds.HasValue)
        {
            return defaultSeconds;
        }

        double raw = durationSeconds.Value;
        if (!double.IsFinite(raw) || raw <= 0.0 || raw > MaxGestureDurationSeconds)
        {
            throw new ArgumentOutOfRangeException(
                nameof(durationSeconds),
                raw,
                $"Gesture durationSeconds must be finite and within (0, {MaxGestureDurationSeconds}].");
        }

        return (float)raw;
    }

    internal static void ValidateDragSteps(int steps)
    {
        if (steps is < 1 or > MaxDragSteps)
        {
            throw new ArgumentOutOfRangeException(
                nameof(steps),
                steps,
                $"Drag steps must be between 1 and {MaxDragSteps}.");
        }
    }

    internal static void ValidateFinitePoint(UiPoint point, string paramName)
    {
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y))
        {
            throw new ArgumentOutOfRangeException(paramName, point, "Gesture coordinates must be finite.");
        }
    }

    private async Task ExecuteLongPressRpcAsync(UiTarget target, double? durationSeconds, CancellationToken ct)
    {
        float holdSec = ValidateGestureDurationSeconds(durationSeconds, defaultSeconds: 0.55f);
        bool mayHaveDispatchedDown = false;
        bool downDispatchedOnUi = false;
        bool releasedOnUi = false;
        UiPoint pt = default;
        InputModality modality = default;

        try
        {
            mayHaveDispatchedDown = true;
            (pt, modality) = await RunOnUiAsync(() =>
            {
                ct.ThrowIfCancellationRequested();
                UiPoint resolved = ResolveInteractionPointOnUi(target, out _);
                ValidateFinitePoint(resolved, nameof(target));
                InputModality mod = _currentModality;
                ExecuteGuardedUiDispatch(() =>
                {
                    _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, resolved.X, resolved.Y, modality: mod));
                    _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, resolved.X, resolved.Y, PointerButton.Primary, clickCount: 1, modality: mod));
                    downDispatchedOnUi = true;
                    StepIfManualClockOnUi();
                });
                return (resolved, mod);
            }, ct).ConfigureAwait(false);

            if (_dispatcher.IsLiveClockHost)
            {
                await Task.Delay(TimeSpan.FromSeconds(holdSec), ct).ConfigureAwait(false);
            }
            else
            {
                await RunOnUiAsync(() => ExecuteGuardedUiDispatch(() => AdvanceManualFramesOnUi(holdSec)), ct).ConfigureAwait(false);
            }

            await RunOnUiAsync(() => ExecuteGuardedUiDispatch(() =>
            {
                _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, pt.X, pt.Y, PointerButton.Primary, clickCount: 1, modality: modality));
                releasedOnUi = true;
                StepIfManualClockOnUi();
            }), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            if (mayHaveDispatchedDown && !releasedOnUi)
            {
                await TryRunOnUiNoThrowAsync(() =>
                {
                    if (downDispatchedOnUi && !releasedOnUi)
                    {
                        releasedOnUi = true;
                        ExecuteGuardedUiDispatch(() =>
                        {
                            _ = _controller.HandlePointerCancel();
                            StepIfManualClockOnUi();
                        });
                    }
                }).ConfigureAwait(false);
            }
        }
    }

    private async Task ExecuteDragRpcAsync(UiPoint from, UiPoint to, int steps, double? durationSeconds, CancellationToken ct)
    {
        ValidateFinitePoint(from, nameof(from));
        ValidateFinitePoint(to, nameof(to));
        ValidateDragSteps(steps);
        float totalSeconds = ValidateGestureDurationSeconds(durationSeconds, defaultSeconds: steps * (1f / 60f));
        float dt = totalSeconds / steps;

        bool mayHaveDispatchedDown = false;
        bool downDispatchedOnUi = false;
        bool releasedOnUi = false;

        if (_currentModality == InputModality.Touch)
        {
            int pointerId = _nextTouchPointerId++;
            long startStamp = Stopwatch.GetTimestamp();
            float lastX = from.X;
            float lastY = from.Y;

            try
            {
                mayHaveDispatchedDown = true;
                await RunOnUiAsync(() =>
                {
                    ct.ThrowIfCancellationRequested();
                    ExecuteGuardedUiDispatch(() =>
                    {
                        double t0 = _dispatcher.IsLiveClockHost ? 0.0 : _virtualClockSeconds;
                        _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, pointerId, from.X, from.Y, t0));
                        downDispatchedOnUi = true;
                        StepIfManualClockOnUi();
                    });
                }, ct).ConfigureAwait(false);

                for (int i = 1; i <= steps; i++)
                {
                    if (_dispatcher.IsLiveClockHost)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(Math.Max(0.004, dt)), ct).ConfigureAwait(false);
                    }

                    int stepIdx = i;
                    await RunOnUiAsync(() =>
                    {
                        ct.ThrowIfCancellationRequested();
                        ExecuteGuardedUiDispatch(() =>
                        {
                            float frac = stepIdx / (float)steps;
                            float x = from.X + ((to.X - from.X) * frac);
                            float y = from.Y + ((to.Y - from.Y) * frac);
                            lastX = x;
                            lastY = y;
                            double stamp = _dispatcher.IsLiveClockHost
                                ? Stopwatch.GetElapsedTime(startStamp).TotalSeconds
                                : (_virtualClockSeconds += dt);
                            _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, pointerId, x, y, stamp));
                            if (!_dispatcher.IsLiveClockHost)
                            {
                                _ = _controller.TickAnimations(dt);
                                StepIfManualClockOnUi();
                            }
                        });
                    }, ct).ConfigureAwait(false);
                }

                await RunOnUiAsync(() => ExecuteGuardedUiDispatch(() =>
                {
                    double endStamp = _dispatcher.IsLiveClockHost
                        ? Stopwatch.GetElapsedTime(startStamp).TotalSeconds + 0.004
                        : (_virtualClockSeconds += dt);
                    _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, pointerId, to.X, to.Y, endStamp));
                    releasedOnUi = true;
                    StepIfManualClockOnUi();
                }), CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                if (mayHaveDispatchedDown && !releasedOnUi)
                {
                    await TryRunOnUiNoThrowAsync(() =>
                    {
                        if (downDispatchedOnUi && !releasedOnUi)
                        {
                            releasedOnUi = true;
                            ExecuteGuardedUiDispatch(() =>
                            {
                                double cancelStamp = _dispatcher.IsLiveClockHost
                                    ? Stopwatch.GetElapsedTime(startStamp).TotalSeconds + 0.004
                                    : (_virtualClockSeconds += dt);
                                _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Cancel, pointerId, lastX, lastY, cancelStamp));
                                StepIfManualClockOnUi();
                            });
                        }
                    }).ConfigureAwait(false);
                }
            }

            return;
        }

        try
        {
            mayHaveDispatchedDown = true;
            await RunOnUiAsync(() =>
            {
                ct.ThrowIfCancellationRequested();
                ExecuteGuardedUiDispatch(() =>
                {
                    _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, from.X, from.Y, modality: InputModality.Pointer));
                    _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, from.X, from.Y, PointerButton.Primary, clickCount: 1, modality: InputModality.Pointer));
                    downDispatchedOnUi = true;
                    StepIfManualClockOnUi();
                });
            }, ct).ConfigureAwait(false);

            for (int i = 1; i <= steps; i++)
            {
                if (_dispatcher.IsLiveClockHost)
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Max(0.004, dt)), ct).ConfigureAwait(false);
                }

                int stepIdx = i;
                await RunOnUiAsync(() =>
                {
                    ct.ThrowIfCancellationRequested();
                    ExecuteGuardedUiDispatch(() =>
                    {
                        float frac = stepIdx / (float)steps;
                        float x = from.X + ((to.X - from.X) * frac);
                        float y = from.Y + ((to.Y - from.Y) * frac);
                        _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x, y, PointerButton.Primary, modality: InputModality.Pointer));
                        if (!_dispatcher.IsLiveClockHost)
                        {
                            _virtualClockSeconds += dt;
                            _ = _controller.TickAnimations(dt);
                            StepIfManualClockOnUi();
                        }
                    });
                }, ct).ConfigureAwait(false);
            }

            await RunOnUiAsync(() => ExecuteGuardedUiDispatch(() =>
            {
                _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, to.X, to.Y, PointerButton.Primary, clickCount: 1, modality: InputModality.Pointer));
                releasedOnUi = true;
                StepIfManualClockOnUi();
            }), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            if (mayHaveDispatchedDown && !releasedOnUi)
            {
                await TryRunOnUiNoThrowAsync(() =>
                {
                    if (downDispatchedOnUi && !releasedOnUi)
                    {
                        releasedOnUi = true;
                        ExecuteGuardedUiDispatch(() =>
                        {
                            _ = _controller.HandlePointerCancel();
                            StepIfManualClockOnUi();
                        });
                    }
                }).ConfigureAwait(false);
            }
        }
    }

    private async Task<UiElementRef> ExecuteScrollUntilVisibleRpcAsync(RpcScrollUntilVisibleParams p, CancellationToken ct)
    {
        float safeStep = float.IsFinite(p.StepDistancePt) && p.StepDistancePt > 1f ? p.StepDistancePt : 160f;
        int limit = Math.Max(1, p.MaxScrolls);

        UiElementRef? existing = await RunOnUiAsync(() =>
        {
            UiTreeSnapshot tree = ProjectCurrentTreeOnUi();
            return ResolveTargetNode(p.Target, tree)?.ToElementRef();
        }, ct).ConfigureAwait(false);
        if (existing is not null)
        {
            return existing;
        }

        int stalledSteps = 0;
        for (int attempt = 0; attempt < limit; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            (UiRect scrollClip, float prevX, float prevY, InputModality mod) = await RunOnUiAsync(() =>
            {
                UiTreeSnapshot beforeTree = ProjectCurrentTreeOnUi();
                UiTreeNode scrollNode = ResolveTargetNode(p.Scrollable, beforeTree)
                    ?? throw new RaviaAssertionException(
                        $"Scrollable container {p.Scrollable.Describe()} was not found or is occluded while searching for {p.Target.Describe()}.");
                if (scrollNode.ClippedBounds.IsEmpty)
                {
                    throw new RaviaAssertionException(
                        $"Scrollable container {p.Scrollable.Describe()} has an empty clipped viewport rect.");
                }

                return (scrollNode.ClippedBounds, scrollNode.ScrollOffsetX, scrollNode.ScrollOffsetY, _currentModality);
            }, ct).ConfigureAwait(false);

            if (mod == InputModality.Touch)
            {
                float dragDist = MathF.Min(safeStep, p.Direction is ScrollSearchDirection.Down or ScrollSearchDirection.Up
                    ? MathF.Max(24f, scrollClip.Height * 0.65f)
                    : MathF.Max(24f, scrollClip.Width * 0.65f));
                (UiPoint from, UiPoint to) = p.Direction switch
                {
                    ScrollSearchDirection.Down => (new UiPoint(scrollClip.CenterX, scrollClip.CenterY + (dragDist * 0.5f)), new UiPoint(scrollClip.CenterX, scrollClip.CenterY - (dragDist * 0.5f))),
                    ScrollSearchDirection.Up => (new UiPoint(scrollClip.CenterX, scrollClip.CenterY - (dragDist * 0.5f)), new UiPoint(scrollClip.CenterX, scrollClip.CenterY + (dragDist * 0.5f))),
                    ScrollSearchDirection.Right => (new UiPoint(scrollClip.CenterX + (dragDist * 0.5f), scrollClip.CenterY), new UiPoint(scrollClip.CenterX - (dragDist * 0.5f), scrollClip.CenterY)),
                    ScrollSearchDirection.Left => (new UiPoint(scrollClip.CenterX - (dragDist * 0.5f), scrollClip.CenterY), new UiPoint(scrollClip.CenterX + (dragDist * 0.5f), scrollClip.CenterY)),
                    _ => (new UiPoint(scrollClip.CenterX, scrollClip.CenterY), new UiPoint(scrollClip.CenterX, scrollClip.CenterY)),
                };
                await ExecuteDragRpcAsync(from, to, steps: 6, durationSeconds: 0.09, ct).ConfigureAwait(false);
            }
            else
            {
                (float dx, float dy) = p.Direction switch
                {
                    ScrollSearchDirection.Down => (0f, -safeStep),
                    ScrollSearchDirection.Up => (0f, safeStep),
                    ScrollSearchDirection.Right => (-safeStep, 0f),
                    ScrollSearchDirection.Left => (safeStep, 0f),
                    _ => (0f, 0f),
                };
                await RunOnUiAsync(() => ExecuteGuardedUiDispatch(() =>
                {
                    _ = _controller.HandlePointerEvent(new PointerInputEvent(
                        PointerEventKind.Scroll,
                        scrollClip.CenterX,
                        scrollClip.CenterY,
                        scrollDeltaX: dx,
                        scrollDeltaY: dy,
                        scrollPhase: ScrollPhase.None,
                        precise: true,
                        modality: InputModality.Pointer));
                    StepIfManualClockOnUi();
                }), ct).ConfigureAwait(false);
            }

            _ = await ExecuteWaitForSettledRpcAsync(
                new SettleOptions { MaxFrames = 120, WallClockTimeout = TimeSpan.FromSeconds(1.5), ThrowOnTimeout = false },
                ct).ConfigureAwait(false);

            (UiElementRef? found, float nextX, float nextY) = await RunOnUiAsync(() =>
            {
                UiTreeSnapshot afterTree = ProjectCurrentTreeOnUi();
                UiTreeNode? targetNode = ResolveTargetNode(p.Target, afterTree);
                UiTreeNode? afterScroll = ResolveTargetNode(p.Scrollable, afterTree);
                return (targetNode?.ToElementRef(), afterScroll?.ScrollOffsetX ?? prevX, afterScroll?.ScrollOffsetY ?? prevY);
            }, ct).ConfigureAwait(false);

            if (found is not null)
            {
                return found;
            }

            if (MathF.Abs(nextX - prevX) < 0.25f && MathF.Abs(nextY - prevY) < 0.25f)
            {
                stalledSteps++;
                if (stalledSteps >= 2)
                {
                    throw new RaviaAssertionException(
                        $"ScrollUntilVisibleAsync stalled at scroll boundary ({nextX:F1}, {nextY:F1}) after {attempt + 1} step(s) " +
                        $"while scrolling {p.Scrollable.Describe()} {p.Direction} looking for {p.Target.Describe()}.");
                }
            }
            else
            {
                stalledSteps = 0;
            }
        }

        throw new RaviaAssertionException(
            $"Target {p.Target.Describe()} did not become visible after {limit} scroll steps ({p.Direction}) on {p.Scrollable.Describe()}.");
    }

    private void ExecuteEnterTextOnUi(UiTarget target, string text, bool clearExisting)
    {
        UiPoint pt = ResolveInteractionPointOnUi(target, out _);
        DispatchTapOnUi(pt.X, pt.Y, clickCount: 1);

        ComponentHost host = RequireComponentHostOnUi();
        InteractionSnapshot snap = _controller.Scene.DiagnosticsInteractionController?.Snapshot ?? default;
        if (snap.FocusedComponentId == 0 || snap.FocusedStableKey == 0 ||
            !host.TextInputStates.TryGetInputMetadata(snap.FocusedComponentId, snap.FocusedStableKey, out TextInputMetadataSnapshot meta))
        {
            throw new RaviaAssertionException(
                $"EnterTextAsync target {target.Describe()} did not focus a <TextInput> or <TextArea> element.");
        }

        if (meta.IsReadOnly)
        {
            throw new RaviaAssertionException(
                $"EnterTextAsync target {target.Describe()} is read-only and rejects text entry.");
        }

        if (clearExisting)
        {
            ExecuteGuardedUiDispatch(() =>
            {
                _ = _controller.HandleKeyDown(KeyCode.A, KeyModifiers.Control);
                _ = _controller.HandleKeyDown(KeyCode.Backspace, KeyModifiers.None);
                StepIfManualClockOnUi();
            });
        }

        if (text.Length > 0)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(text);
            bool accepted = true;
            ExecuteGuardedUiDispatch(() =>
            {
                accepted = _controller.HandleTextInput(utf8);
                if (accepted)
                {
                    StepIfManualClockOnUi();
                }
            });
            if (!accepted)
            {
                throw new RaviaAssertionException(
                    $"Focused text input at {target.Describe()} rejected text input \"{text}\".");
            }
        }
    }

    private void ExecuteSetViewportOnUi(RpcSetViewportParams p)
    {
        ViewportMetrics cur = _controller.CurrentMetrics;
        InputModality nextModality = p.Modality ?? _currentModality;
        SafeAreaInsets nextSafeArea = p.SafeArea ?? cur.SafeArea;
        _currentModality = nextModality;
        _controller.UpdateActiveInputModality(nextModality);

        float nextLogicalW;
        float nextLogicalH;
        float nextDpi;

        if (_dispatcher.IsLiveClockHost && !_dispatcher.CanResizeWindow)
        {
            // Fixed-surface mobile hosts (iOS UIView / Android SurfaceView) cannot resize their hardware swapchain;
            // keep physical/logical dimensions and DPI intact while updating modality and safe-area insets.
            nextLogicalW = cur.LogicalWidth;
            nextLogicalH = cur.LogicalHeight;
            nextDpi = cur.DpiScale;
        }
        else if (_dispatcher.IsLiveClockHost && _dispatcher.CanResizeWindow)
        {
            // Live desktop window: ResizeWindow updates CAMetalLayer at the window's native Retina backing scale;
            // preserve cur.DpiScale so IRaviaDriver's default dpiScale=1f never desyncs Retina swapchains.
            _dispatcher.ResizeWindow(p.LogicalWidth, p.LogicalHeight);
            cur = _controller.CurrentMetrics;
            nextLogicalW = p.LogicalWidth;
            nextLogicalH = p.LogicalHeight;
            nextDpi = cur.DpiScale;
        }
        else
        {
            if (_dispatcher.CanResizeWindow)
            {
                _dispatcher.ResizeWindow(p.LogicalWidth, p.LogicalHeight);
            }

            nextLogicalW = p.LogicalWidth;
            nextLogicalH = p.LogicalHeight;
            nextDpi = p.DpiScale > 0f ? p.DpiScale : cur.DpiScale;
        }

        ViewportMetrics nextMetrics = ViewportMetrics.FromLogical(
            nextLogicalW,
            nextLogicalH,
            nextDpi,
            nextSafeArea,
            nextModality,
            cur.PrimaryDisplayFeature,
            cur.HasDisplayFeature);
        _ = _controller.HandleResize(nextMetrics);
        StepIfManualClockOnUi();
    }

    private async Task<SettleResult> ExecuteWaitForSettledRpcAsync(SettleOptions opts, CancellationToken ct)
    {
        int maxFrames = Math.Max(1, opts.MaxFrames);
        float dt = opts.FrameStepSeconds > 0f ? opts.FrameStepSeconds : (1f / 60f);
        int requiredStable = Math.Max(1, opts.StableIdleFrames);
        TimeSpan wallTimeout = opts.WallClockTimeout > TimeSpan.Zero ? opts.WallClockTimeout : TimeSpan.FromSeconds(5);

        long startStamp = Stopwatch.GetTimestamp();
        int framesAdvanced = 0;
        float elapsedVirtual = 0f;
        int stableCount = 0;

        while (framesAdvanced < maxFrames && Stopwatch.GetElapsedTime(startStamp) < wallTimeout)
        {
            ct.ThrowIfCancellationRequested();
            (bool isIdle, int pendingImages, bool advanced) = await RunOnUiAsync(() =>
            {
                bool didAdvance = false;
                if (!_dispatcher.IsLiveClockHost)
                {
                    if (_controller.HasActiveAnimations)
                    {
                        _virtualClockSeconds += dt;
                        _ = _controller.TickAnimations(dt);
                        didAdvance = true;
                    }

                    if (_controller.IsDirty)
                    {
                        _ = _controller.StepIfDirty();
                        didAdvance = true;
                    }
                }

                bool clean = !_controller.IsDirty && !_controller.HasActiveAnimations;
                return (clean, _controller.Scene.PendingImageDecodeCount, didAdvance);
            }, ct).ConfigureAwait(false);

            if (advanced)
            {
                framesAdvanced++;
                elapsedVirtual += dt;
            }

            if (isIdle && pendingImages == 0)
            {
                stableCount++;
                if (stableCount >= requiredStable)
                {
                    float elapsed = _dispatcher.IsLiveClockHost
                        ? (float)Stopwatch.GetElapsedTime(startStamp).TotalSeconds
                        : elapsedVirtual;
                    return new SettleResult(true, framesAdvanced, elapsed);
                }

                if (!_dispatcher.IsLiveClockHost)
                {
                    continue;
                }
            }
            else
            {
                stableCount = 0;
            }

            if (_dispatcher.IsLiveClockHost || pendingImages > 0)
            {
                framesAdvanced++;
                await Task.Delay(TimeSpan.FromMilliseconds(16), ct).ConfigureAwait(false);
            }
        }

        if (opts.ThrowOnTimeout)
        {
            throw new RaviaAssertionException(
                $"WaitForSettledAsync did not reach an idle state within {maxFrames} frames / {wallTimeout.TotalSeconds:F1}s.");
        }

        float totalElapsed = _dispatcher.IsLiveClockHost
            ? (float)Stopwatch.GetElapsedTime(startStamp).TotalSeconds
            : elapsedVirtual;
        return new SettleResult(false, framesAdvanced, totalElapsed);
    }

    private void DispatchTapOnUi(float x, float y, byte clickCount)
    {
        try
        {
            ExecuteGuardedUiDispatch(() =>
            {
                _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x, y, modality: _currentModality));
                _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary, clickCount: clickCount, modality: _currentModality));
                StepIfManualClockOnUi();
            });
        }
        finally
        {
            ExecuteGuardedUiDispatch(() =>
            {
                _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary, clickCount: clickCount, modality: _currentModality));
                StepIfManualClockOnUi();
            });
        }
    }

    private void ExecuteGuardedUiDispatch(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (
            ex is not RaviaAssertionException &&
            ex is not NotSupportedException &&
            ex is not OperationCanceledException &&
            ex is not ObjectDisposedException &&
            ex is not RaviaRpcDispatchException)
        {
            RecordRuntimeError(ex, "HostDispatch");
        }
    }

    private void StepIfManualClockOnUi()
    {
        if (!_dispatcher.IsLiveClockHost && _controller.IsDirty)
        {
            _ = _controller.StepIfDirty();
        }
    }

    private void StepVirtualTimeOnUi(float dt)
    {
        _virtualClockSeconds += dt;
        _ = _controller.TickAnimations(dt);
        _ = _controller.TickGestureTimers(dt);
        if (_controller.IsDirty)
        {
            _ = _controller.StepIfDirty();
        }
    }

    private void AdvanceManualFramesOnUi(float totalSeconds)
    {
        const float Step = 1f / 60f;
        float rem = totalSeconds;
        while (rem > 0.0001f)
        {
            float dt = MathF.Min(Step, rem);
            StepVirtualTimeOnUi(dt);
            rem -= dt;
        }
    }

    private void EnsureFreshFrameIfDirtyOnUi()
    {
        if (!_dispatcher.IsLiveClockHost && _controller.IsDirty)
        {
            _ = _controller.StepIfDirty();
        }
    }

    private UiTreeSnapshot ProjectCurrentTreeOnUi()
    {
        EnsureFreshFrameIfDirtyOnUi();
        return ProjectCurrentTreeCore(_controller, _controller.Arena, _controller.Arena.NodeCount);
    }

    private UiTreeSnapshot ProjectCurrentTreeCore(FrameLoopController controller, FrameArena arena, uint nodeCount)
    {
        _ = nodeCount;
        ComponentHost? host = controller.Scene.DiagnosticsComponentHost;
        InteractionSnapshot snap = controller.Scene.DiagnosticsInteractionController?.Snapshot ?? default;
        ThemePalette palette = controller.ActivePalette;
        return UiTreeProjector.Project(arena, host, in snap, in palette, controller.CurrentMetrics, BuildFrameMetricsOnUi());
    }

    private FrameMetricsSnapshot BuildFrameMetricsOnUi()
    {
        RaviaRenderStats s = _controller.LastRenderStats;
        return new FrameMetricsSnapshot(
            _controller.FullRenderCount,
            _controller.CachedRedrawCount,
            _controller.TotalPresentedFrames,
            0UL,
            s.DrawCalls,
            s.InstanceCount,
            s.GlyphCount,
            s.AtlasUsedBytes,
            (int)_controller.Arena.NodeCount,
            _controller.IsDirty,
            _controller.HasActiveAnimations,
            _lastFrameAllocBytes);
    }

    private List<UiElementRef> FindAllByKeyOnUi(string key)
    {
        UiTreeSnapshot tree = ProjectCurrentTreeOnUi();
        var list = new List<UiElementRef>();
        VisitAllNodes(tree.Roots, n =>
        {
            if (n.IsVisible && !n.IsOccludedByModal && string.Equals(n.TestId, key, StringComparison.Ordinal))
            {
                list.Add(n.ToElementRef());
            }
        });
        return list;
    }

    private List<UiElementRef> FindAllByTextOnUi(string text, TextMatchMode mode)
    {
        UiTreeSnapshot tree = ProjectCurrentTreeOnUi();
        var list = new List<UiElementRef>();
        VisitAllNodes(tree.Roots, n =>
        {
            if (!n.IsVisible || n.IsOccludedByModal)
            {
                return;
            }

            if ((n.Text is not null && MatchesText(n.Text, text, mode)) ||
                (n.IsTextInput && string.IsNullOrEmpty(n.Text) && n.Placeholder is not null && MatchesText(n.Placeholder, text, mode)))
            {
                list.Add(n.ToElementRef());
            }
        });
        return list;
    }

    private UiElementRef? FindByAriaLabelOnUi(string label)
    {
        UiTreeSnapshot tree = ProjectCurrentTreeOnUi();
        var list = new List<UiElementRef>();
        VisitAllNodes(tree.Roots, n =>
        {
            if (n.IsVisible && !n.IsOccludedByModal && string.Equals(n.AriaLabel, label, StringComparison.Ordinal))
            {
                list.Add(n.ToElementRef());
            }
        });
        return SelectTopmost(list);
    }

    private UiElementRef? FindByRoleOnUi(AccessibilityRole role, string? label)
    {
        UiTreeSnapshot tree = ProjectCurrentTreeOnUi();
        var list = new List<UiElementRef>();
        VisitAllNodes(tree.Roots, n =>
        {
            if (!n.IsVisible || n.IsOccludedByModal || n.Role != role)
            {
                return;
            }

            if (label is not null &&
                !string.Equals(n.AriaLabel, label, StringComparison.Ordinal) &&
                !string.Equals(n.Text, label, StringComparison.Ordinal) &&
                !HasDescendantText(n, label))
            {
                return;
            }

            list.Add(n.ToElementRef());
        });
        return SelectTopmost(list);
    }

    private UiPoint ResolveInteractionPointOnUi(UiTarget target, out UiTreeNode? resolvedNode)
    {
        if (target.Kind == UiTargetKind.Point)
        {
            resolvedNode = null;
            return target.Point;
        }

        UiTreeSnapshot tree = ProjectCurrentTreeOnUi();
        resolvedNode = ResolveTargetNode(target, tree)
            ?? throw new RaviaAssertionException($"Target {target.Describe()} could not be found or is occluded.");
        UiRect clip = resolvedNode.ClippedBounds;
        if (clip.IsEmpty)
        {
            throw new RaviaAssertionException($"Target {target.Describe()} has an empty clipped viewport rect.");
        }

        float x = Math.Clamp(clip.CenterX, 0f, MathF.Max(0f, tree.LogicalWidth - 0.5f));
        float y = Math.Clamp(clip.CenterY, 0f, MathF.Max(0f, tree.LogicalHeight - 0.5f));
        return new UiPoint(x, y);
    }

    private UiTreeNode? ResolvePointNodeOnUi(UiPoint pt, UiTreeSnapshot tree)
    {
        DiagnosticsHitMatch hit = HitTester.HitTestAnyVisibleNode(_controller.Arena, pt.X, pt.Y);
        if (!hit.IsMatch)
        {
            return null;
        }

        return FindNodeByIndex(tree, hit.OwnerNodeIndex) ?? FindNodeByIndex(tree, hit.NodeIndex);
    }

    private static UiTreeNode? ResolveTargetNode(UiTarget target, UiTreeSnapshot tree, bool includeHiddenOrOccluded = false)
    {
        UiTreeNode? best = null;
        UiTreeNode? exactMatch = null;
        int bestLayer = -1;
        bool wantsExactIdentityNode = target.Kind == UiTargetKind.Element &&
            target.ComponentId != 0 &&
            target.StableKey != 0 &&
            target.NodeIndex != ElementNode.NoneIndex;

        VisitAllNodes(tree.Roots, n =>
        {
            if (!includeHiddenOrOccluded && (!n.IsVisible || n.IsOccludedByModal))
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
                    HasDescendantText(n, target.Query)),
                UiTargetKind.Element => (target.ComponentId != 0 && target.StableKey != 0)
                    ? n.ComponentId == target.ComponentId && n.StableKey == target.StableKey
                    : target.NodeIndex != ElementNode.NoneIndex && n.NodeIndex == target.NodeIndex,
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

    private static UiElementRef? SelectTopmost(IReadOnlyList<UiElementRef> candidates)
    {
        UiElementRef? best = null;
        for (int i = 0; i < candidates.Count; i++)
        {
            UiElementRef c = candidates[i];
            if (best is null || c.OverlayLayer > best.OverlayLayer)
            {
                best = c;
            }
        }

        return best;
    }

    private static UiTreeNode? FindNodeByIndex(UiTreeSnapshot tree, uint nodeIndex)
    {
        UiTreeNode? found = null;
        VisitAllNodes(tree.Roots, n =>
        {
            if (found is null && n.NodeIndex == nodeIndex)
            {
                found = n;
            }
        });
        return found;
    }

    private static void VisitAllNodes(IReadOnlyList<UiTreeNode> nodes, Action<UiTreeNode> visitor)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            UiTreeNode n = nodes[i];
            visitor(n);
            if (n.Children.Count > 0)
            {
                VisitAllNodes(n.Children, visitor);
            }
        }
    }

    private static bool HasDescendantText(UiTreeNode node, string text)
    {
        for (int i = 0; i < node.Children.Count; i++)
        {
            UiTreeNode child = node.Children[i];
            if (string.Equals(child.Text, text, StringComparison.Ordinal) || HasDescendantText(child, text))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesText(string candidate, string query, TextMatchMode mode) => mode switch
    {
        TextMatchMode.Exact => string.Equals(candidate, query, StringComparison.Ordinal),
        TextMatchMode.Contains => candidate.Contains(query, StringComparison.Ordinal),
        TextMatchMode.IgnoreCase => string.Equals(candidate, query, StringComparison.OrdinalIgnoreCase),
        TextMatchMode.ContainsIgnoreCase => candidate.Contains(query, StringComparison.OrdinalIgnoreCase),
        _ => false,
    };
}
