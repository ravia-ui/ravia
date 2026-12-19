using System.Diagnostics;
using System.Text;
using Ravia.Bridge;

namespace Ravia.RichText;

/// <summary>
/// Quill-grade declarative WYSIWYG rich-text editor component rendering every block continuously as
/// formatted <c>&lt;RichText&gt;</c> with native behind-text multi-line GPU selection highlights,
/// overlaid caret, cross-block mouse/keyboard selection and editing, active typing marks,
/// Markdown block shortcuts, inline link editing, clipboard copy/cut/paste, mobile soft-keyboard IME,
/// and <c>0 B</c> steady-state render GC.
/// </summary>
public sealed partial class RichTextEditor : RaviaComponent, IMobileTextInputTarget
{
    internal const uint ShortcutScopeKey = 0x6100u;
    internal const uint EditorSurfaceKey = 0x6100u;
    internal const uint EditorBodyKey = 0x6101u;
    internal const uint LinkInputKey = 0x6102u;
    internal const uint EditorScrollKey = 0x6103u;
    internal const uint ToolbarKey = 0x6104u;
    internal const uint LinkBarKey = 0x6105u;
    internal const uint ToolbarKeyBase = 0x6110u;
    internal const uint BlockKeyBase = 0x6200u;
    internal const uint BlockHeadingWrapperKeyBase = 0x6400_0000u;

    internal const ushort EventSlotBlock = 1;
    internal const ushort EventSlotToolbarBold = 2;
    internal const ushort EventSlotToolbarItalic = 3;
    internal const ushort EventSlotToolbarUnderline = 4;
    internal const ushort EventSlotToolbarStrike = 5;
    internal const ushort EventSlotToolbarCode = 6;
    internal const ushort EventSlotToolbarH1 = 7;
    internal const ushort EventSlotToolbarH2 = 8;
    internal const ushort EventSlotToolbarBullet = 9;
    internal const ushort EventSlotToolbarNumbered = 10;
    internal const ushort EventSlotToolbarQuote = 11;
    internal const ushort EventSlotToolbarUndo = 12;
    internal const ushort EventSlotToolbarRedo = 13;
    internal const ushort EventSlotEditorSurface = 14;
    internal const ushort EventSlotToolbarH3 = 15;
    internal const ushort EventSlotToolbarLink = 16;
    internal const ushort EventSlotToolbarClear = 17;
    internal const ushort EventSlotLinkInput = 18;
    internal const ushort EventSlotLinkApply = 19;
    internal const ushort EventSlotLinkRemove = 20;
    internal const ushort EventSlotLinkCancel = 21;

    private const double MultiClickWindowSeconds = 0.40;
    private const float MultiClickMaxDistancePx = 6f;

    private readonly ShortcutMap _shortcuts = new();
    private RichDocument? _ownedDocument;
    private RichDocument? _observedDocument;
    private string? _cachedPlaceholder;
    private byte[] _placeholderUtf8 = [];
    private int _activeBlockIndex;
    private bool _editorFocused;
    private bool _shortcutsInitialized;
    private LayoutBox[] _blockBoxes = [];
    private uint[] _blockNodeIndices = [];
    private RichTextSpan[] _spanScratch = new RichTextSpan[16];
    private bool _usesInternalScroll;
    private uint _scrollNodeHint = ElementNode.NoneIndex;
    private uint _bodyNodeHint = ElementNode.NoneIndex;
    private byte _pendingScrollCaretFrames;

    // Pointer drag & multi-click selection state (0 B GC).
    private bool _isPointerDragging;
    private RichDocumentPosition _dragAnchor;
    private long _lastClickTimestamp;
    private float _lastClickX;
    private float _lastClickY;
    private int _clickStreak;

    // Keyboard vertical navigation preferred X coordinate (logical px, < 0 when unset).
    private float _preferredCaretX = -1f;

    // Quill-style active typing marks at a collapsed caret.
    private bool _hasPendingTypingMarks;
    private RichInlineMarks _pendingTypingMarks;

    // Inline Link editor bar state (triggered by toolbar Link button or Cmd/Ctrl+K).
    private bool _isLinkEditorOpen;
    private string _linkUrlDraft = string.Empty;
    private RichDocumentSelection _linkTargetSelection;
    private bool _syncLinkInputOnNextRender;
    private AccessibilityPreferences _a11y = AccessibilityPreferences.Default;

