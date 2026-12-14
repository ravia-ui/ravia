using System.Globalization;
using System.Text;
using Ravia.Host;
using Ravia.Testing;

namespace Ravia.Diagnostics;

/// <summary>Active tab shown inside the on-device Debug Mobile Dev Menu drawer.</summary>
internal enum DevMenuTab : byte
{
    Controls = 0,
    Errors = 1,
    Network = 2,
}

/// <summary>Theme preset cycle exposed in the on-device Debug Mobile Dev Menu.</summary>
internal enum DevMenuThemePreset : byte
{
    AppBaseline = 0,
    Light = 1,
    Dark = 2,
    HighContrastDark = 3,
    HighContrastLight = 4,
}

/// <summary>Interactive hit actions registered by <see cref="MobileDevMenuOverlay"/>.</summary>
internal enum DevMenuAction : byte
{
    None = 0,
    ToggleDevMenu = 1,
    CloseDevMenu = 2,
    TabControls = 3,
    TabErrors = 4,
    TabNetwork = 5,
    ToggleBoxModel = 6,
    TogglePickMode = 7,
    ToggleMemoFlash = 8,
    CycleTheme = 9,
    ToggleDirection = 10,
    CycleTextScale = 11,
    TogglePerfPill = 12,
}

/// <summary>Explicit hit-test bounding box recorded during overlay emission (0 B GC).</summary>
internal readonly struct DevMenuHitRegion
{
    public readonly float X;
    public readonly float Y;
    public readonly float Width;
    public readonly float Height;
    public readonly DevMenuAction Action;

    public DevMenuHitRegion(float x, float y, float width, float height, DevMenuAction action)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
        Action = action;
    }

    public bool Contains(float px, float py) =>
        px >= X && px <= X + Width && py >= Y && py <= Y + Height;
}

/// <summary>
/// Zero-GC state machine backing the <c>#if DEBUG</c> on-device Mobile Dev Menu and floating Perf Pill:
/// 3-finger long-press detector (<c>0.60 s</c>, drift <c>&lt;= 24 pt</c>), latched <c>Down -&gt; Up</c>
/// hit regions, baseline <c>@theme</c> palette preservation, and scratch spans for zero-GC overlay drawers.
/// </summary>
internal sealed class MobileDevMenuState
{
    public const float HoldThresholdSeconds = 0.60f;
    public const float MaxDriftPt = 24f;
    private const float MaxDriftSq = MaxDriftPt * MaxDriftPt;
    private const int MaxHitRegions = 24;

    private struct TouchPointerSlot
    {
        public bool Active;
        public int PointerId;
        public float StartX;
        public float StartY;
        public float LastX;
        public float LastY;
    }

    private static readonly float[] TextScaleSteps = [1.0f, 1.25f, 1.5f];

    // Pre-allocated hit table & overlay scratch buffers (0 B steady-state GC).
    private readonly DevMenuHitRegion[] _hitRegions = new DevMenuHitRegion[MaxHitRegions];
    internal readonly RuntimeErrorRecord?[] ErrorScratch = new RuntimeErrorRecord?[5];
    internal readonly DiagnosticsHttpRecord?[] NetworkScratch = new DiagnosticsHttpRecord?[5];

    private int _hitRegionCount;
    private bool _hasDrawerBounds;
    private float _drawerX;
    private float _drawerY;
    private float _drawerW;
    private float _drawerH;

    // Latched Down -> Up pointer interaction state.
    private DevMenuAction _pressedAction;
    private bool _pressedOutsideDrawer;

    // Inline 3-finger touch hold slots (0 B GC).
    private TouchPointerSlot _slot0;
    private TouchPointerSlot _slot1;
    private TouchPointerSlot _slot2;
    private bool _holdActive;
    private bool _holdTriggered;
    private float _holdElapsedSeconds;
    private double _lastTouchTimestamp;

    // Dev Menu view & baseline theme state.
    private DevMenuTab _activeTab = DevMenuTab.Controls;
    private DevMenuThemePreset _themePreset = DevMenuThemePreset.AppBaseline;
    private bool _hasBaselineTheme;
    private ThemePalette _baselinePalette;
    private AccessibilityPreferences _baselineA11y;
    private bool _lanEnabled;
    private byte[] _lanLabelUtf8 = Array.Empty<byte>();

    /// <summary><c>true</c> when LAN diagnostics pairing is active on this session.</summary>
    public bool IsLanEnabled => _lanEnabled;

