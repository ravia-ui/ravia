namespace Ravia.Controls;

/// <summary>
/// Selectable radio option rendered inside a <see cref="RadioGroup{TValue}"/> with a spring-animated
/// inner dot, optional <see cref="Description"/> or custom <see cref="ChildContent"/>,
/// <see cref="ControlMetrics"/> Touch target sizing (<c>&gt;= 44×44 pt</c>), keyboard arrow/<c>Home</c>/<c>End</c>
/// coordination with RTL support, and <see cref="AccessibilityRole.CheckBox"/> (<c>"Selected"</c>/<c>"Unselected"</c>)
/// semantics (0 B steady-state GC).
/// </summary>
/// <typeparam name="TValue">Option value type matching the enclosing <see cref="RadioGroup{TValue}"/>.</typeparam>
public sealed class RadioButton<TValue> : RaviaComponent
{
    private const uint RootKey = 0x5244_4254u; // 'RDBT'
    private const uint DotSpringKey = 0x5244_4454u; // 'RDDT'
    private const uint RingColorKey = 0x5244_5243u; // 'RDRC'
    private const ushort SelectSlotId = 1;

    private static readonly SpringConfig DotSpring = new(stiffness: 460f, damping: 30f, mass: 1f, positionEpsilon: 0.01f);

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private RadioGroupScope<TValue> _scope;
    private RadioGroupCoordinator<TValue>? _registeredCoordinator;
    private ComponentId _registeredId;

    /// <summary>Value represented by this radio option.</summary>
    [Parameter]
    public TValue Value { get; set; } = default!;

    /// <summary>Optional primary text label rendered beside the radio indicator.</summary>
    [Parameter]
    public string? Label { get; set; }

    /// <summary>Optional secondary helper description rendered beneath <see cref="Label"/>.</summary>
    [Parameter]
    public string? Description { get; set; }

    /// <summary>Optional custom child markup rendered instead of or alongside <see cref="Label"/>.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>When <c>true</c>, disables this option and excludes it from keyboard arrow stepping.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional explicit accessibility label (falls back to <see cref="Label"/>).</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        bool changed = false;
        if (b.TryReadCascadingValue(name: null, out ViewportInfo nextVp) && !_viewport.Equals(nextVp))
        {
            _viewport = nextVp;
            changed = true;
        }

        if (b.TryReadCascadingValue(name: null, out RadioGroupScope<TValue> nextScope) && !_scope.Equals(nextScope))
        {
            if (!ReferenceEquals(_registeredCoordinator, nextScope.Coordinator) &&
                _registeredCoordinator is not null &&
                _registeredId.IsValid)
            {
                _registeredCoordinator.Remove(_registeredId);
            }

            _scope = nextScope;
            changed = true;
        }