    // Mobile soft-keyboard IME proxy & keyboard overlap scroll state (0 B steady-state GC).
    private uint _mobileOverlayRevision = 1;
    private int _syncedMobileBlockIndex = -1;
    private bool _syncedMobileIsMultiBlock;
    private int _syncedMobileBlockLengthBytes = -1;
    private ulong _syncedMobileBlockHash;
    private bool _forceMobileProxyResync;
    private bool _hasPrePointerDownSelection;
    private RichDocumentSelection _prePointerDownSelection;
    private float _keyboardOccludedBottom;
    private float _lastObservedKeyboardBottom;
    private float _lastEmittedKeyboardSpacer;
    private uint _lastRenderedDocVersion;
    private IMobileTextInputRegistry? _registeredMobileRegistry;
    private uint _registeredComponentId;

    /// <summary>Creates a <see cref="RichTextEditor"/>.</summary>
    public RichTextEditor()
    {
        InitializeShortcuts();
    }

    /// <summary>Bound <see cref="RichDocument"/> model (an internal empty document is created when omitted).</summary>
    [Parameter]
    public RichDocument? Document { get; set; }

    /// <summary>Built-in formatting toolbar preset (default <see cref="RichTextToolbarMode.Standard"/>).</summary>
    [Parameter]
    public RichTextToolbarMode ToolbarMode { get; set; } = RichTextToolbarMode.Standard;

    /// <summary>Placeholder text displayed when the document is empty.</summary>
    [Parameter]
    public string? Placeholder { get; set; }

    /// <summary>When <c>true</c>, disables editing, shortcuts, and the formatting toolbar.</summary>
    [Parameter]
    public bool ReadOnly { get; set; }

    /// <summary>When <c>true</c>, pressing plain <c>Enter</c> invokes <see cref="OnSubmit"/> (chat/comment mode).</summary>
    [Parameter]
    public bool SubmitOnEnter { get; set; }

    /// <summary>Optional compile-time <c>Class="..."</c> or programmatic style overrides (<c>RAV026</c> compliant).</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional accessible name announced for the rich-text editor surface (defaults to <c>"Rich text editor"</c>).</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional deterministic test identifier attached to the root editor surface (<c>data-testid</c> on Web).</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Zero-GC callback raised whenever the user mutates the bound <see cref="RichDocument"/>.</summary>
    [Parameter]
    public RaviaCallback OnDocumentChanged { get; set; }

    /// <summary>Zero-GC callback raised when <see cref="SubmitOnEnter"/> triggers on plain <c>Enter</c>.</summary>
    [Parameter]
    public RaviaCallback OnSubmit { get; set; }

    /// <summary>Effective non-null <see cref="RichDocument"/> currently edited by this component.</summary>
    public RichDocument EffectiveDocument => Document ?? (_ownedDocument ??= new RichDocument());

    /// <summary>Zero-based index of the active block currently targeted by caret/toolbar commands.</summary>
    public int ActiveBlockIndex => _activeBlockIndex;

    /// <summary>True when the editor surface holds active editing focus and is not <see cref="ReadOnly"/>.</summary>
    public bool IsEditingActiveBlock => _editorFocused && !ReadOnly;

    /// <summary>True while the inline hyperlink URL editor bar is open.</summary>
    public bool IsLinkEditorOpen => _isLinkEditorOpen && !ReadOnly;

    /// <summary>
    /// True when the editor has a constrained height (<c>h-*</c>, <c>h-full</c>, <c>max-h-*</c>, or <c>flex-1</c>)
    /// and hosts its document body inside an internal <c>&lt;ScrollView&gt;</c> beneath the sticky toolbar.
    /// </summary>
    public bool HasInternalScroll => _usesInternalScroll;

    /// <summary>
    /// Active inline marks that will be applied to newly typed text at a collapsed caret (Quill typing marks).
    /// </summary>
    public RichInlineMarks ActiveTypingMarks
    {
        get
        {
            if (_hasPendingTypingMarks)
            {
                return _pendingTypingMarks;
            }

            RichDocument doc = EffectiveDocument;
            return ResolveMarksAtCaret(doc, doc.Selection.Focus);
        }
    }

