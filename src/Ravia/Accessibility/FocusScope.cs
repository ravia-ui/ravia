namespace Ravia;

/// <summary>Behavior flags attached to a <see cref="FocusScope"/> container node.</summary>
[Flags]
public enum FocusScopeMode : byte
{
    /// <summary>No special focus scope behavior.</summary>
    None = 0,

    /// <summary>Confines <c>Tab</c> / <c>Shift+Tab</c> strictly within this scope's focusable descendants.</summary>
    Trap = 1 << 0,

    /// <summary>Enables 2D geometric arrow-key (<c>Up</c>/<c>Down</c>/<c>Left</c>/<c>Right</c>) focus navigation.</summary>
    Directional2D = 1 << 1,

    /// <summary>Wraps directional navigation around to the opposite edge when no candidate exists ahead.</summary>
    Wrap = 1 << 2,
}

/// <summary>Cardinal 2D directional focus step direction.</summary>
public enum FocusDirection : byte
{
    /// <summary>Move focus toward visually higher candidates (-Y).</summary>
    Up = 0,

    /// <summary>Move focus toward visually lower candidates (+Y).</summary>
    Down = 1,

    /// <summary>Move focus toward visually left candidates (-X).</summary>
    Left = 2,

    /// <summary>Move focus toward visually right candidates (+X).</summary>
    Right = 3,
}

public abstract partial class RaviaComponent
{
    /// <summary>Internal host bridge accessor for zero-reflection Lane D2 accessibility and predictive-back helpers.</summary>
    internal IComponentHost? HostInternal => _host;
}

/// <summary>
/// Portable zero-compiler-edit <c>&lt;FocusScope&gt;</c> component emitting a concrete container
/// <see cref="ElementNode"/> annotated with <see cref="FocusScopeMode"/> for 2D directional arrow-key
/// navigation (<see cref="Directional2D"/>, <see cref="Wrap"/>) and/or inline <c>Tab</c> focus trapping (<see cref="Trap"/>).
/// </summary>
public sealed class FocusScope : RaviaComponent
{
    /// <summary>Enables 2D spatial arrow-key focus navigation across focusable descendants.</summary>
    [Parameter]
    public bool Directional2D { get; set; }

    /// <summary>Confines <c>Tab</c> / <c>Shift+Tab</c> focus traversal strictly inside this container.</summary>
    [Parameter]
    public bool Trap { get; set; }

    /// <summary>Wraps 2D directional focus traversal when reaching the boundary of the scope.</summary>
    [Parameter]
    public bool Wrap { get; set; }

    /// <summary>Optional compiled Tailwind / style override applied to the scope's container box.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional accessible name for assistive technology.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional test identifier.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional accessibility v2 state flags.</summary>
    [Parameter]
    public AccessibilityStates States { get; set; }

    /// <summary>Descendant content hosted inside this focus scope.</summary>
    [Parameter]
    public RenderFragment? ChildContent { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style style = new Style { Direction = FlexDirection.Column };
        StyleOverride styleOverride = Style;
        styleOverride.ApplyTo(ref style);
        uint nodeIdx = b.OpenBox(in style, selfId.Value, stableKey: 1u);
        if (nodeIdx != ElementNode.NoneIndex)
        {
            RaviaStyleMerge.ApplyNodeEffects(ref b, nodeIdx, in styleOverride);
            RaviaStyleMerge.ApplyNodeFx(ref b, nodeIdx, in styleOverride);
            RaviaStyleMerge.ApplyNodeLayout(ref b, nodeIdx, in styleOverride);
            FocusScopeMode mode = FocusScopeMode.None;
            if (Trap)
            {
                mode |= FocusScopeMode.Trap;
            }

            if (Directional2D)
            {
                mode |= FocusScopeMode.Directional2D;
            }

            if (Wrap)
            {
                mode |= FocusScopeMode.Wrap;
            }

            if (mode != FocusScopeMode.None)
            {
                b.SetFocusScope(nodeIdx, selfId.Value, 1u, mode);
            }

            if (!string.IsNullOrEmpty(AriaLabel))
            {
                b.SetAccessibilityLabel(nodeIdx, selfId.Value, 1u, AriaLabel);
            }

            if (!string.IsNullOrEmpty(TestId))
            {
                b.SetTestId(nodeIdx, selfId.Value, 1u, TestId);
            }

            if (States != AccessibilityStates.None)
            {
                b.SetAccessibilityState(nodeIdx, selfId.Value, 1u, States);
            }
        }

        if (ChildContent is { HasValue: true } content)
        {
            content.Invoke(ref b);
        }

        b.CloseBox();
    }
}

/// <summary>
/// Portable zero-compiler-edit <c>&lt;SemanticBox&gt;</c> component emitting a concrete container
/// <see cref="ElementNode"/> annotated with Accessibility v2 <see cref="Role"/> (<see cref="AccessibilityRole.Heading"/>,
/// <see cref="AccessibilityRole.Link"/>, <see cref="AccessibilityRole.Table"/>, <see cref="AccessibilityRole.TableRow"/>,
/// <see cref="AccessibilityRole.TableCell"/>, <see cref="AccessibilityRole.Dialog"/>), <see cref="States"/>,
/// <see cref="HeadingLevel"/>, and <see cref="TableCellInfo"/>.
/// </summary>
public sealed class SemanticBox : RaviaComponent
{
    private const ushort ClickSlot = 1;

    /// <summary>Semantic accessibility role for this container or leaf (defaults to <see cref="AccessibilityRole.Group"/>).</summary>
    [Parameter]
    public AccessibilityRole Role { get; set; } = AccessibilityRole.Group;

