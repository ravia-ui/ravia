using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Text.Method;
using Android.Util;
using Android.Views;
using Android.Views.Autofill;
using Android.Views.InputMethods;

namespace Ravia.Host.Android;

/// <summary>
/// Single lazily pooled Android <see cref="EditText"/> overlay hosted inside the root
/// <see cref="FrameLayout"/> above <see cref="AndroidVulkanSurfaceView"/> (zero native widgets
/// allocated until a user focuses an editable <c>&lt;TextInput&gt;</c>, <c>&lt;TextArea&gt;</c>,
/// or <c>&lt;RichTextEditor&gt;</c> mobile IME proxy).
/// </summary>
internal sealed class AndroidTextInputOverlay : INativeTextInputOverlayHost
{
    private readonly Context _context;
    private readonly FrameLayout _container;
    private readonly Func<float> _getDpiScale;
    private readonly Action _requestFrame;
    private NativeTextInputOverlayCoordinator? _coordinator;
    private PassThroughEditText? _editText;
    private int _defaultHighlightColor;
    private bool _lastIsPassword;
    private bool _lastIsMultiline;
    private bool _lastIsImeProxy;
    private bool _lastAllowEnterNewline;
    private AutofillContentType _lastAutofill;
    private uint _lastTargetComponentId;
    private uint _lastTargetStableKey;
    private float _lastFontSize;
    private ushort _lastFontWeight;
    private int _lastPxLeft;
    private int _lastPxTop;
    private int _lastPxWidth;
    private int _lastPxHeight;
    private bool _hasLayoutOnce;
    private int _lastSelStart;
    private int _lastSelLen;
    private bool _hasStyledOnce;
    private bool _isShowing;
    private bool _isApplyingProgrammaticState;
    private bool _disposed;
    private bool _pendingComposition;
    private long _generation;

