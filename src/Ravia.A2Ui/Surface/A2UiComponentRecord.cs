namespace Ravia.A2Ui;

/// <summary>Live-region announcement mode from A2UI v1.0 <c>@accessibility.live</c>.</summary>
public enum A2UiAccessibilityLive : byte
{
    /// <summary>Not a live region.</summary>
    Off = 0,

    /// <summary>Polite status announcement (projected onto <see cref="AccessibilityRole.Status"/>).</summary>
    Polite = 1,

    /// <summary>Assertive status announcement (projected onto <see cref="AccessibilityRole.Status"/>).</summary>
    Assertive = 2,
}

/// <summary>
/// A2UI v1.0 component-level <c>@accessibility</c> attributes.
/// </summary>
public readonly struct A2UiAccessibility
{
    /// <summary>Optional accessible name (<c>label</c>).</summary>
    public readonly A2UiDynamicValue Label;

    /// <summary>Optional accessible description (<c>description</c>).</summary>
    public readonly A2UiDynamicValue Description;

    /// <summary>Live-region mode (<c>live</c>).</summary>
    public readonly A2UiAccessibilityLive Live;

    /// <summary>Whether the component requested <c>hidden: true</c>.</summary>
    public readonly bool Hidden;

    /// <summary>Creates an <see cref="A2UiAccessibility"/> descriptor.</summary>
    public A2UiAccessibility(
        A2UiDynamicValue label,
        A2UiDynamicValue description,
        A2UiAccessibilityLive live = A2UiAccessibilityLive.Off,
        bool hidden = false)
    {
        Label = label;
        Description = description;
        Live = live;
        Hidden = hidden;
    }

    /// <summary>True when any accessibility attribute is configured.</summary>
    public bool HasAny => !Label.IsUnset || !Description.IsUnset || Live != A2UiAccessibilityLive.Off || Hidden;
}

/// <summary>Fast-path discriminator for the 18 built-in A2UI v1.0 Basic Catalog components.</summary>
public enum A2UiBasicComponentKind : byte
{
    /// <summary>Custom catalog component rendered via <see cref="IA2UiComponentBinder"/>.</summary>
    Custom = 0,

    /// <summary>Basic Catalog <c>Row</c>.</summary>
    Row = 1,

    /// <summary>Basic Catalog <c>Column</c>.</summary>
    Column = 2,

    /// <summary>Basic Catalog <c>List</c>.</summary>
    List = 3,

    /// <summary>Basic Catalog <c>Card</c>.</summary>
    Card = 4,

    /// <summary>Basic Catalog <c>Tabs</c>.</summary>
    Tabs = 5,

    /// <summary>Basic Catalog <c>Modal</c>.</summary>
    Modal = 6,

    /// <summary>Basic Catalog <c>Divider</c>.</summary>
    Divider = 7,

    /// <summary>Basic Catalog <c>Text</c>.</summary>
    Text = 8,

    /// <summary>Basic Catalog <c>Image</c>.</summary>
    Image = 9,

    /// <summary>Basic Catalog <c>Icon</c>.</summary>
    Icon = 10,

    /// <summary>Basic Catalog <c>Video</c>.</summary>
    Video = 11,

    /// <summary>Basic Catalog <c>AudioPlayer</c>.</summary>
    AudioPlayer = 12,

    /// <summary>Basic Catalog <c>Button</c>.</summary>
    Button = 13,

    /// <summary>Basic Catalog <c>TextField</c>.</summary>
    TextField = 14,

    /// <summary>Basic Catalog <c>CheckBox</c>.</summary>
    CheckBox = 15,

    /// <summary>Basic Catalog <c>ChoicePicker</c>.</summary>
    ChoicePicker = 16,

    /// <summary>Basic Catalog <c>Slider</c>.</summary>
    Slider = 17,

    /// <summary>Basic Catalog <c>DateTimeInput</c>.</summary>
    DateTimeInput = 18,
}

/// <summary>
/// Flat indexed record stored per component in <see cref="A2UiSurfaceState"/>.
/// Holds ingestion-time parsed reference-type <see cref="IA2UiParsedProps"/> (zero per-render boxing).
/// </summary>
public sealed class A2UiComponentRecord
{
    /// <summary>Creates an <see cref="A2UiComponentRecord"/>.</summary>
    public A2UiComponentRecord(
        int slotIndex,
        string id,
        string catalogId,
        string componentType,
        A2UiBasicComponentKind basicKind,
        IA2UiComponentBinder? binder,
        IA2UiParsedProps props,
        float? weight,
        A2UiAccessibility accessibility,
        A2UiCheckRule[]? checks,
        uint version)
    {
        SlotIndex = slotIndex;
        Id = id;
        CatalogId = catalogId;
        ComponentType = componentType;
        BasicKind = basicKind;
        Binder = binder;
        Props = props;
        Weight = weight;
        Accessibility = accessibility;
        Checks = checks;
        Version = version;
    }

    /// <summary>Zero-based flat slot index inside <see cref="A2UiSurfaceState"/>.</summary>
    public int SlotIndex { get; }

    /// <summary>Component identifier unique within the surface.</summary>
    public string Id { get; }

    /// <summary>Effective catalog URI (from component <c>@catalogId</c> or surface default <c>catalogId</c>).</summary>
    public string CatalogId { get; }

    /// <summary>Wire component type name.</summary>
    public string ComponentType { get; }

    /// <summary>Basic Catalog kind discriminator (or <see cref="A2UiBasicComponentKind.Custom"/>).</summary>
    public A2UiBasicComponentKind BasicKind { get; }

    /// <summary>Resolved component binder (null only if component type was unknown to the catalog).</summary>
    public IA2UiComponentBinder? Binder { get; }

    /// <summary>Ingestion-time parsed strongly typed properties.</summary>
    public IA2UiParsedProps Props { get; }

    /// <summary>Optional flex layout weight (<c>@weight</c> or <c>weight</c>).</summary>
    public float? Weight { get; }

    /// <summary>Component <c>@accessibility</c> attributes.</summary>
    public A2UiAccessibility Accessibility { get; }

    /// <summary>Component <c>@checks</c> validation rules.</summary>
    public A2UiCheckRule[]? Checks { get; }

    /// <summary>Monotonic component revision bumped whenever this ID is upserted.</summary>
    public uint Version { get; }
}