    /// <summary>Heading level (<c>1..6</c>) when <see cref="Role"/> is <see cref="AccessibilityRole.Heading"/>.</summary>
    [Parameter]
    public byte HeadingLevel { get; set; }

    /// <summary>Bitmask of semantic accessibility v2 states.</summary>
    [Parameter]
    public AccessibilityStates States { get; set; }

    /// <summary>Optional table/cell coordinate metadata for <see cref="AccessibilityRole.Table"/> / <see cref="AccessibilityRole.TableCell"/>.</summary>
    [Parameter]
    public AccessibilityTableCellInfo TableCellInfo { get; set; }

    /// <summary>When <c>true</c>, attaches <see cref="TableCellInfo"/> to this node.</summary>
    [Parameter]
    public bool HasTableCellInfo { get; set; }

    /// <summary>Optional accessible name override.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit accessibility value string.</summary>
    [Parameter]
    public string? Value { get; set; }

    /// <summary>Optional test identifier.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compiled Tailwind / style override.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional click callback (e.g., for interactive <see cref="AccessibilityRole.Link"/> nodes).</summary>
    [Parameter]
    public Action? OnClick { get; set; }

    /// <summary>Descendant content inside this semantic box.</summary>
    [Parameter]
    public RenderFragment? ChildContent { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        bool disabled = (States & AccessibilityStates.Disabled) != 0;
        bool clickable = OnClick is not null && !disabled;
        InteractionFlags interaction = clickable
            ? InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.Hoverable
            : InteractionFlags.None;
        ushort eventSlot = clickable ? ClickSlot : ElementNode.NoEventSlot;

        Style style = new Style { Direction = FlexDirection.Column };
        StyleOverride styleOverride = Style;
        styleOverride.ApplyTo(ref style);
        uint nodeIdx = b.OpenBox(in style, selfId.Value, stableKey: 1u, interaction: interaction, eventSlotId: eventSlot);
        if (nodeIdx != ElementNode.NoneIndex)
        {
            RaviaStyleMerge.ApplyNodeEffects(ref b, nodeIdx, in styleOverride);
            RaviaStyleMerge.ApplyNodeFx(ref b, nodeIdx, in styleOverride);
            RaviaStyleMerge.ApplyNodeLayout(ref b, nodeIdx, in styleOverride);
            b.SetAccessibilityRole(nodeIdx, selfId.Value, 1u, Role);
            if (States != AccessibilityStates.None || HeadingLevel != 0)
            {
                b.SetAccessibilityState(nodeIdx, selfId.Value, 1u, States, HeadingLevel);
            }

            if (HasTableCellInfo || Role is AccessibilityRole.Table or AccessibilityRole.TableCell)
            {
                AccessibilityTableCellInfo cellInfo = TableCellInfo;
                if (HasTableCellInfo ||
                    cellInfo.RowCount > 0 ||
                    cellInfo.ColumnCount > 0 ||
                    cellInfo.RowIndex > 0 ||
                    cellInfo.ColumnIndex > 0 ||
                    cellInfo.IsHeader)
                {
                    b.SetAccessibilityTableInfo(nodeIdx, selfId.Value, 1u, in cellInfo);
                }
            }

            if (!string.IsNullOrEmpty(AriaLabel))
            {
                b.SetAccessibilityLabel(nodeIdx, selfId.Value, 1u, AriaLabel);
            }

            if (!string.IsNullOrEmpty(Value))
            {
                // Encode directly into a bounded stack buffer (truncating cleanly at a UTF-8 rune boundary
                // for values > 256 bytes) so SemanticBox.Render stays strictly 0 B GC for arbitrary strings.
                Span<byte> stackBuf = stackalloc byte[256];
                _ = System.Text.Unicode.Utf8.FromUtf16(
                    Value.AsSpan(),
                    stackBuf,
                    out _,
                    out int written,
                    replaceInvalidSequences: true,
                    isFinalBlock: true);
                if (written > 0)
                {
                    b.SetAccessibilityValue(nodeIdx, selfId.Value, 1u, stackBuf[..written]);
                }
            }

            if (!string.IsNullOrEmpty(TestId))
            {
                b.SetTestId(nodeIdx, selfId.Value, 1u, TestId);
            }
        }

        if (ChildContent is { HasValue: true } content)
        {
            content.Invoke(ref b);
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == ClickSlot &&
            (States & AccessibilityStates.Disabled) == 0 &&
            e.Kind == UiEventKind.Click)
        {
            OnClick?.Invoke();
        }
    }
}

/// <summary>
/// Registration helper attaching an <see cref="IPredictiveBackHandler"/> to a mounted <see cref="RaviaComponent"/>.
/// Handlers persist across memoized/clean frames and auto-clean on component unmount or explicit disposal.
/// </summary>
public static class RaviaPredictiveBack
{
    /// <summary>
    /// Registers <paramref name="handler"/> owned by <paramref name="owner"/>. Disposing the returned
    /// handle unregisters immediately; otherwise it is automatically unregistered when <paramref name="owner"/> unmounts.
    /// </summary>
    public static IDisposable Register(RaviaComponent owner, IPredictiveBackHandler handler)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(handler);
        IComponentHost? host = owner.HostInternal;
        if (host is null || !owner.Id.IsValid)
        {
            return NoOpRegistration.Instance;
        }

        int regId = host.AccessibilityMetadata.RegisterPredictiveBack(owner.Id, handler);
        return new RegistrationHandle(host.AccessibilityMetadata, regId);
    }

    private sealed class RegistrationHandle(AccessibilityMetadataTable table, int registrationId) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                table.UnregisterPredictiveBack(registrationId);
            }
        }
    }

    private sealed class NoOpRegistration : IDisposable
    {
        internal static readonly NoOpRegistration Instance = new();
        public void Dispose() { }
    }
}
