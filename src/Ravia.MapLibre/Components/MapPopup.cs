using Ravia.Maps;

namespace Ravia.MapLibre;

/// <summary>
/// Declarative zero-GC GPU-projected map callout anchored at WGS-84 (<see cref="Latitude"/>,
/// <see cref="Longitude"/>) inside a <see cref="MapLibreView"/>. Measures its content once via
/// <see cref="LayoutBox"/> settle and repositions via post-layout GPU
/// <see cref="VisualEffect.TranslateX"/>/<see cref="VisualEffect.TranslateY"/> so panning,
/// zooming, and inertia glides trigger zero relayouts and allocate 0 B on the managed heap.
/// </summary>
public sealed class MapPopup : RaviaComponent
{
    private const uint PopupRootKey = 0x4D50_5254u; // 'MPRT'
    private const uint PopupCardKey = 0x4D50_4344u; // 'MPCD'
    private const uint PopupCloseKey = 0x4D50_434Cu; // 'MPCL'
    private const uint PopupTipKey = 0x4D50_5450u; // 'MPTP'
    private const ushort CardSwallowSlot = 1;
    private const ushort CloseButtonSlot = 2;
    private const float TipSize = 10f;

    private static ReadOnlySpan<byte> CloseGlyphUtf8 => "×"u8;

    private MapViewportSnapshot _viewport;
    private bool _hasViewport;
    private MapLibrePopupHost? _popupHost;
    private string? _cachedTestId;
    private string? _cachedCloseTestId;

    /// <summary>WGS-84 latitude in degrees where the popup anchors.</summary>
    [Parameter]
    public double Latitude { get; set; }

    /// <summary>WGS-84 longitude in degrees where the popup anchors.</summary>
    [Parameter]
    public double Longitude { get; set; }

    /// <summary>Controls whether the popup is open and rendered (default <c>true</c>).</summary>
    [Parameter]
    public bool IsOpen { get; set; } = true;

    /// <summary>Placement relative to the projected point (<see cref="MapPopupAnchor.Auto"/> flips above/below viewport edges).</summary>
    [Parameter]
    public MapPopupAnchor Anchor { get; set; } = MapPopupAnchor.Auto;

    /// <summary>Spacing offset in logical points between the anchor coordinate and the popup card edge (default <c>12</c>).</summary>
    [Parameter]
    public float OffsetY { get; set; } = 12f;

    /// <summary>Minimum viewport edge margin in logical points used for horizontal clamping and auto-flip (default <c>12</c>).</summary>
    [Parameter]
    public float EdgeMargin { get; set; } = 12f;

    /// <summary>Maximum logical width of the callout card in points (default <c>280</c>).</summary>
    [Parameter]
    public float MaxWidth { get; set; } = 280f;

    /// <summary>Viewport culling margin in logical points outside the visible map bounds (default <c>160</c>).</summary>
    [Parameter]
    public float CullMargin { get; set; } = 160f;

    /// <summary>When <c>true</c> (default), draws a rotated SDF pointer tip connecting the card to the anchor coordinate.</summary>
    [Parameter]
    public bool ShowTip { get; set; } = true;

    /// <summary>When <c>true</c> (default), renders a built-in focusable close (<c>×</c>) button in the top-right corner.</summary>
    [Parameter]
    public bool ShowCloseButton { get; set; } = true;

    /// <summary>When <c>true</c> (default), clicking outside the popup on the map viewport invokes <see cref="OnClose"/>.</summary>
    [Parameter]
    public bool CloseOnMapClick { get; set; } = true;

    /// <summary>When <c>true</c> (default), pressing <c>Escape</c> while the map or popup close button is focused invokes <see cref="OnClose"/>.</summary>
    [Parameter]
    public bool CloseOnEscape { get; set; } = true;

    /// <summary>Raised on the UI thread when the user closes the popup via the close button, outside map click, or <c>Escape</c>.</summary>
    [Parameter]
    public RaviaCallback OnClose { get; set; }

    /// <summary>Optional <c>Class</c>/<c>Style</c> override applied to the popup card container.</summary>
    [Parameter]
    public StyleOverride? Style { get; set; }

    /// <summary>Optional deterministic <c>TestId</c> for <c>Ravia.Testing</c>.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional accessibility label for screen readers.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Arbitrary <c>.ravia</c> content rendered inside the popup callout card.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        bool changed = false;
        if (b.TryReadCascadingValue(name: null, out MapViewportSnapshot next) &&
            (!_hasViewport || next != _viewport))
        {
            _viewport = next;
            _hasViewport = true;
            changed = true;
        }

        if (b.TryReadCascadingValue(name: null, out MapLibrePopupHost? host) &&
            !ReferenceEquals(_popupHost, host))
        {
            _popupHost?.Unregister(this);
            _popupHost = host;
            _popupHost?.Register(this);
        }

