using Ravia.Three.Components;
using Ravia.Three.SdfText;
using THREE = Ravia.Three;

namespace Ravia.Three.Addons.Components;

/// <summary>
/// Text as an object in the scene (drei <c>&lt;Text&gt;</c>): it moves, turns and scales with its parent, stays sharp up close and
/// is hidden by objects in front of it. The origin is the left end of the first baseline, x to the right and y up.
/// </summary>
/// <remarks>
/// It uses the fonts of the UI. Right-to-left paragraphs are recognised and end at the right side of the widest line. Text
/// has no shadow. Screen readers do not read it; give it an <see cref="Object3DElement.AccessibilityLabel"/> and an
/// <see cref="Object3DElement.OnClick"/> handler to make it a button. Limits: 4,096 UTF-8 bytes and 1,024 glyphs per text.
/// </remarks>
public sealed class Text : Object3DElement, ISdfTextOwner
{
    private readonly SdfTextObject _text;
    private Color? _color;

    /// <summary>Creates the element and its object.</summary>
    public Text() => _text = new SdfTextObject(this);

    /// <summary>The text. A line feed starts a new line.</summary>
    [Parameter]
    public string? Value { get; set; }

    /// <summary>Height of the font's em square in world units (default 1). It must be finite and greater than zero.</summary>
    [Parameter]
    public float FontSize { get; set; } = 1;

    /// <summary>Name of a registered font family; <see langword="null"/> uses the default font.</summary>
    [Parameter]
    public string? FontFamily { get; set; }

    /// <summary>Text colour; <see langword="null"/> leaves the current colour (white by default). Emoji keep their colours.</summary>
    [Parameter]
    public Color? Color { get; set; }

    /// <summary>The object that holds the text (R3F <c>ref.current</c>).</summary>
    public THREE.Object3D Object => _text.Root;

    /// <inheritdoc />
    protected override Object3D? Target => _text.Root;

    /// <inheritdoc />
    private protected override bool IsAccessible => true;

    ITextMetricsProvider? ISdfTextOwner.TextMetrics => TextMetrics;

    /// <summary>The drawn text (tests).</summary>
    internal SdfTextObject Drawn => _text;

    /// <inheritdoc />
    private protected override bool ApplyElementParameters(bool fresh)
    {
        bool changed = _text.Set(Value, FontFamily, FontSize);
        if (Color is { } color && (fresh || !Nullable.Equals(_color, Color)))
        {
            changed |= _text.SetColor(in color);
        }

        _color = Color;
        return changed;
    }

    /// <inheritdoc />
    private protected override void OnStateChanging(ThreeState? previous, ThreeState? next)
    {
        base.OnStateChanging(previous, next);
        _text.Attach(next is { IsDisposed: false } ? next.EnsureTexts() : null);
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        base.OnUnmount();
        _text.Dispose();
    }
}
