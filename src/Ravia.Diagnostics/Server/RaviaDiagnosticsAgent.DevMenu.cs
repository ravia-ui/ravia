using Ravia.Host;
using Ravia.Testing;

namespace Ravia.Diagnostics;

public sealed partial class RaviaDiagnosticsAgent
{
    private readonly MobileDevMenuState _devMenuState = new();

    /// <inheritdoc />
    public float NextDiagnosticsGestureDelaySeconds => _devMenuState.NextGestureDelaySeconds;

    /// <inheritdoc />
    public bool HandleKeyDown(KeyCode key, KeyModifiers modifiers, bool isRepeat, FrameLoopController controller)
    {
        // Escape closes the on-device Dev Menu only when open.
        if (key == KeyCode.Escape && _overlayOptions.ShowDevMenu)
        {
            if (!isRepeat)
            {
                _overlayOptions = _overlayOptions with { ShowDevMenu = false };
                _devMenuState.CancelPointerLatch();
                SyncComponentHostAttachment(controller);
                controller.MarkDirty();
            }

            return true;
        }

        // Cmd+Shift+D (Apple) or Ctrl+Shift+D (non-Apple), no Alt toggles the Dev Menu + Perf Pill
        // (consumes key-repeat without toggling so holding the chord does not leak 'D' into focused inputs).
        if (key == KeyCode.D &&
            (modifiers & KeyModifiers.Shift) != 0 &&
            (modifiers & KeyModifiers.Alt) == 0 &&
            HasPlatformDevMenuModifier(modifiers))
        {
            if (!isRepeat)
            {
                ToggleDevMenuFromTrigger(controller, showPerfPillWhenOpening: true);
            }

            return true;
        }

        return HandleKeyDown(key, modifiers, controller);
    }

    /// <inheritdoc />
    public bool InterceptTouchEvent(in TouchInputEvent e, FrameLoopController controller)
    {
        if (!_devMenuState.ProcessTouch(in e))
        {
            return false;
        }

        ToggleDevMenuFromTrigger(controller, showPerfPillWhenOpening: true);
        return true;
    }

    /// <inheritdoc />
    public bool TickDiagnosticsGesture(float deltaTimeSeconds, FrameLoopController controller)
    {
        if (!_devMenuState.TickHold(deltaTimeSeconds))
        {
            return false;
        }

        ToggleDevMenuFromTrigger(controller, showPerfPillWhenOpening: true);
        return true;
    }

    /// <inheritdoc />
    public void OnPointerCancel() => _devMenuState.CancelPointerLatch();

    /// <summary>Exposes the active overlay options for diagnostics tests.</summary>
    internal DiagnosticsOverlayOptions CurrentOverlayOptions => _overlayOptions;

    /// <summary>Exposes the internal Mobile Dev Menu state for layout/hit-region tests.</summary>
    internal MobileDevMenuState DevMenuState => _devMenuState;

    private bool TryInterceptDevMenuPointerEvent(in PointerInputEvent e, FrameLoopController controller)
    {
        if (!_overlayOptions.ShowPerfPill && !_overlayOptions.ShowDevMenu)
        {
            return false;
        }

        bool consumed = _devMenuState.HandlePointerEvent(
            in e,
            _overlayOptions.ShowPerfPill,
            _overlayOptions.ShowDevMenu,
            out DevMenuAction action,
            out bool dismissDrawer);

        if (dismissDrawer)
        {
            _overlayOptions = _overlayOptions with { ShowDevMenu = false };
            SyncComponentHostAttachment(controller);
            controller.MarkDirty();
            return true;
        }

        if (action != DevMenuAction.None)
        {
            ExecuteDevMenuAction(action, controller);
            return true;
        }

        return consumed;
    }

    private void ExecuteDevMenuAction(DevMenuAction action, FrameLoopController controller)
    {
        switch (action)
        {
            case DevMenuAction.ToggleDevMenu:
                _overlayOptions = _overlayOptions with { ShowDevMenu = !_overlayOptions.ShowDevMenu };
                break;

            case DevMenuAction.CloseDevMenu:
                _overlayOptions = _overlayOptions with { ShowDevMenu = false };
                break;

            case DevMenuAction.TabControls:
                _devMenuState.ActiveTab = DevMenuTab.Controls;
                break;

            case DevMenuAction.TabErrors:
                _devMenuState.ActiveTab = DevMenuTab.Errors;
                break;

            case DevMenuAction.TabNetwork:
                _devMenuState.ActiveTab = DevMenuTab.Network;
                break;

            case DevMenuAction.ToggleBoxModel:
                _overlayOptions = _overlayOptions with { ShowBoxModel = !_overlayOptions.ShowBoxModel };
                break;

            case DevMenuAction.TogglePickMode:
                _overlayOptions = _overlayOptions with
                {
                    PickMode = !_overlayOptions.PickMode,
                    ShowBoxModel = !_overlayOptions.PickMode || _overlayOptions.ShowBoxModel,
                };
                break;

            case DevMenuAction.ToggleMemoFlash:
                _overlayOptions = _overlayOptions with { ShowMemoizationFlash = !_overlayOptions.ShowMemoizationFlash };
                break;

            case DevMenuAction.CycleTheme:
                _devMenuState.CycleTheme(controller);
                break;

            case DevMenuAction.ToggleDirection:
                MobileDevMenuState.ToggleDirection(controller);
                break;

            case DevMenuAction.CycleTextScale:
                MobileDevMenuState.CycleTextScale(controller);
                break;

            case DevMenuAction.TogglePerfPill:
                _overlayOptions = _overlayOptions with { ShowPerfPill = !_overlayOptions.ShowPerfPill };
                break;

            default:
                return;
        }

        SyncComponentHostAttachment(controller);
        controller.MarkDirty();
    }

    private void ToggleDevMenuFromTrigger(FrameLoopController controller, bool showPerfPillWhenOpening)
    {
        bool nextOpen = !_overlayOptions.ShowDevMenu;
        _overlayOptions = _overlayOptions with
        {
            ShowDevMenu = nextOpen,
            ShowPerfPill = nextOpen && showPerfPillWhenOpening ? true : _overlayOptions.ShowPerfPill,
        };
        _devMenuState.CancelPointerLatch();
        SyncComponentHostAttachment(controller);
        controller.MarkDirty();
    }

    private static bool HasPlatformDevMenuModifier(KeyModifiers modifiers)
    {
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst())
        {
            return (modifiers & (KeyModifiers.Meta | KeyModifiers.Control)) != 0;
        }

        return (modifiers & KeyModifiers.Control) != 0;
    }

    private static bool ShouldEnableDefaultPerfPill(FrameLoopController controller)
    {
#if DEBUG
        if (controller.CurrentMetrics.InitialModality != InputModality.Touch)
        {
            return false;
        }

        string? env = Environment.GetEnvironmentVariable("RAVIA_PERF_PILL");
        if (string.Equals(env, "0", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(env, "false", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
#else
        _ = controller;
        return false;
#endif
    }

    private int CopyLatestRuntimeErrorsZeroGc(Span<RuntimeErrorRecord?> destination, out int totalErrorCount)
    {
        lock (_errorLock)
        {
            totalErrorCount = _runtimeErrors.Count;
            if (totalErrorCount == 0 || destination.IsEmpty)
            {
                return 0;
            }

            int take = Math.Min(totalErrorCount, destination.Length);
            for (int i = 0; i < take; i++)
            {
                destination[i] = _runtimeErrors[totalErrorCount - 1 - i];
            }

            return take;
        }
    }
}
