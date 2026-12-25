namespace Ravia.Controls;

/// <summary>Presentation of a <see cref="ColorPicker"/>.</summary>
public enum ColorPickerVariant : byte
{
    /// <summary>Saturation/value square, hue and alpha strips and inputs rendered inline.</summary>
    Inline = 0,

    /// <summary>A swatch + hex trigger that opens the inline picker in an anchored popover.</summary>
    Compact = 1,
}

/// <summary>
/// HSV color picker: a saturation/value square (GPU gradients, no per-pixel CPU work), a hue strip, an optional
/// alpha strip over a checkerboard, a hex input, optional RGB inputs and swatches. <see cref="Value"/> is a byte-exact
/// <see cref="RgbaColor"/>; HSV is kept internally only to preserve hue/saturation across greys and blacks.
/// </summary>
/// <remarks>
/// Color axes are physical and never mirror under RTL (saturation grows rightward, value upward, hue rightward).
/// Keyboard: square ←/→ saturation, ↑/↓ value (1 %, <c>Shift</c> 10 %); strips ±1° / ±1 % (<c>Shift</c> ×10);
/// <c>Home</c>/<c>End</c>. Each surface is an <see cref="AccessibilityRole.Slider"/>. 0 B steady-state GC.
/// </remarks>
[RaviaStyleTarget("ColorPicker")]
public sealed partial class ColorPicker : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.ColorPicker;

    private const uint SvKey = 0x4350_5356u; // 'CPSV'
    private const uint HueKey = 0x4350_4855u; // 'CPHU'
    private const uint AlphaKey = 0x4350_414Cu; // 'CPAL'
    private const uint HexKey = 0x4350_4858u; // 'CPHX'
    private const uint RgbKeyBase = 0x4350_5200u; // 'CPR\0' + channel
    private const uint SwatchKeyBase = 0x4350_5700u; // 'CPW\0' + index
    private const uint TriggerKey = 0x4350_5452u; // 'CPTR'
    private const uint PortalKey = 0x4350_504Fu; // 'CPPO'
    private const uint BodyKey = 0x4350_4244u; // 'CPBD'
    private const ushort SvSlotId = 1;
    private const ushort HueSlotId = 2;
    private const ushort AlphaSlotId = 3;
    private const ushort HexSlotId = 4;
    private const ushort SwatchSlotId = 5;
    private const ushort RgbSlotId = 6;
    private const ushort TriggerSlotId = 7;
    private const ushort CloseSlotId = 8;
    private const int MaxSwatches = 64;

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private float _h;
    private float _s;
    private float _v;
    private byte _a = 255;
    private RgbaColor _synced;
    private bool _hasSynced;
    private ushort _dragSlot;
    private bool _dragChanged;
    private bool _hexEditing;
    private int _rgbEditingMask;
    private bool _open;
    private uint _svHint;
    private uint _hueHint;
    private uint _alphaHint;

    /// <summary>Current color (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public RgbaColor Value { get; set; } = new(0x25, 0x63, 0xEB);

    /// <summary>Zero-GC callback invoked on every live color change (drag, key, input, swatch).</summary>
    [Parameter]
    public RaviaCallback<RgbaColor> ValueChanged { get; set; }

    /// <summary>Zero-GC callback invoked once a change is committed (pointer release, key step, hex submit, swatch click).</summary>
    [Parameter]
    public RaviaCallback<RgbaColor> OnValueCommitted { get; set; }

    /// <summary>Inline or compact (popover) presentation (default <see cref="ColorPickerVariant.Inline"/>).</summary>
    [Parameter]
    public ColorPickerVariant Variant { get; set; }

    /// <summary>When <c>true</c> (default), shows the alpha strip and formats hex as <c>#RRGGBBAA</c>.</summary>
    [Parameter]
    public bool ShowAlpha { get; set; } = true;

    /// <summary>When <c>true</c> (default), shows the editable hex input.</summary>
    [Parameter]
    public bool ShowHexInput { get; set; } = true;

    /// <summary>When <c>true</c>, shows editable R/G/B byte inputs.</summary>
    [Parameter]
    public bool ShowRgbInputs { get; set; }

    /// <summary>Optional preset swatches (up to 64 are rendered).</summary>
    [Parameter]
    public IReadOnlyList<RgbaColor>? Swatches { get; set; }

    /// <summary>When <c>true</c>, the picker is visible but not interactive.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional accessibility label (prefixes the surface labels; default <c>"Color"</c>).</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>ColorPicker.variant</c> rules (distinct from domain <see cref="Variant"/>).</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>True while the compact popover is open.</summary>
    public bool IsOpen => _open;

    /// <summary>Current hue in degrees (preserved while saturation or value is zero).</summary>
    public float CurrentHue => _h;

    /// <summary>Current saturation (<c>0–1</c>).</summary>
    public float CurrentSaturation => _s;

    /// <summary>Current value/brightness (<c>0–1</c>).</summary>
    public float CurrentBrightness => _v;

    /// <summary>Opens the compact popover (no-op for <see cref="ColorPickerVariant.Inline"/>).</summary>
    public void Open()
    {
        if (Variant == ColorPickerVariant.Compact && !Disabled && !_open)
        {
            _open = true;
            StateHasChanged();
        }
    }

    /// <summary>Closes the compact popover.</summary>
    public void Close()
    {
        if (_open)
        {
            _open = false;
            StateHasChanged();
        }
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (Disabled && _open)
        {
            _open = false;
        }

        if (_hasSynced && Value == _synced)
        {
            return;
        }

        _hasSynced = true;
        _synced = Value;
        Value.ToHsv(out float h, out float s, out float v);
        if (v > 0f)
        {
            if (s > 0f)
            {
                _h = h;
            }

            _s = s;
        }

        _v = v;
        _a = Value.A;
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        if (Variant == ColorPickerVariant.Compact)
        {
            RenderCompact(ref b, selfId);
            return;
        }

        RenderBody(ref b, selfId, inPopover: false);
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == CloseSlotId)
        {
            if (e.Kind == UiEventKind.Close)
            {
                Close();
            }

            return;
        }

        if (Disabled)
        {
            return;
        }

        switch (slotId)
        {
            case SvSlotId:
            case HueSlotId:
            case AlphaSlotId:
                HandleSurfaceEvent((ushort)slotId, in e);
                break;
            case HexSlotId:
                HandleHexEvent(in e);
                break;
            case RgbSlotId:
                HandleRgbEvent(in e);
                break;
            case SwatchSlotId:
                if (e.Kind == UiEventKind.Click)
                {
                    int index = (int)(e.StableKey - SwatchKeyBase);
                    IReadOnlyList<RgbaColor>? list = Swatches;
                    if (list is not null && (uint)index < (uint)list.Count)
                    {
                        SetFromRgba(list[index], commit: true);
                    }
                }

                break;
            case TriggerSlotId:
                if (e.Kind == UiEventKind.Click)
                {
                    _open = !_open;
                    StateHasChanged();
                }
                else if (e.Kind == UiEventKind.KeyDown && (KeyCode)e.KeyCode == KeyCode.Down && !_open)
                {
                    Open();
                }

                break;
        }
    }

    private void HandleSurfaceEvent(ushort slot, in UiEvent e)
    {
        switch (e.Kind)
        {
            case UiEventKind.PointerDown:
                _dragSlot = slot;
                _dragChanged = false;
                UpdateFromPointer(slot, e.PointerX, e.PointerY);
                break;
            case UiEventKind.PointerMove:
                if (_dragSlot == slot)
                {
                    UpdateFromPointer(slot, e.PointerX, e.PointerY);
                }

                break;
            case UiEventKind.PointerUp:
                if (_dragSlot == slot)
                {
                    UpdateFromPointer(slot, e.PointerX, e.PointerY);
                    _dragSlot = 0;
                    if (_dragChanged)
                    {
                        _dragChanged = false;
                        OnValueCommitted.Invoke(Value);
                    }
                }

                break;
            case UiEventKind.PointerCancel:
                _dragSlot = 0;
                _dragChanged = false;
                break;
            case UiEventKind.KeyDown:
                HandleSurfaceKey(slot, (KeyCode)e.KeyCode, e.ModifierFlags);
                break;
        }
    }

    private void UpdateFromPointer(ushort slot, float x, float y)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y))
        {
            return;
        }

        LayoutBox box;
        bool ok = slot switch
        {
            SvSlotId => TryGetActiveLayoutBox(SvKey, ref _svHint, out box),
            HueSlotId => TryGetActiveLayoutBox(HueKey, ref _hueHint, out box),
            _ => TryGetActiveLayoutBox(AlphaKey, ref _alphaHint, out box),
        };
        if (!ok || box.Width <= 1f)
        {
            return;
        }

        float fx = Math.Clamp((x - box.X) / box.Width, 0f, 1f);
        if (slot == SvSlotId)
        {
            float fy = box.Height > 1f ? Math.Clamp((y - box.Y) / box.Height, 0f, 1f) : 0f;
            Apply(_h, fx, 1f - fy, _a, commit: false);
        }
        else if (slot == HueSlotId)
        {
            Apply(fx * 360f >= 360f ? 359.999f : fx * 360f, _s, _v, _a, commit: false);
        }
        else
        {
            Apply(_h, _s, _v, (byte)MathF.Round(fx * 255f), commit: false);
        }
    }

    private void HandleSurfaceKey(ushort slot, KeyCode key, KeyModifiers mods)
    {
        bool shift = (mods & KeyModifiers.Shift) != 0;
        float unit = shift ? 0.10f : 0.01f;
        if (slot == SvSlotId)
        {
            float s = _s;
            float v = _v;
            switch (key)
            {
                case KeyCode.Right: s += unit; break;
                case KeyCode.Left: s -= unit; break;
                case KeyCode.Up: v += unit; break;
                case KeyCode.Down: v -= unit; break;
                case KeyCode.Home: s = 0f; break;
                case KeyCode.End: s = 1f; break;
                default: return;
            }

            Apply(_h, RoundUnit(s), RoundUnit(v), _a, commit: true);
            return;
        }

        if (slot == HueSlotId)
        {
            float step = shift ? 10f : 1f;
            float h = _h;
            switch (key)
            {
                case KeyCode.Right:
                case KeyCode.Up: h += step; break;
                case KeyCode.Left:
                case KeyCode.Down: h -= step; break;
                case KeyCode.Home: h = 0f; break;
                case KeyCode.End: h = 359f; break;
                default: return;
            }

            Apply(Math.Clamp(MathF.Round(h), 0f, 359f), _s, _v, _a, commit: true);
            return;
        }

        float alpha = _a / 255f;
        switch (key)
        {
            case KeyCode.Right:
            case KeyCode.Up: alpha += unit; break;
            case KeyCode.Left:
            case KeyCode.Down: alpha -= unit; break;
            case KeyCode.Home: alpha = 0f; break;
            case KeyCode.End: alpha = 1f; break;
            default: return;
        }

        Apply(_h, _s, _v, (byte)MathF.Round(Math.Clamp(alpha, 0f, 1f) * 255f), commit: true);
    }

    private static float RoundUnit(float value) => Math.Clamp(MathF.Round(value * 100f) / 100f, 0f, 1f);

    private void HandleHexEvent(in UiEvent e)
    {
        switch (e.Kind)
        {
            case UiEventKind.Input:
                _hexEditing = true;
                break;
            case UiEventKind.Submit:
            case UiEventKind.Blur:
            case UiEventKind.Change:
                _hexEditing = false;
                if (TryGetInputUtf8(HexKey, out ReadOnlySpan<byte> utf8) && RgbaColor.TryParseHex(utf8, out RgbaColor parsed))
                {
                    RgbaColor next = ShowAlpha ? parsed : parsed with { A = _a };
                    if (next != Value)
                    {
                        SetFromRgba(next, commit: true);
                    }
                }

                SyncHexBuffer();
                StateHasChanged();
                break;
        }
    }

    private void HandleRgbEvent(in UiEvent e)
    {
        int channel = (int)(e.StableKey - RgbKeyBase);
        if ((uint)channel > 2u)
        {
            return;
        }

        switch (e.Kind)
        {
            case UiEventKind.Input:
                _rgbEditingMask |= 1 << channel;
                break;
            case UiEventKind.Submit:
            case UiEventKind.Blur:
            case UiEventKind.Change:
                _rgbEditingMask &= ~(1 << channel);
                if (TryGetInputUtf8(RgbKeyBase + (uint)channel, out ReadOnlySpan<byte> utf8) && TryParseByte(utf8, out byte value))
                {
                    RgbaColor c = Value;
                    c = channel switch
                    {
                        0 => c with { R = value },
                        1 => c with { G = value },
                        _ => c with { B = value },
                    };
                    if (c != Value)
                    {
                        SetFromRgba(c, commit: true);
                    }
                }

                SyncRgbBuffer(channel);
                StateHasChanged();
                break;
        }
    }

    private static bool TryParseByte(ReadOnlySpan<byte> utf8, out byte value)
    {
        value = 0;
        int acc = 0;
        int digits = 0;
        for (int i = 0; i < utf8.Length; i++)
        {
            byte c = utf8[i];
            if (c is (byte)' ' or (byte)'\t')
            {
                continue;
            }

            if (c < (byte)'0' || c > (byte)'9' || ++digits > 3)
            {
                return false;
            }

            acc = (acc * 10) + (c - '0');
        }

        if (digits == 0 || acc > 255)
        {
            return false;
        }

        value = (byte)acc;
        return true;
    }

    private void SyncHexBuffer()
    {
        Span<byte> buf = stackalloc byte[9];
        int len = Value.FormatHex(buf, ShowAlpha);
        _ = SetInputUtf8(HexKey, buf[..len]);
    }

    private void SyncRgbBuffer(int channel)
    {
        Span<byte> buf = stackalloc byte[3];
        int len = FormatByte(channel == 0 ? Value.R : channel == 1 ? Value.G : Value.B, buf);
        _ = SetInputUtf8(RgbKeyBase + (uint)channel, buf[..len]);
    }

    private static int FormatByte(byte value, Span<byte> dest)
    {
        if (value >= 100)
        {
            dest[0] = (byte)('0' + (value / 100));
            dest[1] = (byte)('0' + (value / 10 % 10));
            dest[2] = (byte)('0' + (value % 10));
            return 3;
        }

        if (value >= 10)
        {
            dest[0] = (byte)('0' + (value / 10));
            dest[1] = (byte)('0' + (value % 10));
            return 2;
        }

        dest[0] = (byte)('0' + value);
        return 1;
    }

    private void SetFromRgba(RgbaColor color, bool commit)
    {
        color.ToHsv(out float h, out float s, out float v);
        if (v > 0f)
        {
            if (s > 0f)
            {
                _h = h;
            }

            _s = s;
        }

        _v = v;
        _a = color.A;
        Publish(color, commit);
    }

    private void Apply(float h, float s, float v, byte a, bool commit)
    {
        _h = h;
        _s = s;
        _v = v;
        _a = a;
        Publish(RgbaColor.FromHsv(h, s, v, a), commit);
    }

    private void Publish(RgbaColor color, bool commit)
    {
        _synced = color;
        _hasSynced = true;
        if (color != Value)
        {
            Value = color;
            if (_dragSlot != 0)
            {
                _dragChanged = true;
            }

            ValueChanged.Invoke(color);
        }

        if (commit)
        {
            OnValueCommitted.Invoke(color);
        }

        StateHasChanged();
    }
}
