namespace Ravia.Host.iOS;

/// <summary>
/// Lazily pooled iOS <see cref="UITextField"/> (single-line &amp; password/autofill) and
/// <see cref="UITextView"/> (multi-line <c>&lt;TextArea&gt;</c> &amp; touch-pass-through
/// <c>&lt;RichTextEditor&gt;</c> IME proxy) overlay implementing <see cref="INativeTextInputOverlayHost"/>.
/// Allocates 0 native UIKit controls until a user focuses an editable text target.
/// </summary>
internal sealed class IosTextInputOverlay : INativeTextInputOverlayHost
{
    private readonly UIView _hostView;
    private readonly IosMetalView _metal;
    private readonly Action _requestFrame;
    private NativeTextInputOverlayCoordinator? _coordinator;

    private UITextField? _textField;
    private bool _tfHasStyledOnce;
    private bool _tfLastIsPassword;
    private AutofillContentType _tfLastAutofill;
    private IosKeyboardAppearanceKind _tfLastAppearance;
    private float _tfLastFontSize;
    private ushort _tfLastFontWeight;
    private string? _tfCurrentPlaceholder;
    private ThemeColorRgba _tfLastPlaceholderColor;
    private int _tfLastSelStart;
    private int _tfLastSelLen;
    private bool _tfDeferredReloadInputViews;

    private PassThroughUITextView? _textView;
    private UILabel? _tvPlaceholderLabel;
    private bool _tvHasStyledOnce;
    private AutofillContentType _tvLastAutofill;
    private IosKeyboardAppearanceKind _tvLastAppearance;
    private bool _tvLastIsMultiline;
    private bool _tvLastIsImeProxy;
    private float _tvLastFontSize;
    private ushort _tvLastFontWeight;
    private string? _tvCurrentPlaceholder;
    private ThemeColorRgba _tvLastPlaceholderColor;
    private float _tvLastWidth;
    private float _tvLastHeight;
    private int _tvLastSelStart;
    private int _tvLastSelLen;
    private bool _tvDeferredReloadInputViews;

    private bool _pendingComposition;
    private bool _isShowing;
    private bool _usingTextView;
    private bool _activeIsMultiline;
    private bool _activeIsImeProxy;
    private bool _isApplyingProgrammaticState;
    private bool _disposed;
    private long _generation;

    public IosTextInputOverlay(UIView hostView, Action requestFrame, IosMetalView metal)
    {
        ArgumentNullException.ThrowIfNull(hostView);
        ArgumentNullException.ThrowIfNull(requestFrame);
        _hostView = hostView;
        _metal = metal;
        _requestFrame = requestFrame;
    }

    public bool IsOverlayAllocated => _textField is not null || _textView is not null;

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

        bool useTextView = (spec.IsMultiline || isImeProxy) && !spec.IsPassword;
        _isShowing = true;
        _usingTextView = useTextView;
        _activeIsMultiline = spec.IsMultiline;
        _activeIsImeProxy = isImeProxy;