    /// <summary>Pre-encoded non-secret UTF-8 <c>LAN: &lt;host&gt;:&lt;port&gt;</c> badge bytes (0 B steady-state GC).</summary>
    public ReadOnlySpan<byte> LanLabelUtf8 => _lanLabelUtf8;

    /// <summary>Pre-encodes the non-secret LAN status badge once at listener bind so overlay frames allocate 0 B.</summary>
    public void SetLanStatus(bool enabled, string? host, int port)
    {
        _lanEnabled = enabled;
        if (enabled && !string.IsNullOrWhiteSpace(host) && port > 0)
        {
            string formattedHost = RaviaLanPairingUri.FormatHostForUri(host);
            _lanLabelUtf8 = Encoding.UTF8.GetBytes($"LAN: {formattedHost}:{port.ToString(CultureInfo.InvariantCulture)}");
        }
        else
        {
            _lanLabelUtf8 = Array.Empty<byte>();
        }
    }

    public DevMenuTab ActiveTab
    {
        get => _activeTab;
        set => _activeTab = value;
    }

    public DevMenuThemePreset ThemePreset => _themePreset;

    /// <summary>Remaining seconds until the active 3-finger long-press fires, or <c>-1</c> when idle (0% idle CPU).</summary>
    public float NextGestureDelaySeconds =>
        _holdActive && !_holdTriggered
            ? MathF.Max(0.001f, HoldThresholdSeconds - _holdElapsedSeconds)
            : -1f;

    /// <summary>Returns the currently recorded hit regions for unit tests and pointer hit-testing.</summary>
    public ReadOnlySpan<DevMenuHitRegion> HitRegions => _hitRegions.AsSpan(0, _hitRegionCount);

    public bool TryGetHitRegion(DevMenuAction action, out DevMenuHitRegion region)
    {
        for (int i = _hitRegionCount - 1; i >= 0; i--)
        {
            if (_hitRegions[i].Action == action)
            {
                region = _hitRegions[i];
                return true;
            }
        }

        region = default;
        return false;
    }

    public void ResetHitRegions()
    {
        _hitRegionCount = 0;
        _hasDrawerBounds = false;
        _drawerX = 0f;
        _drawerY = 0f;
        _drawerW = 0f;
        _drawerH = 0f;
    }

    public void AddHitRegion(float x, float y, float width, float height, DevMenuAction action)
    {
        if (_hitRegionCount < _hitRegions.Length && width > 0f && height > 0f)
        {
            _hitRegions[_hitRegionCount++] = new DevMenuHitRegion(x, y, width, height, action);
        }
    }

    public void SetDrawerBounds(float x, float y, float width, float height)
    {
        _hasDrawerBounds = width > 0f && height > 0f;
        _drawerX = x;
        _drawerY = y;
        _drawerW = width;
        _drawerH = height;
    }

    public bool IsInsideDrawer(float x, float y) =>
        _hasDrawerBounds &&
        x >= _drawerX && x <= _drawerX + _drawerW &&
        y >= _drawerY && y <= _drawerY + _drawerH;

    public DevMenuAction HitTest(float x, float y)
    {
        for (int i = _hitRegionCount - 1; i >= 0; i--)
        {
            if (_hitRegions[i].Contains(x, y))
            {
                return _hitRegions[i].Action;
            }
        }

        return DevMenuAction.None;
    }

    public void CancelPointerLatch()
    {
        _pressedAction = DevMenuAction.None;
        _pressedOutsideDrawer = false;
    }