        return changed;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (_scope.Coordinator is not null && Id.IsValid)
        {
            _registeredCoordinator = _scope.Coordinator;
            _registeredId = Id;
            _scope.Coordinator.Upsert(Id, RootKey, Value, Disabled || _scope.GroupDisabled, ElementNode.NoneIndex);
        }
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        bool effectiveDisabled = Disabled || _scope.GroupDisabled;
        bool selected = EqualityComparer<TValue>.Default.Equals(_scope.SelectedValue, Value);
        bool hovered = !effectiveDisabled && b.IsHovered(selfId.Value, RootKey);
        bool focused = !effectiveDisabled && b.ShouldShowFocusRing(selfId.Value, RootKey);

        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 34f, ControlMetrics.MinTouchTargetPt);
        float minW = ControlMetrics.ResolveMinWidth(_viewport.InputModality, 44f, ControlMetrics.MinTouchTargetPt);

        Style rowStyle = global::Ravia.Style.Default with
        {
            MinWidth = Dimension.Px(minW),
            MinHeight = Dimension.Px(minH),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 10f,
            Padding = new Edges(6f, 10f, 6f, 8f),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
            BorderWidth = focused ? 1.5f : 0f,
            BorderColor = focused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
        };
        Style.ApplyTo(ref rowStyle);

        if (effectiveDisabled && !_scope.GroupDisabled)
        {
            var dimFx = new VisualEffect(0f, 0f, 1f, 1f, 0.55f);
            b.AttachVisualEffect(ref rowStyle, in dimFx);
        }

        InteractionFlags flags = effectiveDisabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable |
              InteractionFlags.Hoverable |
              InteractionFlags.Focusable |
              InteractionFlags.KeyInput |
              InteractionFlags.Ripple;

        uint rootIdx = b.OpenBox(
            in rowStyle,
            selfId.Value,
            RootKey,
            flags,
            effectiveDisabled ? ElementNode.NoEventSlot : SelectSlotId);

        if (_scope.Coordinator is not null)
        {
            _registeredCoordinator = _scope.Coordinator;
            _registeredId = selfId;
            _scope.Coordinator.Upsert(selfId, RootKey, Value, effectiveDisabled, rootIdx);
        }

        b.SetAccessibilityRole(rootIdx, selfId.Value, RootKey, AccessibilityRole.CheckBox);
        b.SetAccessibilityValue(rootIdx, selfId.Value, RootKey, selected ? "Selected"u8 : "Unselected"u8);
        AccessibilityStates states = selected
            ? (AccessibilityStates.Checked | AccessibilityStates.Selected)
            : AccessibilityStates.None;
        if (effectiveDisabled)
        {
            states |= AccessibilityStates.Disabled;
        }

        b.SetAccessibilityState(rootIdx, selfId.Value, RootKey, states);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(rootIdx, selfId.Value, RootKey, AriaLabel);
        }

        b.SetTestId(rootIdx, selfId.Value, RootKey, TestId);

        // Spring-animated radio circle and inner dot.
        ColorToken targetRing = ColorToken.FromTheme(
            focused
                ? ThemeColorId.FocusRing
                : selected
                    ? ThemeColorId.Accent
                    : ThemeColorId.BorderStrong);
        ColorToken ringColor = b.UseColorTransition(selfId, RingColorKey, targetRing, 0.14f, EasingCurve.EaseInOut);
        float dotScale = b.UseSpring(selfId, DotSpringKey, selected ? 1f : 0f, in DotSpring, out _);

        Style outerCircle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(18f),
            Height = Dimension.Px(18f),
            BorderRadius = Corners.All(9f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderWidth = selected ? 2f : 1.5f,
            BorderColor = ringColor,
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
        };
        _ = b.OpenBox(in outerCircle);

        if (dotScale > 0.02f)
        {
            float clampedScale = Math.Clamp(dotScale, 0f, 1.15f);
            Style dotStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(8f),
                Height = Dimension.Px(8f),
                BorderRadius = Corners.All(4f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            var dotFx = new VisualEffect(0f, 0f, clampedScale, clampedScale, Math.Clamp(dotScale, 0f, 1f));
            b.AttachVisualEffect(ref dotStyle, in dotFx);
            _ = b.Box(in dotStyle);
        }

        b.CloseBox(); // outerCircle

        if (ChildContent.HasValue)
        {
            ChildContent.Invoke(ref b);
        }
        else if (!string.IsNullOrEmpty(Label) || !string.IsNullOrEmpty(Description))
        {
            Style textCol = global::Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
                GapRow = 2f,
                FlexShrink = 1f,
                MinWidth = Dimension.Px(0f),
            };
            _ = b.OpenBox(in textCol);

            if (!string.IsNullOrEmpty(Label))
            {
                Style labelStyle = global::Ravia.Style.Default with
                {
                    FontSize = 14f,
                    FontWeight = selected ? (ushort)600 : (ushort)400,
                    TextColor = ColorToken.FromTheme(effectiveDisabled ? ThemeColorId.TextSecondary : ThemeColorId.TextPrimary),
                    Flags = StyleFlags.TextNoWrap,
                };
                _ = b.Text(in labelStyle, $"{Label}");
            }

            if (!string.IsNullOrEmpty(Description))
            {
                Style descStyle = global::Ravia.Style.Default with
                {
                    FontSize = 12f,
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
                };
                _ = b.Text(in descStyle, $"{Description}");
            }

            b.CloseBox();
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        if (_registeredCoordinator is not null && _registeredId.IsValid)
        {
            _registeredCoordinator.Remove(_registeredId);
            _registeredCoordinator = null;
            _registeredId = ComponentId.None;
        }
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId != SelectSlotId || Disabled || _scope.GroupDisabled)
        {
            return;
        }

        RadioGroupCoordinator<TValue>? coord = _scope.Coordinator;
        if (coord is null)
        {
            return;
        }

        if (e.Kind == UiEventKind.Click)
        {
            coord.SelectValue(Value);
            return;
        }

        if (e.Kind == UiEventKind.KeyDown)
        {
            KeyCode key = (KeyCode)e.KeyCode;
            if (key is KeyCode.Space or KeyCode.Enter)
            {
                coord.SelectValue(Value);
                return;
            }

            if (key == KeyCode.Home)
            {
                coord.NavigateEdge(last: false);
                return;
            }

            if (key == KeyCode.End)
            {
                coord.NavigateEdge(last: true);
                return;
            }

            if (_scope.Orientation == Orientation.Horizontal)
            {
                int rightDelta = _scope.IsRtl ? -1 : +1;
                if (key == KeyCode.Right || key == KeyCode.Down)
                {
                    coord.NavigateByDelta(rightDelta);
                }
                else if (key == KeyCode.Left || key == KeyCode.Up)
                {
                    coord.NavigateByDelta(-rightDelta);
                }
            }
            else
            {
                if (key == KeyCode.Down || key == KeyCode.Right)
                {
                    coord.NavigateByDelta(+1);
                }
                else if (key == KeyCode.Up || key == KeyCode.Left)
                {
                    coord.NavigateByDelta(-1);
                }
            }
        }
    }
}