        return changed;
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _popupHost?.Unregister(this);
        _popupHost = null;
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == CloseButtonSlot)
        {
            if (e.Kind == UiEventKind.Click)
            {
                InvokeClose();
                return;
            }

            if (e.Kind == UiEventKind.KeyDown &&
                (KeyCode)e.KeyCode == KeyCode.Escape &&
                CloseOnEscape &&
                IsOpen)
            {
                InvokeClose();
            }

            return;
        }

        if (slotId == CardSwallowSlot && e.Kind == UiEventKind.KeyDown &&
            (KeyCode)e.KeyCode == KeyCode.Escape &&
            CloseOnEscape &&
            IsOpen)
        {
            InvokeClose();
        }
    }

    internal void HandleHostMapClick()
    {
        if (IsOpen && CloseOnMapClick)
        {
            InvokeClose();
        }
    }

    internal bool HandleHostEscape()
    {
        if (IsOpen && CloseOnEscape)
        {
            InvokeClose();
            return true;
        }

        return false;
    }

    private void InvokeClose()
    {
        if (OnClose.HasValue)
        {
            OnClose.Invoke();
        }
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        if (!IsOpen || !_hasViewport || !ChildContent.HasValue)
        {
            return;
        }

        if (!_viewport.HasSettledSize)
        {
            EmitPopupTree(ref b, selfId, tx: 0f, ty: 0f, opacity: 0f, tipOffsetX: 0f, tipOffsetY: 0f, showTipNow: false);
            return;
        }

        if (!_viewport.TryProject(Latitude, Longitude, out float px, out float py))
        {
            return;
        }

        float cull = float.IsFinite(CullMargin) && CullMargin >= 0f ? CullMargin : 160f;
        if (px < -cull || px > _viewport.Width + cull || py < -cull || py > _viewport.Height + cull)
        {
            return;
        }

        bool hasSize = TryGetSettledLayoutBox(out LayoutBox settled, PopupRootKey) &&
                       settled.Width > 0f &&
                       settled.Height > 0f;
        if (!hasSize)
        {
            EmitPopupTree(ref b, selfId, tx: 0f, ty: 0f, opacity: 0f, tipOffsetX: 0f, tipOffsetY: 0f, showTipNow: false);
            return;
        }

        float w = settled.Width;
        float h = settled.Height;
        float offset = float.IsFinite(OffsetY) && OffsetY >= 0f ? OffsetY : 12f;
        float margin = float.IsFinite(EdgeMargin) && EdgeMargin >= 0f ? EdgeMargin : 12f;

        MapPopupAnchor resolvedAnchor = Anchor;
        if (resolvedAnchor == MapPopupAnchor.Auto)
        {
            float aboveTop = py - h - offset;
            resolvedAnchor = aboveTop < margin && (py + offset + h <= _viewport.Height - margin || py < _viewport.Height * 0.5f)
                ? MapPopupAnchor.Top
                : MapPopupAnchor.Bottom;
        }

        float tx;
        float ty;
        switch (resolvedAnchor)
        {
            case MapPopupAnchor.Top:
                tx = ClampHorizontal(px - (w * 0.5f), w, _viewport.Width, margin);
                ty = py + offset;
                break;

            case MapPopupAnchor.Left:
                tx = px + offset;
                ty = ClampVertical(py - (h * 0.5f), h, _viewport.Height, margin);
                break;

            case MapPopupAnchor.Right:
                tx = px - w - offset;
                ty = ClampVertical(py - (h * 0.5f), h, _viewport.Height, margin);
                break;

            default: // Bottom (card sits above coordinate)
                tx = ClampHorizontal(px - (w * 0.5f), w, _viewport.Width, margin);
                ty = py - h - offset;
                break;
        }

        float tipLocalX = Math.Clamp(px - tx, 14f, MathF.Max(14f, w - 14f)) - (TipSize * 0.5f);
        float tipLocalY = resolvedAnchor switch
        {
            MapPopupAnchor.Top => -(TipSize * 0.5f),
            MapPopupAnchor.Left => Math.Clamp(py - ty, 12f, MathF.Max(12f, h - 12f)) - (TipSize * 0.5f),
            MapPopupAnchor.Right => Math.Clamp(py - ty, 12f, MathF.Max(12f, h - 12f)) - (TipSize * 0.5f),
            _ => h - (TipSize * 0.5f),
        };
        if (resolvedAnchor == MapPopupAnchor.Left)
        {
            tipLocalX = -(TipSize * 0.5f);
        }
        else if (resolvedAnchor == MapPopupAnchor.Right)
        {
            tipLocalX = w - (TipSize * 0.5f);
        }

        EmitPopupTree(ref b, selfId, tx, ty, opacity: 1f, tipLocalX, tipLocalY, showTipNow: ShowTip);
    }

    private void EmitPopupTree(
        ref FrameBuilder b,
        ComponentId selfId,
        float tx,
        float ty,
        float opacity,
        float tipOffsetX,
        float tipOffsetY,
        bool showTipNow)
    {
        float maxW = float.IsFinite(MaxWidth) && MaxWidth > 40f ? MaxWidth : 280f;

        Style rootStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, float.NaN, float.NaN, 0f),
            Direction = FlexDirection.Column,
            FlexShrink = 0f,
            MaxWidth = Dimension.Px(maxW),
        };

        VisualEffect fx = VisualEffect.Identity with
        {
            TranslateX = tx,
            TranslateY = ty,
            Opacity = opacity,
        };
        b.AttachVisualEffect(ref rootStyle, in fx);

        uint rootIdx = b.OpenBox(in rootStyle, selfId.Value, PopupRootKey);
        if (rootIdx != ElementNode.NoneIndex)
        {
            _ = b.BeginLayoutBox(selfId, PopupRootKey, rootIdx);
            b.SetAccessibilityRole(rootIdx, selfId.Value, PopupRootKey, AccessibilityRole.Group);
            if (!string.IsNullOrEmpty(AriaLabel))
            {
                b.SetAccessibilityLabel(rootIdx, selfId.Value, PopupRootKey, AriaLabel);
            }

            if (!string.IsNullOrEmpty(TestId))
            {
                b.SetTestId(rootIdx, selfId.Value, PopupRootKey, TestId);
            }
        }

        if (showTipNow)
        {
            Style tipStyle = global::Ravia.Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(0f, float.NaN, float.NaN, 0f),
                Width = Dimension.Px(TipSize),
                Height = Dimension.Px(TipSize),
                BorderRadius = Corners.All(1.5f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                BorderWidth = 1f,
            };
            VisualEffect tipFx = VisualEffect.Identity with
            {
                TranslateX = tipOffsetX,
                TranslateY = tipOffsetY,
                RotationRadians = MathF.PI * 0.25f,
            };
            b.AttachVisualEffect(ref tipStyle, in tipFx);
            _ = b.OpenBox(in tipStyle, selfId.Value, PopupTipKey);
            b.CloseBox();
        }

        Style cardStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Relative,
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.FlexStart,
            GapColumn = 8f,
            Padding = new Edges(10f, 12f, 10f, 12f),
            BorderRadius = Corners.All(10f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderWidth = 1f,
            ShadowBlur = 12f,
            ShadowOffsetY = 4f,
            ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
        };
        Style?.ApplyTo(ref cardStyle);

        // CardSwallowSlot absorbs interior clicks so clicking inside the popup never triggers CloseOnMapClick or OnMapClick.
        _ = b.OpenBox(
            in cardStyle,
            selfId.Value,
            PopupCardKey,
            InteractionFlags.Clickable | InteractionFlags.Hoverable,
            CardSwallowSlot);

        Style contentStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            FlexGrow = 1f,
            FlexShrink = 1f,
        };
        _ = b.OpenBox(in contentStyle);
        ChildContent.Invoke(ref b);
        b.CloseBox();

        if (ShowCloseButton)
        {
            Style closeStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(22f),
                Height = Dimension.Px(22f),
                AlignItems = AlignItems.Center,
                JustifyContent = JustifyContent.Center,
                BorderRadius = Corners.All(6f),
                FlexShrink = 0f,
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            };
            uint closeIdx = b.OpenBox(
                in closeStyle,
                selfId.Value,
                PopupCloseKey,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.KeyInput,
                CloseButtonSlot);
            if (closeIdx != ElementNode.NoneIndex)
            {
                _ = b.TryAttachCursorStyle(closeIdx, CursorStyle.Pointer);
                b.SetAccessibilityRole(closeIdx, selfId.Value, PopupCloseKey, AccessibilityRole.Button);
                b.SetAccessibilityLabel(closeIdx, selfId.Value, PopupCloseKey, "Close popup");
                if (!string.IsNullOrEmpty(TestId))
                {
                    if (!string.Equals(_cachedTestId, TestId, StringComparison.Ordinal))
                    {
                        _cachedTestId = TestId;
                        _cachedCloseTestId = string.Concat(TestId, "-close");
                    }

                    b.SetTestId(closeIdx, selfId.Value, PopupCloseKey, _cachedCloseTestId!);
                }
            }

            Style closeGlyphStyle = global::Ravia.Style.Default with
            {
                FontSize = 14f,
                FontWeight = 600,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
                Flags = StyleFlags.TextNoWrap,
            };
            _ = b.Text(in closeGlyphStyle, CloseGlyphUtf8);
            b.CloseBox();
        }

        b.CloseBox();
        b.CloseBox();
    }

    private static float ClampHorizontal(float desiredX, float width, float viewportWidth, float margin)
    {
        float maxX = viewportWidth - width - margin;
        if (maxX <= margin)
        {
            return MathF.Max(0f, (viewportWidth - width) * 0.5f);
        }

        return Math.Clamp(desiredX, margin, maxX);
    }

    private static float ClampVertical(float desiredY, float height, float viewportHeight, float margin)
    {
        float maxY = viewportHeight - height - margin;
        if (maxY <= margin)
        {
            return MathF.Max(0f, (viewportHeight - height) * 0.5f);
        }

        return Math.Clamp(desiredY, margin, maxY);
    }
}