    /// <summary>
    /// Handles latched <c>Down -&gt; Up</c> pointer routing for the Perf Pill and Dev Menu drawer (0 B GC).
    /// Returns <c>true</c> when the overlay consumed the event.
    /// </summary>
    public bool HandlePointerEvent(
        in PointerInputEvent e,
        bool showPerfPill,
        bool showDevMenu,
        out DevMenuAction triggeredAction,
        out bool dismissDrawer)
    {
        triggeredAction = DevMenuAction.None;
        dismissDrawer = false;

        if (!showPerfPill && !showDevMenu)
        {
            CancelPointerLatch();
            return false;
        }

        switch (e.Kind)
        {
            case PointerEventKind.Down:
                if (e.Button != PointerButton.Primary)
                {
                    return showDevMenu;
                }

                DevMenuAction hitDown = HitTest(e.X, e.Y);
                if (hitDown != DevMenuAction.None)
                {
                    _pressedAction = hitDown;
                    _pressedOutsideDrawer = false;
                    return true;
                }

                if (showDevMenu)
                {
                    _pressedAction = DevMenuAction.None;
                    _pressedOutsideDrawer = !IsInsideDrawer(e.X, e.Y);
                    return true;
                }

                CancelPointerLatch();
                return false;

            case PointerEventKind.Move:
                if (_pressedAction != DevMenuAction.None || _pressedOutsideDrawer)
                {
                    return true;
                }

                return showDevMenu && IsInsideDrawer(e.X, e.Y);

            case PointerEventKind.Up:
                if (_pressedAction != DevMenuAction.None)
                {
                    DevMenuAction captured = _pressedAction;
                    _pressedAction = DevMenuAction.None;
                    _pressedOutsideDrawer = false;
                    if (HitTest(e.X, e.Y) == captured)
                    {
                        triggeredAction = captured;
                    }

                    return true;
                }

                if (_pressedOutsideDrawer)
                {
                    _pressedOutsideDrawer = false;
                    if (showDevMenu && !IsInsideDrawer(e.X, e.Y))
                    {
                        dismissDrawer = true;
                    }

                    return true;
                }

                return showDevMenu && IsInsideDrawer(e.X, e.Y);

            case PointerEventKind.Leave:
                if (_pressedAction != DevMenuAction.None || _pressedOutsideDrawer)
                {
                    CancelPointerLatch();
                    return true;
                }

                return false;

            default:
                return showDevMenu && IsInsideDrawer(e.X, e.Y);
        }
    }

    /// <summary>
    /// Feeds a raw multi-touch event into the 3-finger long-press state machine (0 B GC).
    /// Returns <c>true</c> the instant the 3-finger hold crosses <see cref="HoldThresholdSeconds"/>.
    /// </summary>
    public bool ProcessTouch(in TouchInputEvent e)
    {
        switch (e.Kind)
        {
            case TouchEventKind.Down:
                InsertOrUpdateSlot(e.PointerId, e.X, e.Y);
                if (CountActiveTouchSlots() == 3)
                {
                    _holdActive = true;
                    _holdTriggered = false;
                    _holdElapsedSeconds = 0f;
                    _lastTouchTimestamp = e.TimestampSeconds;
                }
                else
                {
                    _holdActive = false;
                    _holdElapsedSeconds = 0f;
                }

                return false;

            case TouchEventKind.Move:
                bool driftExceeded = UpdateSlotMoveAndCheckDrift(e.PointerId, e.X, e.Y);
                if (driftExceeded)
                {
                    _holdActive = false;
                    _holdElapsedSeconds = 0f;
                    return false;
                }

                if (_holdActive && !_holdTriggered && e.TimestampSeconds > _lastTouchTimestamp)
                {
                    double dt = e.TimestampSeconds - _lastTouchTimestamp;
                    _lastTouchTimestamp = e.TimestampSeconds;
                    if (dt is > 0.0 and < 10.0)
                    {
                        _holdElapsedSeconds += (float)dt;
                        if (_holdElapsedSeconds >= HoldThresholdSeconds)
                        {
                            _holdTriggered = true;
                            _holdActive = false;
                            ClearTouchSlots();
                            return true;
                        }
                    }
                }

                return false;

            case TouchEventKind.Up:
                RemoveSlot(e.PointerId);
                _holdActive = false;
                _holdElapsedSeconds = 0f;
                _holdTriggered = false;
                return false;

            case TouchEventKind.Cancel:
                ClearTouchSlots();
                _holdActive = false;
                _holdElapsedSeconds = 0f;
                _holdTriggered = false;
                return false;

            default:
                return false;
        }
    }

    /// <summary>
    /// Advances the active 3-finger hold timer by <paramref name="deltaTimeSeconds"/> (0 B GC).
    /// Returns <c>true</c> when the hold threshold is reached.
    /// </summary>
    public bool TickHold(float deltaTimeSeconds)
    {
        if (!_holdActive || _holdTriggered || !float.IsFinite(deltaTimeSeconds) || deltaTimeSeconds <= 0f)
        {
            return false;
        }

        _holdElapsedSeconds += deltaTimeSeconds;
        if (_lastTouchTimestamp > 0.0)
        {
            _lastTouchTimestamp += deltaTimeSeconds;
        }

        if (_holdElapsedSeconds >= HoldThresholdSeconds)
        {
            _holdTriggered = true;
            _holdActive = false;
            ClearTouchSlots();
            return true;
        }

        return false;
    }

