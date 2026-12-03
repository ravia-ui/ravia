namespace Ravia;

/// <summary>
/// Zero-GC value-type specification describing the single pooled native mobile <c>&lt;TextInput&gt;</c>
/// overlay (<c>UITextField</c> on iOS, <c>EditText</c> on Android) positioned over the focused
/// Flexbox <see cref="LayoutBox"/>.
/// </summary>
public readonly struct NativeTextInputOverlaySpec : IEquatable<NativeTextInputOverlaySpec>
{
    /// <summary>True when a non-read-only, visible, unoccluded <c>&lt;TextInput&gt;</c> should host the pooled native overlay.</summary>
    public readonly bool IsActive;

    /// <summary>Owning component identifier of the focused <c>&lt;TextInput&gt;</c>.</summary>
    public readonly uint ComponentId;

    /// <summary>Stable key of the focused <c>&lt;TextInput&gt;</c>.</summary>
    public readonly uint StableKey;

    /// <summary>Clipped view-local logical X coordinate of the editable text box.</summary>
    public readonly float X;

    /// <summary>Clipped view-local logical Y coordinate of the editable text box.</summary>
    public readonly float Y;

    /// <summary>Clipped view-local logical width of the editable text box.</summary>
    public readonly float Width;

    /// <summary>Clipped view-local logical height of the editable text box.</summary>
    public readonly float Height;

    /// <summary>Logical font size in points.</summary>
    public readonly float FontSize;

    /// <summary>CSS font weight (e.g., 400 regular, 600 semibold).</summary>
    public readonly ushort FontWeight;

    /// <summary>True when the focused <c>&lt;TextInput&gt;</c> masks input as a password field.</summary>
    public readonly bool IsPassword;

    /// <summary>True when the focused <c>&lt;TextInput&gt;</c> is read-only (never activates native editing overlay).</summary>
    public readonly bool IsReadOnly;

    /// <summary>True when the focused control is a multi-line <c>&lt;TextArea&gt;</c> preserving newline characters.</summary>
    public readonly bool IsMultiline;

    /// <summary>Semantic OS autofill and soft-keyboard hint for this <c>&lt;TextInput&gt;</c>.</summary>
    public readonly AutofillContentType AutofillContentType;

    /// <summary>Selection start offset in UTF-16 code units.</summary>
    public readonly int SelectionStartUtf16;

    /// <summary>Selection length in UTF-16 code units.</summary>
    public readonly int SelectionLengthUtf16;

    /// <summary>Monotonic revision bumped whenever the managed UTF-8 text buffer changes.</summary>
    public readonly uint TextRevision;

    /// <summary>Resolved foreground text RGBA color from the active <see cref="ThemePalette"/> (ensures Dark Mode legibility).</summary>
    public readonly ThemeColorRgba TextColor;

    /// <summary>Resolved placeholder RGBA color from the active <see cref="ThemePalette"/>.</summary>
    public readonly ThemeColorRgba PlaceholderColor;

    /// <summary>Creates an active <see cref="NativeTextInputOverlaySpec"/>.</summary>
    public NativeTextInputOverlaySpec(
        bool isActive,
        uint componentId,
        uint stableKey,
        float x,
        float y,
        float width,
        float height,
        float fontSize,
        ushort fontWeight,
        bool isPassword,
        bool isReadOnly,
        int selectionStartUtf16,
        int selectionLengthUtf16,
        uint textRevision,
        ThemeColorRgba textColor,
        ThemeColorRgba placeholderColor,
        bool isMultiline = false,
        AutofillContentType autofillContentType = AutofillContentType.None)
    {
        IsActive = isActive;
        ComponentId = componentId;
        StableKey = stableKey;
        X = x;
        Y = y;
        Width = width;
        Height = height;
        FontSize = fontSize;
        FontWeight = fontWeight;
        IsPassword = isPassword;
        IsReadOnly = isReadOnly;
        IsMultiline = isMultiline;
        AutofillContentType = autofillContentType;
        SelectionStartUtf16 = selectionStartUtf16;
        SelectionLengthUtf16 = selectionLengthUtf16;
        TextRevision = textRevision;
        TextColor = textColor;
        PlaceholderColor = placeholderColor;
    }

    /// <summary>Compares visual geometry and typography within <paramref name="epsilon"/> logical points.</summary>
    public bool MatchesTargetAndLayout(in NativeTextInputOverlaySpec other, float epsilon = 0.05f) =>
        IsActive == other.IsActive &&
        ComponentId == other.ComponentId &&
        StableKey == other.StableKey &&
        IsPassword == other.IsPassword &&
        IsReadOnly == other.IsReadOnly &&
        IsMultiline == other.IsMultiline &&
        AutofillContentType == other.AutofillContentType &&
        FontWeight == other.FontWeight &&
        TextRevision == other.TextRevision &&
        SelectionStartUtf16 == other.SelectionStartUtf16 &&
        SelectionLengthUtf16 == other.SelectionLengthUtf16 &&
        TextColor == other.TextColor &&
        PlaceholderColor == other.PlaceholderColor &&
        MathF.Abs(X - other.X) <= epsilon &&
        MathF.Abs(Y - other.Y) <= epsilon &&
        MathF.Abs(Width - other.Width) <= epsilon &&
        MathF.Abs(Height - other.Height) <= epsilon &&
        MathF.Abs(FontSize - other.FontSize) <= epsilon;

    /// <inheritdoc />
    public bool Equals(NativeTextInputOverlaySpec other) => MatchesTargetAndLayout(in other, 0f);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is NativeTextInputOverlaySpec other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(IsActive);
        hc.Add(ComponentId);
        hc.Add(StableKey);
        hc.Add(X);
        hc.Add(Y);
        hc.Add(Width);
        hc.Add(Height);
        hc.Add(FontSize);
        hc.Add(FontWeight);
        hc.Add(IsPassword);
        hc.Add(IsReadOnly);
        hc.Add(IsMultiline);
        hc.Add(AutofillContentType);
        hc.Add(SelectionStartUtf16);
        hc.Add(SelectionLengthUtf16);
        hc.Add(TextRevision);
        hc.Add(TextColor);
        hc.Add(PlaceholderColor);
        return hc.ToHashCode();
    }

    /// <summary>Equality operator.</summary>
    public static bool operator ==(NativeTextInputOverlaySpec left, NativeTextInputOverlaySpec right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(NativeTextInputOverlaySpec left, NativeTextInputOverlaySpec right) => !left.Equals(right);
}