    public AndroidTextInputOverlay(Context context, FrameLayout container, Func<float> getDpiScale, Action requestFrame)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(container);
        ArgumentNullException.ThrowIfNull(getDpiScale);
        ArgumentNullException.ThrowIfNull(requestFrame);
        _context = context;
        _container = container;
        _getDpiScale = getDpiScale;
        _requestFrame = requestFrame;
    }

    public bool IsOverlayAllocated => _editText is not null;

    public void AttachCoordinator(NativeTextInputOverlayCoordinator coordinator) => _coordinator = coordinator;

    public void ShowOrUpdate(in NativeTextInputOverlaySpec spec, string? updatedText, string? placeholder) =>
        ShowOrUpdate(in spec, updatedText, placeholder, isImeProxy: false);

    public void ShowOrUpdate(in NativeTextInputOverlaySpec spec, string? updatedText, string? placeholder, bool isImeProxy)
    {
        if (_disposed)
        {
            return;
        }

        if (_coordinator is { } coordinator && coordinator.EditingGeneration != _generation)
        {
            ReleaseEditors();
            _generation = coordinator.EditingGeneration;
        }

        if (_editText is null)
        {
            long generation = _generation;
            _editText = new PassThroughEditText(_context, this, (start, end) =>
            {
                if (generation == _coordinator?.EditingGeneration) OnSelectionChanged(start, end);
            })
            {
                Background = null,
                ImeOptions = ImeAction.Done | (ImeAction)ImeFlags.NoExtractUi,
                Gravity = GravityFlags.CenterVertical | GravityFlags.Start,
            };
            _editText.SetPadding(0, 0, 0, 0);
            _editText.SetSingleLine(true);
            _defaultHighlightColor = _editText.HighlightColor != 0
                ? _editText.HighlightColor
                : Color.Argb(96, 59, 130, 246).ToArgb();
            _editText.TextChanged += OnTextChanged;
            _editText.EditorAction += OnEditorAction;
            _editText.FocusChange += OnFocusChange;
            _container.AddView(_editText);
        }

        _isShowing = true;
        _isApplyingProgrammaticState = true;
        try
        {
            _editText.PassThroughTouches = isImeProxy;

            float dpi = _getDpiScale();
            float safeDpi = dpi > 0f && float.IsFinite(dpi) ? dpi : 1f;
            int pxLeft = (int)MathF.Round(spec.X * safeDpi, MidpointRounding.AwayFromZero);
            int pxTop = (int)MathF.Round(spec.Y * safeDpi, MidpointRounding.AwayFromZero);
            int pxWidth = Math.Max(1, (int)MathF.Round(spec.Width * safeDpi, MidpointRounding.AwayFromZero));
            int pxHeight = Math.Max(1, (int)MathF.Round(spec.Height * safeDpi, MidpointRounding.AwayFromZero));

            if (MobileOverlayAppearancePolicy.ShouldUpdateAndroidLayoutParams(
                    _hasLayoutOnce,
                    _lastPxLeft,
                    _lastPxTop,
                    _lastPxWidth,
                    _lastPxHeight,
                    pxLeft,
                    pxTop,
                    pxWidth,
                    pxHeight))
            {
                var layoutParams = new FrameLayout.LayoutParams(pxWidth, pxHeight)
                {
                    LeftMargin = pxLeft,
                    TopMargin = pxTop,
                };
                _editText.LayoutParameters = layoutParams;
                _lastPxLeft = pxLeft;
                _lastPxTop = pxTop;
                _lastPxWidth = pxWidth;
                _lastPxHeight = pxHeight;
                _hasLayoutOnce = true;
            }

            _editText.Visibility = ViewStates.Visible;

            if (!_hasStyledOnce || MathF.Abs(_lastFontSize - spec.FontSize) > 0.01f)
            {
                // Match Ravia logical dp box geometry with Dip sizing so OS accessibility fontScale does not clip text.
                _editText.SetTextSize(ComplexUnitType.Dip, spec.FontSize);
                _lastFontSize = spec.FontSize;
            }

            if (!_hasStyledOnce || _lastFontWeight != spec.FontWeight)
            {
                int normalizedWeight = MobileOverlayAppearancePolicy.NormalizeAndroidFontWeight(
                    spec.FontWeight,
                    out bool useBoldLegacyFallback);
                Typeface? typeface = OperatingSystem.IsAndroidVersionAtLeast(28)
                    ? Typeface.Create(Typeface.Default, normalizedWeight, italic: false)
                    : Typeface.Create(Typeface.Default, useBoldLegacyFallback ? TypefaceStyle.Bold : TypefaceStyle.Normal);
                if (typeface is not null)
                {
                    _editText.Typeface = typeface;
                }

                _lastFontWeight = spec.FontWeight;
            }

            if (isImeProxy)
            {
                _editText.SetTextColor(Color.Transparent);
                _editText.SetHintTextColor(Color.Transparent);
                _editText.SetHighlightColor(Color.Transparent);
                _editText.SetCursorVisible(false);
                _editText.VerticalScrollBarEnabled = false;
                if (_editText.ScrollX != 0 || _editText.ScrollY != 0)
                {
                    _editText.ScrollTo(0, 0);
                }
            }
            else
            {
                _editText.SetTextColor(ToAndroidColor(spec.TextColor));
                _editText.SetHintTextColor(ToAndroidColor(spec.PlaceholderColor));
                _editText.SetHighlightColor(new Color(_defaultHighlightColor));
                _editText.SetCursorVisible(true);
                _editText.VerticalScrollBarEnabled = spec.IsMultiline && !spec.IsPassword;
            }

            bool targetChanged = _hasStyledOnce &&
                (_lastTargetComponentId != spec.ComponentId || _lastTargetStableKey != spec.StableKey);
            bool enteringProxy = isImeProxy && (!_hasStyledOnce || !_lastIsImeProxy);
            if ((targetChanged || enteringProxy) && OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                if (_context.GetSystemService(Java.Lang.Class.FromType(typeof(AutofillManager))) is AutofillManager autofillManager)
                {
                    autofillManager.Cancel();
                }
            }

            _lastTargetComponentId = spec.ComponentId;
            _lastTargetStableKey = spec.StableKey;

            // Only update InputType, SingleLine, ImeOptions, and AutofillHints when mode changes;
            // call InputMethodManager.RestartInput when already focused so soft keyboard updates Enter/Done icon.
            bool traitsChanged = !_hasStyledOnce ||
                _lastIsPassword != spec.IsPassword ||
                _lastIsMultiline != spec.IsMultiline ||
                _lastIsImeProxy != isImeProxy ||
                _lastAutofill != spec.AutofillContentType;
            if (traitsChanged)
            {
                AndroidOverlayInputConfig cfg = MobileAutofillMapping.ResolveAndroidOverlayConfig(
                    spec.AutofillContentType,
                    spec.IsPassword,
                    spec.IsMultiline,
                    isImeProxy);

                // Call SetSingleLine BEFORE InputType so PasswordTransformationMethod and TextFlagMultiLine remain intact.
                _editText.SetSingleLine(cfg.IsSingleLine);
                _editText.InputType = MapAndroidInputType(cfg);
                if (!spec.IsPassword)
                {
                    _editText.TransformationMethod = cfg.IsSingleLine ? SingleLineTransformationMethod.Instance : null;
                }
                else
                {
                    _editText.TransformationMethod = PasswordTransformationMethod.Instance;
                }

                _editText.SetHorizontallyScrolling(cfg.IsSingleLine);
                _editText.Gravity = cfg.TopStartGravity
                    ? (GravityFlags.Top | GravityFlags.Start)
                    : (GravityFlags.CenterVertical | GravityFlags.Start);
                ImeAction action = cfg.AllowEnterNewline ? ImeAction.None : ImeAction.Done;
                if (cfg.SuppressExtractUi)
                {
                    action |= (ImeAction)ImeFlags.NoExtractUi;
                }

                _editText.ImeOptions = action;

                if (OperatingSystem.IsAndroidVersionAtLeast(26))
                {
                    if (cfg.SuppressAutofill)
                    {
                        _editText.SetAutofillHints(null);
                        _editText.ImportantForAutofill = ImportantForAutofill.No;
                    }
                    else if (cfg.AutofillHint is not null)
                    {
                        _editText.SetAutofillHints(cfg.AutofillHint);
                        _editText.ImportantForAutofill = ImportantForAutofill.Yes;
                    }
                    else
                    {
                        _editText.SetAutofillHints(null);
                        _editText.ImportantForAutofill = ImportantForAutofill.Auto;
                    }
                }

                if (isImeProxy)
                {
                    _editText.Hint = null;
                }

                _lastIsPassword = spec.IsPassword;
                _lastIsMultiline = spec.IsMultiline;
                _lastIsImeProxy = isImeProxy;
                _lastAllowEnterNewline = cfg.AllowEnterNewline;
                _lastAutofill = spec.AutofillContentType;

                if (_editText.IsFocused)
                {
                    var restartImm = _context.GetSystemService(Context.InputMethodService) as InputMethodManager;
                    restartImm?.RestartInput(_editText);
                }
            }

            _hasStyledOnce = true;

            if (updatedText is not null)
            {
                _editText.Text = updatedText;
                _editText.Hint = isImeProxy ? null : placeholder;
                int selStart = Math.Clamp(spec.SelectionStartUtf16, 0, updatedText.Length);
                int selEnd = Math.Clamp(selStart + Math.Max(0, spec.SelectionLengthUtf16), selStart, updatedText.Length);
                _lastSelStart = selStart;
                _lastSelLen = selEnd - selStart;
                _editText.SetSelection(selStart, selEnd);
            }
            else if ((_lastSelStart != spec.SelectionStartUtf16 || _lastSelLen != spec.SelectionLengthUtf16) &&
                     !HasComposingSpan(_editText.EditableText))
            {
                int currentLen = _editText.Text?.Length ?? 0;
                int selStart = Math.Clamp(spec.SelectionStartUtf16, 0, currentLen);
                int selEnd = Math.Clamp(selStart + Math.Max(0, spec.SelectionLengthUtf16), selStart, currentLen);
                _lastSelStart = selStart;
                _lastSelLen = selEnd - selStart;
                _editText.SetSelection(selStart, selEnd);
            }

            if (!_editText.IsFocused)
            {
                _ = _editText.RequestFocus();
                var imm = _context.GetSystemService(Context.InputMethodService) as InputMethodManager;
                _ = imm?.ShowSoftInput(_editText, ShowFlags.Implicit);
            }
        }
        finally
        {
            _isApplyingProgrammaticState = false;
        }
    }

    public void Hide()
    {
        _pendingComposition = false;
        _isShowing = false;
        if (_editText is null)
        {
            return;
        }

        _isApplyingProgrammaticState = true;
        try
        {
            var imm = _context.GetSystemService(Context.InputMethodService) as InputMethodManager;
            _ = imm?.HideSoftInputFromWindow(_editText.WindowToken, HideSoftInputFlags.None);
            _editText.ClearFocus();
            _editText.Visibility = ViewStates.Gone;
        }
        finally
        {
            _isApplyingProgrammaticState = false;
        }
    }

    private void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (!ReferenceEquals(sender, _editText) || _generation != _coordinator?.EditingGeneration) return;
        if (_isApplyingProgrammaticState || !_isShowing || _editText is null || _coordinator is null)
        {
            return;
        }

        _pendingComposition = HasComposingSpan(_editText.EditableText);
        if (!_pendingComposition) PublishCommittedText(_editText);
    }

    private void PublishCommittedText(PassThroughEditText editor)
    {
        if (!_isShowing || _isApplyingProgrammaticState || _coordinator is null ||
            _generation != _coordinator.EditingGeneration || !ReferenceEquals(editor, _editText)) return;
        _pendingComposition = false;
        string text = editor.Text ?? string.Empty;
        int rawStart = editor.SelectionStart;
        int rawEnd = editor.SelectionEnd;
        int start = Math.Clamp(Math.Min(rawStart, rawEnd), 0, text.Length);
        int end = Math.Clamp(Math.Max(rawStart, rawEnd), start, text.Length);
        _lastSelStart = start;
        _lastSelLen = end - start;
        if (_coordinator.HandleNativeTextChanged(text, start, end - start))
        {
            _requestFrame();
        }
    }

    private void OnSelectionChanged(int selStart, int selEnd)
    {
        if (_isApplyingProgrammaticState ||
            !_isShowing ||
            _editText is null ||
            _coordinator is null ||
            HasComposingSpan(_editText.EditableText))
        {
            return;
        }

        int maxLen = _editText.Text?.Length ?? 0;
        int start = Math.Clamp(Math.Min(selStart, selEnd), 0, maxLen);
        int end = Math.Clamp(Math.Max(selStart, selEnd), start, maxLen);
        int length = end - start;
        if (start == _lastSelStart && length == _lastSelLen)
        {
            return;
        }

        _lastSelStart = start;
        _lastSelLen = length;
        if (_coordinator.HandleNativeSelectionChanged(start, length))
        {
            _requestFrame();
        }
    }

    private void OnEditorAction(object? sender, TextView.EditorActionEventArgs e)
    {
        if (!ReferenceEquals(sender, _editText) || _generation != _coordinator?.EditingGeneration) return;
        if (!_isShowing || _lastAllowEnterNewline || HasComposingSpan(_editText?.EditableText))
        {
            e.Handled = false;
            return;
        }

        bool isExplicitAction = e.ActionId is ImeAction.Done or ImeAction.Go or ImeAction.Send or ImeAction.Search;
        bool isHardwareEnter = e.ActionId == ImeAction.ImeNull &&
            e.Event is { Action: KeyEventActions.Down, KeyCode: Keycode.Enter };
        if (isExplicitAction || isHardwareEnter)
        {
            if (_coordinator is not null && _coordinator.HandleNativeSubmit())
            {
                _requestFrame();
            }

            e.Handled = true;
        }
    }

    private void OnFocusChange(object? sender, View.FocusChangeEventArgs e)
    {
        if (!ReferenceEquals(sender, _editText) || _generation != _coordinator?.EditingGeneration) return;
        if (_isApplyingProgrammaticState || !_isShowing)
        {
            return;
        }

        if (!e.HasFocus && _coordinator is not null && _coordinator.HandleNativeBlur())
        {
            _requestFrame();
        }
    }

    private static bool HasComposingSpan(IEditable? editable) =>
        editable is not null && BaseInputConnection.GetComposingSpanStart(editable) >= 0;

    private static InputTypes MapAndroidInputType(in AndroidOverlayInputConfig cfg)
    {
        InputTypes flags = cfg.InputVariation switch
        {
            AndroidAutofillInputVariation.Password => InputTypes.ClassText | InputTypes.TextVariationPassword,
            AndroidAutofillInputVariation.VisiblePassword => InputTypes.ClassText | InputTypes.TextVariationVisiblePassword,
            AndroidAutofillInputVariation.OneTimeCode => InputTypes.ClassText | InputTypes.TextFlagNoSuggestions,
            AndroidAutofillInputVariation.EmailAddress => InputTypes.ClassText | InputTypes.TextVariationEmailAddress,
            AndroidAutofillInputVariation.Phone => InputTypes.ClassPhone,
            AndroidAutofillInputVariation.PersonName => InputTypes.ClassText | InputTypes.TextVariationPersonName,
            AndroidAutofillInputVariation.PostalAddress => InputTypes.ClassText | InputTypes.TextVariationPostalAddress,
            AndroidAutofillInputVariation.Uri => InputTypes.ClassText | InputTypes.TextVariationUri,
            _ => InputTypes.ClassText | InputTypes.TextVariationNormal,
        };

        if (cfg.UseMultilineFlag)
        {
            flags |= InputTypes.TextFlagMultiLine;
        }

        if (cfg.CapSentences)
        {
            flags |= InputTypes.TextFlagCapSentences;
        }

        return flags;
    }

    private static Color ToAndroidColor(ThemeColorRgba c) => Color.Argb(
        (byte)Math.Clamp(MathF.Round(c.A * 255f), 0f, 255f),
        (byte)Math.Clamp(MathF.Round(c.R * 255f), 0f, 255f),
        (byte)Math.Clamp(MathF.Round(c.G * 255f), 0f, 255f),
        (byte)Math.Clamp(MathF.Round(c.B * 255f), 0f, 255f));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleaseEditors();
    }

    private void ReleaseEditors()
    {
        _hasStyledOnce = false;
        _hasLayoutOnce = false;
        _pendingComposition = false;
        _isShowing = false;
        if (_editText is not null)
        {
            _editText.TextChanged -= OnTextChanged;
            _editText.EditorAction -= OnEditorAction;
            _editText.FocusChange -= OnFocusChange;
            _container.RemoveView(_editText);
            _editText.Dispose();
            _editText = null;
        }
    }

    private sealed class EditorConnection(IInputConnection target, PassThroughEditText editor, AndroidTextInputOverlay owner)
        : InputConnectionWrapper(target, false)
    {
        private bool IsCurrent => !owner._disposed && owner._isShowing && ReferenceEquals(editor, owner._editText) &&
            owner._generation == owner._coordinator?.EditingGeneration;

        public override bool FinishComposingText()
        {
            if (!IsCurrent) return false;
            bool result = base.FinishComposingText();
            if (result && IsCurrent && owner._pendingComposition && !HasComposingSpan(editor.EditableText))
                owner.PublishCommittedText(editor);
            return result;
        }
    }

    private sealed class PassThroughEditText : EditText
    {
        private readonly Action<int, int>? _onSelectionChanged;

        private readonly AndroidTextInputOverlay _owner;

        public PassThroughEditText(Context context, AndroidTextInputOverlay owner, Action<int, int> onSelectionChanged)
            : base(context)
        {
            _owner = owner;
            _onSelectionChanged = onSelectionChanged;
        }

        public override IInputConnection? OnCreateInputConnection(EditorInfo? outAttrs)
        {
            var target = base.OnCreateInputConnection(outAttrs);
            return target is null ? null : new EditorConnection(target, this, _owner);
        }

        public bool PassThroughTouches { get; set; }

        public override bool DispatchTouchEvent(MotionEvent? e) =>
            !PassThroughTouches && base.DispatchTouchEvent(e);

        protected override void OnSelectionChanged(int selStart, int selEnd)
        {
            base.OnSelectionChanged(selStart, selEnd);
            _onSelectionChanged?.Invoke(selStart, selEnd);
        }
    }
}