    /// <summary>Returns the deterministic stable key assigned to block <paramref name="blockIndex"/>.</summary>
    public static uint GetBlockStableKey(int blockIndex) => BlockKeyBase + (uint)Math.Max(0, blockIndex);

    /// <summary>Returns the deterministic stable key assigned to a built-in toolbar button.</summary>
    public static uint GetToolbarStableKey(ushort eventSlotId) => ToolbarKeyBase + eventSlotId;

    /// <inheritdoc />
    public override bool AcceptsTextInput(uint stableKey) =>
        !ReadOnly && !_isLinkEditorOpen && stableKey is EditorSurfaceKey or EditorBodyKey;

    /// <inheritdoc />
    public override bool HandleTextInput(uint stableKey, ReadOnlySpan<byte> utf8)
    {
        if (ReadOnly || _isLinkEditorOpen || stableKey is not (EditorSurfaceKey or EditorBodyKey) || utf8.IsEmpty)
        {
            return false;
        }

        return HandleEditorTextInput(utf8);
    }

    private bool IsHighContrast => _a11y.PrefersHighContrast || _a11y.InvertColors;

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        AccessibilityPreferences next = b.TryReadCascadingValue(name: null, out AccessibilityPreferences cascaded)
            ? cascaded
            : AccessibilityPreferences.Default;
        if (!_a11y.Equals(next))
        {
            _a11y = next;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        base.OnParametersSet();
        EnsureObservedDocument();
        UpdatePlaceholderCache();
        if (ReadOnly)
        {
            _editorFocused = false;
            _isPointerDragging = false;
            _isLinkEditorOpen = false;
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _observedDocument = null;
        _editorFocused = false;
        _isPointerDragging = false;
        _hasPrePointerDownSelection = false;
        _isLinkEditorOpen = false;
        _keyboardOccludedBottom = 0f;
        _lastObservedKeyboardBottom = 0f;
        _lastEmittedKeyboardSpacer = 0f;
        _bodyNodeHint = ElementNode.NoneIndex;
        if (_registeredMobileRegistry is not null)
        {
            _registeredMobileRegistry.UnregisterMobileTextInputTarget(_registeredComponentId, this);
            _registeredMobileRegistry = null;
            _registeredComponentId = 0;
        }

        ResetMobileImeSyncState();
        base.OnUnmount();
    }

    private void EnsureObservedDocument()
    {
        RichDocument doc = EffectiveDocument;
        if (!ReferenceEquals(_observedDocument, doc))
        {
            UnobserveAll();
            Observe(doc);
            _observedDocument = doc;
            _activeBlockIndex = Math.Clamp(doc.Selection.Focus.BlockIndex, 0, Math.Max(0, doc.BlockCount - 1));
            _hasPendingTypingMarks = false;
            _pendingTypingMarks = RichInlineMarks.None;
            _isPointerDragging = false;
            _hasPrePointerDownSelection = false;
            _isLinkEditorOpen = false;
            _preferredCaretX = -1f;
            ResetMobileImeSyncState();
        }
    }

    private void UpdatePlaceholderCache()
    {
        if (string.Equals(_cachedPlaceholder, Placeholder, StringComparison.Ordinal))
        {
            return;
        }

        _cachedPlaceholder = Placeholder;
        _placeholderUtf8 = string.IsNullOrEmpty(Placeholder) ? [] : Encoding.UTF8.GetBytes(Placeholder);
    }

    private static RichInlineMarks ResolveMarksAtCaret(RichDocument doc, RichDocumentPosition pos)
    {
        if (doc.BlockCount == 0)
        {
            return RichInlineMarks.None;
        }

        int blockIndex = Math.Clamp(pos.BlockIndex, 0, doc.BlockCount - 1);
        RichBlock block = doc.GetBlock(blockIndex);
        return block.LengthBytes == 0 ? RichInlineMarks.None : block.GetStyleAt(pos.ByteOffset).Marks;
    }

    private static double ElapsedSecondsSince(long startTimestamp)
    {
        if (startTimestamp == 0)
        {
            return double.PositiveInfinity;
        }

        return (Stopwatch.GetTimestamp() - startTimestamp) / (double)Stopwatch.Frequency;
    }
}