    /// <summary>Cycles the Dev Menu theme preset while preserving the app's baseline <c>@theme</c> palette.</summary>
    public void CycleTheme(FrameLoopController controller)
    {
        if (!_hasBaselineTheme)
        {
            _baselinePalette = controller.ActivePalette;
            _baselineA11y = controller.AccessibilityPreferences;
            _hasBaselineTheme = true;
        }

        _themePreset = (DevMenuThemePreset)(((int)_themePreset + 1) % 5);
        AccessibilityPreferences currentA11y = controller.AccessibilityPreferences;

        switch (_themePreset)
        {
            case DevMenuThemePreset.AppBaseline:
                controller.SwapThemePalette(in _baselinePalette);
                var restoredA11y = new AccessibilityPreferences(
                    currentA11y.PrefersReducedMotion,
                    currentA11y.PrefersReducedTransparency,
                    _baselineA11y.PrefersHighContrast,
                    currentA11y.InvertColors,
                    _baselineA11y.SystemColorScheme,
                    currentA11y.OsTextScale);
                _ = controller.UpdateAccessibilityPreferences(in restoredA11y, renderIfDirty: false);
                break;

            case DevMenuThemePreset.Light:
                ThemePalette light = ThemePalettes.Light;
                controller.SwapThemePalette(in light);
                var lightA11y = new AccessibilityPreferences(
                    currentA11y.PrefersReducedMotion,
                    currentA11y.PrefersReducedTransparency,
                    prefersHighContrast: false,
                    currentA11y.InvertColors,
                    SystemColorScheme.Light,
                    currentA11y.OsTextScale);
                _ = controller.UpdateAccessibilityPreferences(in lightA11y, renderIfDirty: false);
                break;

            case DevMenuThemePreset.Dark:
                ThemePalette dark = ThemePalettes.Dark;
                controller.SwapThemePalette(in dark);
                var darkA11y = new AccessibilityPreferences(
                    currentA11y.PrefersReducedMotion,
                    currentA11y.PrefersReducedTransparency,
                    prefersHighContrast: false,
                    currentA11y.InvertColors,
                    SystemColorScheme.Dark,
                    currentA11y.OsTextScale);
                _ = controller.UpdateAccessibilityPreferences(in darkA11y, renderIfDirty: false);
                break;

            case DevMenuThemePreset.HighContrastDark:
                ThemePalette hcDark = CreateHighContrastDarkPalette();
                controller.SwapThemePalette(in hcDark);
                var hcDarkA11y = new AccessibilityPreferences(
                    currentA11y.PrefersReducedMotion,
                    currentA11y.PrefersReducedTransparency,
                    prefersHighContrast: true,
                    currentA11y.InvertColors,
                    SystemColorScheme.Dark,
                    currentA11y.OsTextScale);
                _ = controller.UpdateAccessibilityPreferences(in hcDarkA11y, renderIfDirty: false);
                break;

            case DevMenuThemePreset.HighContrastLight:
                ThemePalette hcLight = CreateHighContrastLightPalette();
                controller.SwapThemePalette(in hcLight);
                var hcLightA11y = new AccessibilityPreferences(
                    currentA11y.PrefersReducedMotion,
                    currentA11y.PrefersReducedTransparency,
                    prefersHighContrast: true,
                    currentA11y.InvertColors,
                    SystemColorScheme.Light,
                    currentA11y.OsTextScale);
                _ = controller.UpdateAccessibilityPreferences(in hcLightA11y, renderIfDirty: false);
                break;
        }

        controller.MarkDirty();
    }

    /// <summary>Toggles root reading direction between <see cref="TextDirection.Ltr"/> and <see cref="TextDirection.Rtl"/>.</summary>
    public static void ToggleDirection(FrameLoopController controller)
    {
        ComponentHost? host = controller.Scene.DiagnosticsComponentHost;
        if (host is null)
        {
            return;
        }

        bool isCurrentlyRtl = host.ResolveEffectiveRootRtl(controller.Arena.DefaultRtl);
        host.DirectionOverride = isCurrentlyRtl ? TextDirection.Ltr : TextDirection.Rtl;
        controller.MarkDirty();
    }

    /// <summary>Cycles OS accessibility text scale across <c>1.0x</c>, <c>1.25x</c>, and <c>1.5x</c>.</summary>
    public static void CycleTextScale(FrameLoopController controller)
    {
        AccessibilityPreferences current = controller.AccessibilityPreferences;
        float curScale = current.OsTextScale;
        float nextScale = TextScaleSteps[0];
        for (int i = 0; i < TextScaleSteps.Length; i++)
        {
            if (curScale < TextScaleSteps[i] - 0.05f)
            {
                nextScale = TextScaleSteps[i];
                break;
            }
        }

        AccessibilityPreferences updated = current.WithOsTextScale(nextScale);
        _ = controller.UpdateAccessibilityPreferences(in updated, renderIfDirty: false);
        controller.MarkDirty();
    }

