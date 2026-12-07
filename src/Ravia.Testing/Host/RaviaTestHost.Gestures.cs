using System.Text;
using Ravia.Host;

namespace Ravia.Testing;

public partial class RaviaTestHost
{
    /// <inheritdoc />
    public Task TapAsync(UiTarget target, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        UiPoint pt = ResolveInteractionPoint(target, out _);
        DispatchTapAt(pt.X, pt.Y, clickCount: 1);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DoubleTapAsync(UiTarget target, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        UiPoint pt = ResolveInteractionPoint(target, out _);
        DispatchTapAt(pt.X, pt.Y, clickCount: 1);
        _ = AdvanceTime(0.05f);
        DispatchTapAt(pt.X, pt.Y, clickCount: 2);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task LongPressAsync(UiTarget target, TimeSpan? duration = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        UiPoint pt = ResolveInteractionPoint(target, out _);
        float holdSeconds = duration.HasValue && duration.Value > TimeSpan.Zero
            ? (float)duration.Value.TotalSeconds
            : 0.55f;

        RunWithUiContext(() =>
        {
            InputModality mod = _currentModality;
            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, pt.X, pt.Y, modality: mod));
            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, pt.X, pt.Y, PointerButton.Primary, clickCount: 1, modality: mod));
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });

        _ = AdvanceTime(holdSeconds);

        RunWithUiContext(() =>
        {
            InputModality mod = _currentModality;
            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, pt.X, pt.Y, PointerButton.Primary, clickCount: 1, modality: mod));
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ContextMenuAsync(UiTarget target, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        UiPoint pt = ResolveInteractionPoint(target, out _);

        RunWithUiContext(() =>
        {
            InputModality mod = _currentModality;
            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, pt.X, pt.Y, modality: mod));
            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, pt.X, pt.Y, PointerButton.Secondary, clickCount: 1, modality: mod));
            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, pt.X, pt.Y, PointerButton.Secondary, clickCount: 1, modality: mod));
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DragAsync(
        UiPoint from,
        UiPoint to,
        int steps = 10,
        TimeSpan? duration = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        int clampedSteps = Math.Max(1, steps);
        float totalSeconds = duration.HasValue && duration.Value > TimeSpan.Zero
            ? (float)duration.Value.TotalSeconds
            : clampedSteps * _options.VirtualFrameStepSeconds;
        float dt = totalSeconds / clampedSteps;

        if (_currentModality == InputModality.Touch)
        {
            DispatchTouchDrag(from, to, clampedSteps, dt);
        }
        else
        {
            DispatchPointerDrag(from, to, clampedSteps, dt, KeyModifiers.None);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Performs a primary-button pointer drag from <paramref name="from"/> to <paramref name="to"/>
    /// while holding keyboard <paramref name="modifiers"/> (e.g., <see cref="KeyModifiers.Shift"/> or
    /// <see cref="KeyModifiers.Alt"/> for 3D map tilt/bearing).
    /// </summary>
    public Task DragAsync(
        UiPoint from,
        UiPoint to,
        KeyModifiers modifiers,
        int steps = 10,
        TimeSpan? duration = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        int clampedSteps = Math.Max(1, steps);
        float totalSeconds = duration.HasValue && duration.Value > TimeSpan.Zero
            ? (float)duration.Value.TotalSeconds
            : clampedSteps * _options.VirtualFrameStepSeconds;
        float dt = totalSeconds / clampedSteps;

        DispatchPointerDrag(from, to, clampedSteps, dt, modifiers);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Performs a secondary-button (right-button) pointer drag from <paramref name="from"/> to
    /// <paramref name="to"/> (e.g., 3D map bearing/pitch drag vs. right-click context menu).
    /// </summary>
    public Task SecondaryDragAsync(
        UiPoint from,
        UiPoint to,
        int steps = 10,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        int clampedSteps = Math.Max(1, steps);
        float dt = _options.VirtualFrameStepSeconds;

        RunWithUiContext(() =>
        {
            InputModality mod = _currentModality;
            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, from.X, from.Y, modality: mod));
            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, from.X, from.Y, PointerButton.Secondary, clickCount: 1, modality: mod));
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });

        for (int i = 1; i <= clampedSteps; i++)
        {
            float t = (float)i / clampedSteps;
            float x = from.X + ((to.X - from.X) * t);
            float y = from.Y + ((to.Y - from.Y) * t);
            _virtualClockSeconds += dt;
            RunWithUiContext(() =>
            {
                InputModality mod = _currentModality;
                _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x, y, modality: mod));
                _ = _controller.TickAnimations(dt);
                _ = _controller.TickGestureTimers(dt);
                DrainUiQueue();
                _ = StepControllerWithMetrics();
            });
        }

        RunWithUiContext(() =>
        {
            InputModality mod = _currentModality;
            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, to.X, to.Y, PointerButton.Secondary, clickCount: 1, modality: mod));
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });

        return Task.CompletedTask;
    }

    /// <summary>Simulates the pointer leaving the host window (dispatching <see cref="PointerEventKind.Leave"/>).</summary>
    public Task LeavePointerAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        RunWithUiContext(() =>
        {
            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Leave, 0f, 0f, modality: InputModality.Pointer));
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });
        return Task.CompletedTask;
    }

    /// <summary>Simulates the host window losing key focus (cancelling active secondary/primary drags cleanly).</summary>
    public Task SimulateWindowResignKeyAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        RunWithUiContext(() =>
        {
            _controller.HandleWindowResignKey();
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });
        return Task.CompletedTask;
    }

    /// <summary>Presses the secondary pointer button at (<paramref name="x"/>, <paramref name="y"/>) without releasing it.</summary>
    public Task SecondaryPointerDownAsync(float x, float y, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        RunWithUiContext(() =>
        {
            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x, y, modality: InputModality.Pointer));
            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Secondary, clickCount: 1, modality: InputModality.Pointer));
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task PinchAsync(
        UiPoint focalPoint,
        float scaleDelta,
        int steps = 10,
        TimeSpan? duration = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!float.IsFinite(focalPoint.X) || !float.IsFinite(focalPoint.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(focalPoint), "Pinch focal point must be finite.");
        }

        if (!float.IsFinite(scaleDelta) || scaleDelta <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(scaleDelta), "Pinch scaleDelta must be positive and finite.");
        }

        int clampedSteps = Math.Max(1, steps);
        float totalSeconds = duration.HasValue && duration.Value > TimeSpan.Zero
            ? (float)duration.Value.TotalSeconds
            : clampedSteps * _options.VirtualFrameStepSeconds;
        float dt = totalSeconds / clampedSteps;

        if (_currentModality == InputModality.Touch)
        {
            DispatchTouchPinch(focalPoint, scaleDelta, clampedSteps, dt);
        }
        else
        {
            DispatchTrackpadPinch(focalPoint, scaleDelta, clampedSteps, dt);
        }

        return Task.CompletedTask;
    }

    private void DispatchTouchPinch(UiPoint focalPoint, float targetScale, int steps, float dt)
    {
        const float BaseHalfSpan = 60f;
        const int FingerA = 1;
        const int FingerB = 2;

        RunWithUiContext(() =>
        {
            double t = _virtualClockSeconds;
            _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, FingerA, focalPoint.X - BaseHalfSpan, focalPoint.Y, t));
            _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, FingerB, focalPoint.X + BaseHalfSpan, focalPoint.Y, t));
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });

        for (int i = 1; i <= steps; i++)
        {
            float frac = (float)i / steps;
            float scale = 1f + ((targetScale - 1f) * frac);
            float halfSpan = BaseHalfSpan * scale;
            _virtualClockSeconds += dt;
            RunWithUiContext(() =>
            {
                double t = _virtualClockSeconds;
                _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, FingerA, focalPoint.X - halfSpan, focalPoint.Y, t));
                _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, FingerB, focalPoint.X + halfSpan, focalPoint.Y, t));
                _ = _controller.TickAnimations(dt);
                _ = _controller.TickGestureTimers(dt);
                DrainUiQueue();
                _ = StepControllerWithMetrics();
            });
        }

        float finalHalfSpan = BaseHalfSpan * targetScale;
        RunWithUiContext(() =>
        {
            double t = _virtualClockSeconds;
            _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, FingerB, focalPoint.X + finalHalfSpan, focalPoint.Y, t));
            _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, FingerA, focalPoint.X - finalHalfSpan, focalPoint.Y, t));
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });
    }

    private void DispatchTrackpadPinch(UiPoint focalPoint, float targetScale, int steps, float dt)
    {
        RunWithUiContext(() =>
        {
            var began = new PinchInputEvent(GesturePhase.Began, focalPoint.X, focalPoint.Y, scaleDelta: 1f, modality: InputModality.Pointer, cumulativeScale: 1f);
            _ = _controller.HandlePinchEvent(in began);
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });

        float prevCumulative = 1f;
        for (int i = 1; i <= steps; i++)
        {
            float frac = (float)i / steps;
            float nextCumulative = 1f + ((targetScale - 1f) * frac);
            float stepScaleDelta = nextCumulative / MathF.Max(0.01f, prevCumulative);
            prevCumulative = nextCumulative;
            _virtualClockSeconds += dt;
            RunWithUiContext(() =>
            {
                var changed = new PinchInputEvent(GesturePhase.Changed, focalPoint.X, focalPoint.Y, scaleDelta: stepScaleDelta, modality: InputModality.Pointer, cumulativeScale: nextCumulative);
                _ = _controller.HandlePinchEvent(in changed);
                _ = _controller.TickAnimations(dt);
                _ = _controller.TickGestureTimers(dt);
                DrainUiQueue();
                _ = StepControllerWithMetrics();
            });
        }

        RunWithUiContext(() =>
        {
            var ended = new PinchInputEvent(GesturePhase.Ended, focalPoint.X, focalPoint.Y, scaleDelta: 1f, modality: InputModality.Pointer, cumulativeScale: targetScale);
            _ = _controller.HandlePinchEvent(in ended);
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });
    }

    /// <inheritdoc />
    public Task<UiElementRef> ScrollUntilVisibleAsync(
        UiTarget scrollable,
        UiTarget target,
        ScrollSearchDirection direction = ScrollSearchDirection.Down,
        float stepDistancePt = 160f,
        int maxScrolls = 30,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        float safeStep = float.IsFinite(stepDistancePt) && stepDistancePt > 1f ? stepDistancePt : 160f;
        int limit = Math.Max(1, maxScrolls);

        UiTreeSnapshot initialTree = GetTree();
        UiTreeNode? existing = ResolveTargetNode(target, initialTree);
        if (existing is not null)
        {
            return Task.FromResult(existing.ToElementRef());
        }

        int stalledSteps = 0;
        for (int attempt = 0; attempt < limit; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            UiTreeSnapshot beforeTree = GetTree();
            UiTreeNode? scrollNode = ResolveTargetNode(scrollable, beforeTree);
            if (scrollNode is null)
            {
                throw new RaviaAssertionException(
                    $"Scrollable container {scrollable.Describe()} was not found or is occluded while searching for {target.Describe()}.");
            }

            float prevX = scrollNode.ScrollOffsetX;
            float prevY = scrollNode.ScrollOffsetY;
            UiRect scrollClip = scrollNode.ClippedBounds;
            if (scrollClip.IsEmpty)
            {
                throw new RaviaAssertionException(
                    $"Scrollable container {scrollable.Describe()} has an empty clipped viewport rect.");
            }

            if (_currentModality == InputModality.Touch)
            {
                // Touch drag moves content with the finger: dragging up (negative dy) increases vertical scroll offset (Down).
                float dragDist = MathF.Min(safeStep, direction is ScrollSearchDirection.Down or ScrollSearchDirection.Up
                    ? MathF.Max(24f, scrollClip.Height * 0.65f)
                    : MathF.Max(24f, scrollClip.Width * 0.65f));
                (UiPoint from, UiPoint to) = direction switch
                {
                    ScrollSearchDirection.Down => (new UiPoint(scrollClip.CenterX, scrollClip.CenterY + (dragDist * 0.5f)), new UiPoint(scrollClip.CenterX, scrollClip.CenterY - (dragDist * 0.5f))),
                    ScrollSearchDirection.Up => (new UiPoint(scrollClip.CenterX, scrollClip.CenterY - (dragDist * 0.5f)), new UiPoint(scrollClip.CenterX, scrollClip.CenterY + (dragDist * 0.5f))),
                    ScrollSearchDirection.Right => (new UiPoint(scrollClip.CenterX + (dragDist * 0.5f), scrollClip.CenterY), new UiPoint(scrollClip.CenterX - (dragDist * 0.5f), scrollClip.CenterY)),
                    ScrollSearchDirection.Left => (new UiPoint(scrollClip.CenterX - (dragDist * 0.5f), scrollClip.CenterY), new UiPoint(scrollClip.CenterX + (dragDist * 0.5f), scrollClip.CenterY)),
                    _ => (new UiPoint(scrollClip.CenterX, scrollClip.CenterY), new UiPoint(scrollClip.CenterX, scrollClip.CenterY)),
                };
                DispatchTouchDrag(from, to, steps: 6, dt: _options.VirtualFrameStepSeconds);
            }
            else
            {
                // In ScrollStateTable.ApplyWheelDelta, offset = offset - delta, so negative delta scrolls Down/Right.
                (float dx, float dy) = direction switch
                {
                    ScrollSearchDirection.Down => (0f, -safeStep),
                    ScrollSearchDirection.Up => (0f, safeStep),
                    ScrollSearchDirection.Right => (-safeStep, 0f),
                    ScrollSearchDirection.Left => (safeStep, 0f),
                    _ => (0f, 0f),
                };

                RunWithUiContext(() =>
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
                    DrainUiQueue();
                    _ = StepControllerWithMetrics();
                });
            }

            _ = PumpAndSettle(new SettleOptions { MaxFrames = 120, ThrowOnTimeout = false });

            UiTreeSnapshot afterTree = GetTree();
            UiTreeNode? found = ResolveTargetNode(target, afterTree);
            if (found is not null)
            {
                return Task.FromResult(found.ToElementRef());
            }

            UiTreeNode? afterScroll = ResolveTargetNode(scrollable, afterTree);
            float nextX = afterScroll?.ScrollOffsetX ?? prevX;
            float nextY = afterScroll?.ScrollOffsetY ?? prevY;
            if (MathF.Abs(nextX - prevX) < 0.25f && MathF.Abs(nextY - prevY) < 0.25f)
            {
                stalledSteps++;
                if (stalledSteps >= 2)
                {
                    throw new RaviaAssertionException(
                        $"ScrollUntilVisibleAsync stalled at scroll boundary ({nextX:F1}, {nextY:F1}) after {attempt + 1} step(s) " +
                        $"while scrolling {scrollable.Describe()} {direction} looking for {target.Describe()}.");
                }
            }
            else
            {
                stalledSteps = 0;
            }
        }

        throw new RaviaAssertionException(
            $"Target {target.Describe()} did not become visible after {limit} scroll steps ({direction}) on {scrollable.Describe()}.");
    }

    /// <inheritdoc />
    public Task EnterTextAsync(
        UiTarget target,
        string text,
        bool clearExisting = false,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(text);
        ObjectDisposedException.ThrowIf(_disposed, this);

        UiPoint pt = ResolveInteractionPoint(target, out _);
        DispatchTapAt(pt.X, pt.Y, clickCount: 1);

        // Verify focus actually landed on a writable RoleTextInput slot.
        InteractionSnapshot snap = _interaction.Snapshot;
        if (snap.FocusedComponentId == 0 || snap.FocusedStableKey == 0 ||
            !_componentHost.TextInputStates.TryGetInputMetadata(snap.FocusedComponentId, snap.FocusedStableKey, out TextInputMetadataSnapshot inputMeta))
        {
            throw new RaviaAssertionException(
                $"EnterTextAsync target {target.Describe()} did not focus a <TextInput> or <TextArea> element.");
        }

        if (inputMeta.IsReadOnly)
        {
            throw new RaviaAssertionException(
                $"EnterTextAsync target {target.Describe()} is read-only and rejects text entry.");
        }

        RunWithUiContext(() =>
        {
            if (clearExisting)
            {
                _ = _controller.HandleKeyDown(KeyCode.A, KeyModifiers.Control);
                _ = _controller.HandleKeyDown(KeyCode.Backspace, KeyModifiers.None);
                DrainUiQueue();
                _ = StepControllerWithMetrics();
            }

            if (text.Length > 0)
            {
                byte[] utf8 = Encoding.UTF8.GetBytes(text);
                bool accepted = _controller.HandleTextInput(utf8);
                if (!accepted)
                {
                    throw new RaviaAssertionException(
                        $"Focused text input at {target.Describe()} rejected text input \"{text}\".");
                }

                DrainUiQueue();
                _ = StepControllerWithMetrics();
            }
        });

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SendKeyAsync(
        KeyCode key,
        KeyModifiers modifiers = KeyModifiers.None,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        RunWithUiContext(() =>
        {
            _ = _controller.HandleKeyDown(key, modifiers);
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> BackAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        bool handled = RunWithUiContext(() =>
        {
            bool result = _controller.HandleBack();
            DrainUiQueue();
            _ = StepControllerWithMetrics();
            return result;
        });
        return Task.FromResult(handled);
    }

    private void DispatchTapAt(float x, float y, byte clickCount)
    {
        RunWithUiContext(() =>
        {
            InputModality mod = _currentModality;
            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x, y, modality: mod));
            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary, clickCount: clickCount, modality: mod));
            DrainUiQueue();
            _ = StepControllerWithMetrics();
            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary, clickCount: clickCount, modality: mod));
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });
    }

    private void DispatchPointerDrag(UiPoint from, UiPoint to, int steps, float dt, KeyModifiers modifiers)
    {
        RunWithUiContext(() =>
        {
            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, from.X, from.Y, modifiers: modifiers, modality: InputModality.Pointer));
            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, from.X, from.Y, PointerButton.Primary, clickCount: 1, modifiers: modifiers, modality: InputModality.Pointer));
            DrainUiQueue();
            _ = StepControllerWithMetrics();

            for (int i = 1; i <= steps; i++)
            {
                float t = i / (float)steps;
                float x = from.X + ((to.X - from.X) * t);
                float y = from.Y + ((to.Y - from.Y) * t);
                _virtualClockSeconds += dt;
                _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x, y, PointerButton.Primary, modifiers: modifiers, modality: InputModality.Pointer));
                _ = _controller.TickAnimations(dt);
                DrainUiQueue();
                _ = StepControllerWithMetrics();
            }

            _ = _controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, to.X, to.Y, PointerButton.Primary, clickCount: 1, modifiers: modifiers, modality: InputModality.Pointer));
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });
    }

    private void DispatchTouchDrag(UiPoint from, UiPoint to, int steps, float dt)
    {
        int pointerId = _nextTouchPointerId++;
        RunWithUiContext(() =>
        {
            _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, pointerId, from.X, from.Y, _virtualClockSeconds));
            DrainUiQueue();
            _ = StepControllerWithMetrics();

            for (int i = 1; i <= steps; i++)
            {
                float t = i / (float)steps;
                float x = from.X + ((to.X - from.X) * t);
                float y = from.Y + ((to.Y - from.Y) * t);
                _virtualClockSeconds += dt;
                _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, pointerId, x, y, _virtualClockSeconds));
                _ = _controller.TickAnimations(dt);
                DrainUiQueue();
                _ = StepControllerWithMetrics();
            }

            _virtualClockSeconds += dt;
            _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, pointerId, to.X, to.Y, _virtualClockSeconds));
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });
    }

    /// <summary>
    /// Dispatches a mouse-wheel or trackpad scroll event at logical viewport coordinates
    /// (<paramref name="logicalX"/>, <paramref name="logicalY"/>) with (<paramref name="deltaX"/>,
    /// <paramref name="deltaY"/>) and active keyboard <paramref name="modifiers"/>, stepping the scene
    /// immediately (positive <paramref name="deltaY"/> scrolls up / zooms in).
    /// </summary>
    public Task SendWheelAsync(
        float logicalX,
        float logicalY,
        float deltaX,
        float deltaY,
        KeyModifiers modifiers = KeyModifiers.None,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        RunWithUiContext(() =>
        {
            _ = _controller.HandlePointerEvent(new PointerInputEvent(
                PointerEventKind.Move,
                logicalX,
                logicalY,
                modifiers: modifiers,
                modality: InputModality.Pointer));
            _ = _controller.HandlePointerEvent(new PointerInputEvent(
                PointerEventKind.Scroll,
                logicalX,
                logicalY,
                modifiers: modifiers,
                scrollDeltaX: deltaX,
                scrollDeltaY: deltaY,
                modality: InputModality.Pointer));
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });
        return Task.CompletedTask;
    }
}