        _isApplyingProgrammaticState = true;
        try
        {
            if (useTextView)
            {
                ShowOrUpdateTextView(in spec, updatedText, placeholder, isImeProxy);
            }
            else
            {
                ShowOrUpdateTextField(in spec, updatedText, placeholder);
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
        _tfDeferredReloadInputViews = false;
        _tvDeferredReloadInputViews = false;
        _isShowing = false;
        if (_textField is not null)
        {
            if (_textField.IsFirstResponder)
            {
                _ = _textField.ResignFirstResponder();
            }

            _textField.Hidden = true;
        }

        if (_textView is not null)
        {
            if (_textView.IsFirstResponder)
            {
                _ = _textView.ResignFirstResponder();
            }

            _textView.Hidden = true;
        }
    }

    private void ShowOrUpdateTextField(in NativeTextInputOverlaySpec spec, string? updatedText, string? placeholder)
    {
        if (_textField is null)
        {
            _textField = new TrackedTextField(_metal, this)
            {
                BorderStyle = UITextBorderStyle.None,
                BackgroundColor = UIColor.Clear,
                ClearButtonMode = UITextFieldViewMode.Never,
            };
            _textField.EditingChanged += OnTextFieldEditingChanged;
            _textField.EditingDidEnd += OnTextFieldEditingDidEnd;
            _textField.ShouldReturn = field =>
            {
                if (field != _textField || _generation != _coordinator?.EditingGeneration) return false;
                if (_isShowing && !_usingTextView && _coordinator is not null && _coordinator.HandleNativeSubmit())
                {
                    _requestFrame();
                }

                return true;
            };
            _hostView.AddSubview(_textField);
        }

        _textField.Hidden = false;
        _textField.Frame = new CGRect(spec.X, spec.Y, spec.Width, spec.Height);

        IosKeyboardAppearanceKind appearance = MobileAutofillMapping.ResolveKeyboardAppearance(spec.TextColor);
        bool nonAppearanceTraitChanged = !_tfHasStyledOnce ||
            _tfLastIsPassword != spec.IsPassword ||
            _tfLastAutofill != spec.AutofillContentType;
        bool appearanceChanged = !_tfHasStyledOnce || _tfLastAppearance != appearance;
        bool traitsChanged = nonAppearanceTraitChanged || appearanceChanged;
        if (traitsChanged)
        {
            _textField.SecureTextEntry = spec.IsPassword;
            _textField.KeyboardAppearance = MapKeyboardAppearance(appearance);
            ApplyAutofillTraits(_textField, spec.AutofillContentType, spec.IsPassword);
            _tfLastIsPassword = spec.IsPassword;
            _tfLastAutofill = spec.AutofillContentType;
            _tfLastAppearance = appearance;
        }

        if (traitsChanged || _tfDeferredReloadInputViews)
        {
            IosReloadInputViewsDecision reloadDecision = MobileOverlayAppearancePolicy.EvaluateIosReloadInputViews(
                isFirstResponder: _textField.IsFirstResponder,
                traitsChanged: traitsChanged,
                nonAppearanceTraitChanged: nonAppearanceTraitChanged,
                hasMarkedText: _textField.MarkedTextRange is not null,
                previouslyDeferred: _tfDeferredReloadInputViews);
            _tfDeferredReloadInputViews = reloadDecision.DeferUntilCompositionEnds;
            if (reloadDecision.ReloadNow)
            {
                _textField.ReloadInputViews();
            }
        }

        if (!_tfHasStyledOnce || MathF.Abs(_tfLastFontSize - spec.FontSize) > 0.01f || _tfLastFontWeight != spec.FontWeight)
        {
            _textField.Font = UIFont.SystemFontOfSize(spec.FontSize, MapWeight(spec.FontWeight));
            _tfLastFontSize = spec.FontSize;
            _tfLastFontWeight = spec.FontWeight;
        }

        UIColor fg = ToUiColor(spec.TextColor);
        _textField.TextColor = fg;
        _textField.TintColor = fg;

        bool placeholderColorChanged = !_tfHasStyledOnce || _tfLastPlaceholderColor != spec.PlaceholderColor;
        if (updatedText is not null)
        {
            _textField.Text = updatedText;
            _tfCurrentPlaceholder = placeholder;
            ApplyTextFieldPlaceholder(_textField, _tfCurrentPlaceholder, spec.PlaceholderColor);
            _tfLastPlaceholderColor = spec.PlaceholderColor;
            ApplySelectionUtf16(
                _textField,
                spec.SelectionStartUtf16,
                spec.SelectionLengthUtf16,
                updatedText.Length,
                out _tfLastSelStart,
                out _tfLastSelLen);
        }
        else
        {
            if (placeholderColorChanged)
            {
                ApplyTextFieldPlaceholder(_textField, _tfCurrentPlaceholder, spec.PlaceholderColor);
                _tfLastPlaceholderColor = spec.PlaceholderColor;
            }

            if ((_tfLastSelStart != spec.SelectionStartUtf16 || _tfLastSelLen != spec.SelectionLengthUtf16) &&
                _textField.MarkedTextRange is null)
            {
                string current = _textField.Text ?? string.Empty;
                ApplySelectionUtf16(
                    _textField,
                    spec.SelectionStartUtf16,
                    spec.SelectionLengthUtf16,
                    current.Length,
                    out _tfLastSelStart,
                    out _tfLastSelLen);
            }
        }

        _tfHasStyledOnce = true;

        if (!_textField.IsFirstResponder)
        {
            _ = _textField.BecomeFirstResponder();
        }

        if (_textView is not null && !_textView.Hidden)
        {
            _tvDeferredReloadInputViews = false;
            if (_textView.IsFirstResponder)
            {
                _ = _textView.ResignFirstResponder();
            }

            _textView.Hidden = true;
        }
    }

    private void ShowOrUpdateTextView(
        in NativeTextInputOverlaySpec spec,
        string? updatedText,
        string? placeholder,
        bool isImeProxy)
    {
        if (_textView is null)
        {
            _textView = new PassThroughUITextView(_metal, this)
            {
                BackgroundColor = UIColor.Clear,
                TextContainerInset = UIEdgeInsets.Zero,
                AllowsEditingTextAttributes = false,
                ShowsHorizontalScrollIndicator = false,
                ReturnKeyType = UIReturnKeyType.Default,
            };
            _textView.TextContainer.LineFragmentPadding = 0;
            _textView.Changed += OnTextViewChanged;
            _textView.Ended += OnTextViewEnded;
            _textView.SelectionChanged += OnTextViewSelectionChanged;
            _textView.ShouldChangeText = (tv, _, replacementText) =>
            {
                if (tv != _textView || _generation != _coordinator?.EditingGeneration) return false;
                if (_isShowing &&
                    _usingTextView &&
                    !_activeIsMultiline &&
                    _activeIsImeProxy &&
                    tv.MarkedTextRange is null &&
                    string.Equals(replacementText, "\n", StringComparison.Ordinal))
                {
                    if (_coordinator is not null && _coordinator.HandleNativeSubmit())
                    {
                        _requestFrame();
                    }

                    return false;
                }

                return true;
            };

            _tvPlaceholderLabel = new UILabel
            {
                BackgroundColor = UIColor.Clear,
                UserInteractionEnabled = false,
                Lines = 0,
                LineBreakMode = UILineBreakMode.WordWrap,
                Hidden = true,
            };
            _textView.AddSubview(_tvPlaceholderLabel);
            _hostView.AddSubview(_textView);
        }

        _textView.PassThroughTouches = isImeProxy;
        _textView.ScrollEnabled = !isImeProxy;
        _textView.ShowsVerticalScrollIndicator = !isImeProxy;
        if (isImeProxy && _textView.ContentOffset != CGPoint.Empty)
        {
            _textView.ContentOffset = CGPoint.Empty;
        }

        _textView.Hidden = false;
        _textView.Frame = new CGRect(spec.X, spec.Y, spec.Width, spec.Height);

        IosKeyboardAppearanceKind appearance = MobileAutofillMapping.ResolveKeyboardAppearance(spec.TextColor);
        AutofillContentType effectiveAutofill = isImeProxy ? AutofillContentType.None : spec.AutofillContentType;
        bool nonAppearanceTraitChanged = !_tvHasStyledOnce ||
            _tvLastAutofill != effectiveAutofill ||
            _tvLastIsMultiline != _activeIsMultiline ||
            _tvLastIsImeProxy != isImeProxy;
        bool appearanceChanged = !_tvHasStyledOnce || _tvLastAppearance != appearance;
        bool traitsChanged = nonAppearanceTraitChanged || appearanceChanged;
        if (traitsChanged)
        {
            _textView.KeyboardAppearance = MapKeyboardAppearance(appearance);
            _textView.ReturnKeyType = !_activeIsMultiline && isImeProxy ? UIReturnKeyType.Send : UIReturnKeyType.Default;
            ApplyAutofillTraits(_textView, effectiveAutofill, isPassword: false);
            _tvLastAutofill = effectiveAutofill;
            _tvLastAppearance = appearance;
            _tvLastIsMultiline = _activeIsMultiline;
            _tvLastIsImeProxy = isImeProxy;
        }

        if (traitsChanged || _tvDeferredReloadInputViews)
        {
            IosReloadInputViewsDecision reloadDecision = MobileOverlayAppearancePolicy.EvaluateIosReloadInputViews(
                isFirstResponder: _textView.IsFirstResponder,
                traitsChanged: traitsChanged,
                nonAppearanceTraitChanged: nonAppearanceTraitChanged,
                hasMarkedText: _textView.MarkedTextRange is not null,
                previouslyDeferred: _tvDeferredReloadInputViews);
            _tvDeferredReloadInputViews = reloadDecision.DeferUntilCompositionEnds;
            if (reloadDecision.ReloadNow)
            {
                _textView.ReloadInputViews();
            }
        }

        bool fontChanged = !_tvHasStyledOnce ||
            MathF.Abs(_tvLastFontSize - spec.FontSize) > 0.01f ||
            _tvLastFontWeight != spec.FontWeight;
        if (fontChanged)
        {
            UIFont? font = UIFont.SystemFontOfSize(spec.FontSize, MapWeight(spec.FontWeight));
            if (font is not null)
            {
                _textView.Font = font;
                if (_tvPlaceholderLabel is not null)
                {
                    _tvPlaceholderLabel.Font = font;
                }
            }

            _tvLastFontSize = spec.FontSize;
            _tvLastFontWeight = spec.FontWeight;
        }

        if (isImeProxy)
        {
            _textView.TextColor = UIColor.Clear;
            _textView.TintColor = UIColor.Clear;
        }
        else
        {
            UIColor fg = ToUiColor(spec.TextColor);
            _textView.TextColor = fg;
            _textView.TintColor = fg;
        }

        bool sizeChanged = !_tvHasStyledOnce ||
            MathF.Abs(_tvLastWidth - spec.Width) > 0.5f ||
            MathF.Abs(_tvLastHeight - spec.Height) > 0.5f;
        bool placeholderColorChanged = !_tvHasStyledOnce || _tvLastPlaceholderColor != spec.PlaceholderColor;

        if (updatedText is not null)
        {
            _textView.Text = updatedText;
            _tvCurrentPlaceholder = isImeProxy ? null : placeholder;
            LayoutAndStyleTextViewPlaceholder(spec.Width, spec.Height, spec.PlaceholderColor);
            _tvLastPlaceholderColor = spec.PlaceholderColor;
            _tvLastWidth = spec.Width;
            _tvLastHeight = spec.Height;
            ApplySelectionUtf16(
                _textView,
                spec.SelectionStartUtf16,
                spec.SelectionLengthUtf16,
                updatedText.Length,
                out _tvLastSelStart,
                out _tvLastSelLen);
            if (!isImeProxy)
            {
                _textView.ScrollRangeToVisible(new NSRange(_tvLastSelStart, _tvLastSelLen));
            }
        }
        else
        {
            if (isImeProxy && _tvPlaceholderLabel is not null)
            {
                _tvPlaceholderLabel.Hidden = true;
            }
            else if (fontChanged || sizeChanged || placeholderColorChanged)
            {
                LayoutAndStyleTextViewPlaceholder(spec.Width, spec.Height, spec.PlaceholderColor);
                _tvLastPlaceholderColor = spec.PlaceholderColor;
                _tvLastWidth = spec.Width;
                _tvLastHeight = spec.Height;
            }
            else
            {
                UpdateTextViewPlaceholderVisibility();
            }

            if ((_tvLastSelStart != spec.SelectionStartUtf16 || _tvLastSelLen != spec.SelectionLengthUtf16) &&
                _textView.MarkedTextRange is null)
            {
                string current = _textView.Text ?? string.Empty;
                ApplySelectionUtf16(
                    _textView,
                    spec.SelectionStartUtf16,
                    spec.SelectionLengthUtf16,
                    current.Length,
                    out _tvLastSelStart,
                    out _tvLastSelLen);
                if (!isImeProxy)
                {
                    _textView.ScrollRangeToVisible(new NSRange(_tvLastSelStart, _tvLastSelLen));
                }
            }
        }

        _tvHasStyledOnce = true;

        if (!_textView.IsFirstResponder)
        {
            _ = _textView.BecomeFirstResponder();
        }

        if (_textField is not null && !_textField.Hidden)
        {
            _tfDeferredReloadInputViews = false;
            if (_textField.IsFirstResponder)
            {
                _ = _textField.ResignFirstResponder();
            }

            _textField.Hidden = true;
        }
    }

    private void LayoutAndStyleTextViewPlaceholder(float width, float height, ThemeColorRgba color)
    {
        if (_tvPlaceholderLabel is null)
        {
            return;
        }

        if (_activeIsImeProxy || string.IsNullOrEmpty(_tvCurrentPlaceholder))
        {
            _tvPlaceholderLabel.Text = null;
            _tvPlaceholderLabel.Hidden = true;
            return;
        }

        _tvPlaceholderLabel.Text = _tvCurrentPlaceholder;
        _tvPlaceholderLabel.TextColor = ToUiColor(color);
        nfloat maxW = Math.Max(1f, width);
        nfloat maxH = Math.Max(1f, height);
        CGSize fit = _tvPlaceholderLabel.SizeThatFits(new CGSize(maxW, maxH));
        _tvPlaceholderLabel.Frame = new CGRect(
            0,
            0,
            Math.Min(maxW, Math.Ceiling(fit.Width)),
            Math.Min(maxH, Math.Ceiling(fit.Height)));
        UpdateTextViewPlaceholderVisibility();
    }

    private void UpdateTextViewPlaceholderVisibility()
    {
        if (_tvPlaceholderLabel is null)
        {
            return;
        }

        bool hasText = !string.IsNullOrEmpty(_textView?.Text);
        _tvPlaceholderLabel.Hidden = _activeIsImeProxy || hasText || string.IsNullOrEmpty(_tvCurrentPlaceholder);
    }

    private void OnTextFieldEditingChanged(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(sender, _textField) || _generation != _coordinator?.EditingGeneration) return;
        if (_isApplyingProgrammaticState || !_isShowing || _usingTextView || _textField is null || _coordinator is null)
        {
            return;
        }

        _pendingComposition = _textField.MarkedTextRange is not null;
        if (_pendingComposition) return;
        FlushDeferredTextFieldReloadIfReady();
        string text = _textField.Text ?? string.Empty;
        GetSelectionUtf16(_textField, text.Length, out int start, out int length);
        _tfLastSelStart = start;
        _tfLastSelLen = length;
        if (_coordinator.HandleNativeTextChanged(text, start, length))
        {
            _requestFrame();
        }
    }