    private int CountActiveTouchSlots() =>
        (_slot0.Active ? 1 : 0) + (_slot1.Active ? 1 : 0) + (_slot2.Active ? 1 : 0);

    private void InsertOrUpdateSlot(int pointerId, float x, float y)
    {
        if (_slot0.Active && _slot0.PointerId == pointerId)
        {
            _slot0 = new TouchPointerSlot { Active = true, PointerId = pointerId, StartX = x, StartY = y, LastX = x, LastY = y };
            return;
        }

        if (_slot1.Active && _slot1.PointerId == pointerId)
        {
            _slot1 = new TouchPointerSlot { Active = true, PointerId = pointerId, StartX = x, StartY = y, LastX = x, LastY = y };
            return;
        }

        if (_slot2.Active && _slot2.PointerId == pointerId)
        {
            _slot2 = new TouchPointerSlot { Active = true, PointerId = pointerId, StartX = x, StartY = y, LastX = x, LastY = y };
            return;
        }

        var next = new TouchPointerSlot { Active = true, PointerId = pointerId, StartX = x, StartY = y, LastX = x, LastY = y };
        if (!_slot0.Active)
        {
            _slot0 = next;
        }
        else if (!_slot1.Active)
        {
            _slot1 = next;
        }
        else if (!_slot2.Active)
        {
            _slot2 = next;
        }
    }

    private bool UpdateSlotMoveAndCheckDrift(int pointerId, float x, float y)
    {
        if (_slot0.Active && _slot0.PointerId == pointerId)
        {
            _slot0.LastX = x;
            _slot0.LastY = y;
            return ExceedsDrift(in _slot0);
        }

        if (_slot1.Active && _slot1.PointerId == pointerId)
        {
            _slot1.LastX = x;
            _slot1.LastY = y;
            return ExceedsDrift(in _slot1);
        }

        if (_slot2.Active && _slot2.PointerId == pointerId)
        {
            _slot2.LastX = x;
            _slot2.LastY = y;
            return ExceedsDrift(in _slot2);
        }

        return false;
    }

    private static bool ExceedsDrift(in TouchPointerSlot slot)
    {
        float dx = slot.LastX - slot.StartX;
        float dy = slot.LastY - slot.StartY;
        return (dx * dx) + (dy * dy) > MaxDriftSq;
    }

    private void RemoveSlot(int pointerId)
    {
        if (_slot0.Active && _slot0.PointerId == pointerId)
        {
            _slot0 = default;
        }
        else if (_slot1.Active && _slot1.PointerId == pointerId)
        {
            _slot1 = default;
        }
        else if (_slot2.Active && _slot2.PointerId == pointerId)
        {
            _slot2 = default;
        }
    }

    private void ClearTouchSlots()
    {
        _slot0 = default;
        _slot1 = default;
        _slot2 = default;
    }

    private static ThemePalette CreateHighContrastDarkPalette()
    {
        ThemePalette p = ThemePalettes.Dark;
        p.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.Surface, ThemeColorRgba.FromHexRgba(0x0B0E14FF));
        p.SetColor(ThemeColorId.SurfaceElevated, ThemeColorRgba.FromHexRgba(0x141923FF));
        p.SetColor(ThemeColorId.BorderSubtle, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.BorderStrong, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.TextPrimary, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.TextSecondary, ThemeColorRgba.FromHexRgba(0xE2E8F0FF));
        p.SetColor(ThemeColorId.Accent, ThemeColorRgba.FromHexRgba(0x38E8FFFF));
        return p;
    }

    private static ThemePalette CreateHighContrastLightPalette()
    {
        ThemePalette p = ThemePalettes.Light;
        p.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.Surface, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.SurfaceElevated, ThemeColorRgba.FromHexRgba(0xF1F5F9FF));
        p.SetColor(ThemeColorId.BorderSubtle, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.BorderStrong, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.TextPrimary, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.TextSecondary, ThemeColorRgba.FromHexRgba(0x0F172AFF));
        p.SetColor(ThemeColorId.Accent, ThemeColorRgba.FromHexRgba(0x0044CCFF));
        return p;
    }
}