    private void OnTextFieldEditingDidEnd(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(sender, _textField) || _generation != _coordinator?.EditingGeneration) return;
        if (_isApplyingProgrammaticState || !_isShowing || _usingTextView)
        {
            return;
        }

        if (_coordinator is not null && _coordinator.HandleNativeBlur())
        {
            _requestFrame();
        }
    }

    private void OnTextViewChanged(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(sender, _textView) || _generation != _coordinator?.EditingGeneration) return;
        if (_isApplyingProgrammaticState || !_isShowing || !_usingTextView || _textView is null || _coordinator is null)
        {
            return;
        }

        UpdateTextViewPlaceholderVisibility();
        _pendingComposition = _textView.MarkedTextRange is not null;
        if (_pendingComposition) return;
        FlushDeferredTextViewReloadIfReady();
        string text = _textView.Text ?? string.Empty;
        GetSelectionUtf16(_textView, text.Length, out int start, out int length);
        _tvLastSelStart = start;
        _tvLastSelLen = length;
        if (_coordinator.HandleNativeTextChanged(text, start, length))
        {
            _requestFrame();
        }
    }

    private void OnTextViewSelectionChanged(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(sender, _textView) || _generation != _coordinator?.EditingGeneration) return;
        if (_isApplyingProgrammaticState ||
            !_isShowing ||
            !_usingTextView ||
            _textView is null ||
            _coordinator is null ||
            _textView.MarkedTextRange is not null)
        {
            return;
        }

        string text = _textView.Text ?? string.Empty;
        GetSelectionUtf16(_textView, text.Length, out int start, out int length);
        if (start == _tvLastSelStart && length == _tvLastSelLen)
        {
            return;
        }

        _tvLastSelStart = start;
        _tvLastSelLen = length;
        if (_coordinator.HandleNativeSelectionChanged(start, length))
        {
            _requestFrame();
        }
    }

    private void OnTextViewEnded(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(sender, _textView) || _generation != _coordinator?.EditingGeneration) return;
        if (_isApplyingProgrammaticState || !_isShowing || !_usingTextView)
        {
            return;
        }

        if (_coordinator is not null && _coordinator.HandleNativeBlur())
        {
            _requestFrame();
        }
    }

    private static void ApplyTextFieldPlaceholder(UITextField field, string? placeholder, ThemeColorRgba color)
    {
        if (!string.IsNullOrEmpty(placeholder))
        {
            field.AttributedPlaceholder = new NSAttributedString(
                placeholder,
                foregroundColor: ToUiColor(color));
        }
        else
        {
            field.AttributedPlaceholder = null;
            field.Placeholder = null;
        }
    }

    private static void ApplySelectionUtf16(
        IUITextInput input,
        int startUtf16,
        int lengthUtf16,
        int maxLen,
        out int appliedStart,
        out int appliedLength)
    {
        int clampedStart = Math.Clamp(startUtf16, 0, maxLen);
        int clampedEnd = Math.Clamp(clampedStart + Math.Max(0, lengthUtf16), clampedStart, maxLen);
        appliedStart = clampedStart;
        appliedLength = clampedEnd - clampedStart;

        UITextPosition? startPos = input.GetPosition(input.BeginningOfDocument, clampedStart);
        UITextPosition? endPos = input.GetPosition(input.BeginningOfDocument, clampedEnd);
        if (startPos is not null && endPos is not null)
        {
            input.SelectedTextRange = input.GetTextRange(startPos, endPos);
        }
    }

    private static void GetSelectionUtf16(IUITextInput input, int fallbackEnd, out int start, out int length)
    {
        UITextRange? range = input.SelectedTextRange;
        if (range is null)
        {
            start = fallbackEnd;
            length = 0;
            return;
        }

        nint selStart = input.GetOffsetFromPosition(input.BeginningOfDocument, range.Start);
        nint selLen = input.GetOffsetFromPosition(range.Start, range.End);
        start = Math.Max(0, (int)selStart);
        length = Math.Max(0, (int)selLen);
    }

    private static void ApplyAutofillTraits(UITextField field, AutofillContentType autofill, bool isPassword)
    {
        IosAutofillConfig cfg = MobileAutofillMapping.MapToIos(autofill, isPassword);
        field.TextContentType = MapContentType(cfg.TextContentType);
        field.KeyboardType = MapKeyboardType(cfg.KeyboardKind);
        field.AutocorrectionType = cfg.DisableAutocorrect
            ? UITextAutocorrectionType.No
            : UITextAutocorrectionType.Default;
        field.AutocapitalizationType = cfg.DisableAutocapitalization
            ? UITextAutocapitalizationType.None
            : UITextAutocapitalizationType.Sentences;
    }

    private static void ApplyAutofillTraits(UITextView view, AutofillContentType autofill, bool isPassword)
    {
        IosAutofillConfig cfg = MobileAutofillMapping.MapToIos(autofill, isPassword);
        view.TextContentType = MapContentType(cfg.TextContentType);
        view.KeyboardType = MapKeyboardType(cfg.KeyboardKind);
        view.AutocorrectionType = cfg.DisableAutocorrect
            ? UITextAutocorrectionType.No
            : UITextAutocorrectionType.Default;
        view.AutocapitalizationType = cfg.DisableAutocapitalization
            ? UITextAutocapitalizationType.None
            : UITextAutocapitalizationType.Sentences;
    }

    private static NSString MapContentType(IosTextContentTypeKind kind) => kind switch
    {
        IosTextContentTypeKind.OneTimeCode => UITextContentType.OneTimeCode,
        IosTextContentTypeKind.EmailAddress => UITextContentType.EmailAddress,
        IosTextContentTypeKind.Password => UITextContentType.Password,
        IosTextContentTypeKind.NewPassword => UITextContentType.NewPassword,
        IosTextContentTypeKind.Username => UITextContentType.Username,
        IosTextContentTypeKind.TelephoneNumber => UITextContentType.TelephoneNumber,
        IosTextContentTypeKind.Name => UITextContentType.Name,
        IosTextContentTypeKind.PostalCode => UITextContentType.PostalCode,
        IosTextContentTypeKind.FullStreetAddress => UITextContentType.FullStreetAddress,
        IosTextContentTypeKind.Url => UITextContentType.Url,
        _ => NSString.Empty,
    };

    private static UIKeyboardType MapKeyboardType(IosAutofillKeyboardKind kind) => kind switch
    {
        IosAutofillKeyboardKind.EmailAddress => UIKeyboardType.EmailAddress,
        IosAutofillKeyboardKind.PhonePad => UIKeyboardType.PhonePad,
        IosAutofillKeyboardKind.Url => UIKeyboardType.Url,
        _ => UIKeyboardType.Default,
    };

    private static UIKeyboardAppearance MapKeyboardAppearance(IosKeyboardAppearanceKind kind) =>
        kind == IosKeyboardAppearanceKind.Dark ? UIKeyboardAppearance.Dark : UIKeyboardAppearance.Light;

    private static UIColor ToUiColor(ThemeColorRgba c) => UIColor.FromRGBA(c.R, c.G, c.B, c.A);

    private static UIFontWeight MapWeight(ushort weight) => weight switch
    {
        >= 700 => UIFontWeight.Bold,
        >= 600 => UIFontWeight.Semibold,
        >= 500 => UIFontWeight.Medium,
        _ => UIFontWeight.Regular,
    };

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
        _tfHasStyledOnce = _tvHasStyledOnce = false;
        _tfDeferredReloadInputViews = _tvDeferredReloadInputViews = false;
        _pendingComposition = false;
        _isShowing = false;

        if (_textField is not null)
        {
            if (_textField.IsFirstResponder)
            {
                _ = _textField.ResignFirstResponder();
            }

            _textField.EditingChanged -= OnTextFieldEditingChanged;
            _textField.EditingDidEnd -= OnTextFieldEditingDidEnd;
            _textField.ShouldReturn = null;
            _textField.RemoveFromSuperview();
            _textField.Dispose();
            _textField = null;
        }

        if (_tvPlaceholderLabel is not null)
        {
            _tvPlaceholderLabel.RemoveFromSuperview();
            _tvPlaceholderLabel.Dispose();
            _tvPlaceholderLabel = null;
        }

        if (_textView is not null)
        {
            if (_textView.IsFirstResponder)
            {
                _ = _textView.ResignFirstResponder();
            }

            _textView.Changed -= OnTextViewChanged;
            _textView.Ended -= OnTextViewEnded;
            _textView.SelectionChanged -= OnTextViewSelectionChanged;
            _textView.ShouldChangeText = null;
            _textView.RemoveFromSuperview();
            _textView.Dispose();
            _textView = null;
        }
    }

    private void FlushDeferredTextFieldReloadIfReady()
    {
        if (_tfDeferredReloadInputViews && _textField is { MarkedTextRange: null })
        {
            _tfDeferredReloadInputViews = false;
            if (_textField.IsFirstResponder)
            {
                _textField.ReloadInputViews();
            }
        }
    }

    private void FlushDeferredTextViewReloadIfReady()
    {
        if (_tvDeferredReloadInputViews && _textView is { MarkedTextRange: null })
        {
            _tvDeferredReloadInputViews = false;
            if (_textView.IsFirstResponder)
            {
                _textView.ReloadInputViews();
            }
        }
    }

    private sealed class TrackedTextField(IosMetalView metal, IosTextInputOverlay owner) : UITextField
    {
        public override void UnmarkText()
        {
            base.UnmarkText();
            owner.FlushDeferredTextFieldReloadIfReady();
            if (owner._pendingComposition) owner.OnTextFieldEditingChanged(this, EventArgs.Empty);
        }

        public override void PressesBegan(NSSet<UIPress> presses, UIPressesEvent evt)
        {
            if (!metal.FilterPresses(this, presses, evt, true, false, "pressesBegan:withEvent:")) base.PressesBegan(presses, evt);
        }

        public override void PressesChanged(NSSet<UIPress> presses, UIPressesEvent evt)
        {
            if (!metal.FilterPresses(this, presses, evt, true, true, "pressesChanged:withEvent:")) base.PressesChanged(presses, evt);
        }

        public override void PressesEnded(NSSet<UIPress> presses, UIPressesEvent evt)
        {
            if (!metal.FilterPresses(this, presses, evt, false, false, "pressesEnded:withEvent:")) base.PressesEnded(presses, evt);
        }

        public override void PressesCancelled(NSSet<UIPress> presses, UIPressesEvent evt)
        {
            if (!metal.FilterPresses(this, presses, evt, false, false, "pressesCancelled:withEvent:")) base.PressesCancelled(presses, evt);
        }
    }

    private sealed class PassThroughUITextView(IosMetalView metal, IosTextInputOverlay owner) : UITextView
    {
        public override void UnmarkText()
        {
            base.UnmarkText();
            owner.FlushDeferredTextViewReloadIfReady();
            if (owner._pendingComposition) owner.OnTextViewChanged(this, EventArgs.Empty);
        }

        public override void PressesBegan(NSSet<UIPress> presses, UIPressesEvent evt)
        {
            if (!metal.FilterPresses(this, presses, evt, true, false, "pressesBegan:withEvent:")) base.PressesBegan(presses, evt);
        }

        public override void PressesChanged(NSSet<UIPress> presses, UIPressesEvent evt)
        {
            if (!metal.FilterPresses(this, presses, evt, true, true, "pressesChanged:withEvent:")) base.PressesChanged(presses, evt);
        }

        public override void PressesEnded(NSSet<UIPress> presses, UIPressesEvent evt)
        {
            if (!metal.FilterPresses(this, presses, evt, false, false, "pressesEnded:withEvent:")) base.PressesEnded(presses, evt);
        }

        public override void PressesCancelled(NSSet<UIPress> presses, UIPressesEvent evt)
        {
            if (!metal.FilterPresses(this, presses, evt, false, false, "pressesCancelled:withEvent:")) base.PressesCancelled(presses, evt);
        }

        public bool PassThroughTouches { get; set; }

        public override bool PointInside(CGPoint point, UIEvent? uievent) =>
            !PassThroughTouches && base.PointInside(point, uievent);
    }
}
