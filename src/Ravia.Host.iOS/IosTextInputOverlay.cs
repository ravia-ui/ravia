namespace Ravia.Host.iOS;

/// <summary>
/// Single lazily pooled <see cref="UITextField"/> overlay implementing <see cref="INativeTextInputOverlayHost"/>.
/// Allocates 0 native UIKit text controls until a user focuses an editable <c>&lt;TextInput&gt;</c>,
/// providing authentic iOS autocorrect, swipe keyboards, CJK IME, autofill, and selection handles.
/// </summary>
internal sealed class IosTextInputOverlay : INativeTextInputOverlayHost
{
    private readonly UIView _hostView;
    private readonly Action _requestFrame;
    private NativeTextInputOverlayCoordinator? _coordinator;
    private UITextField? _textField;
    private bool _lastIsPassword;
    private AutofillContentType _lastAutofill;
    private float _lastFontSize;
    private ushort _lastFontWeight;
    private string? _currentPlaceholder;
    private ThemeColorRgba _lastPlaceholderColor;
    private bool _hasStyledOnce;
    private bool _disposed;

    public IosTextInputOverlay(UIView hostView, Action requestFrame)
    {
        ArgumentNullException.ThrowIfNull(hostView);
        ArgumentNullException.ThrowIfNull(requestFrame);
        _hostView = hostView;
        _requestFrame = requestFrame;
    }

    public bool IsOverlayAllocated => _textField is not null;

    public void AttachCoordinator(NativeTextInputOverlayCoordinator coordinator) => _coordinator = coordinator;

    public void ShowOrUpdate(in NativeTextInputOverlaySpec spec, string? updatedText, string? placeholder)
    {
        if (_disposed)
        {
            return;
        }

        if (_textField is null)
        {
            _textField = new UITextField
            {
                BorderStyle = UITextBorderStyle.None,
                BackgroundColor = UIColor.Clear,
                ClearButtonMode = UITextFieldViewMode.Never,
            };
            _textField.EditingChanged += OnEditingChanged;
            _textField.EditingDidEnd += OnEditingDidEnd;
            _textField.ShouldReturn = _ =>
            {
                if (_coordinator is not null && _coordinator.HandleNativeSubmit())
                {
                    _requestFrame();
                }

                return true;
            };
            _hostView.AddSubview(_textField);
        }

        _textField.Hidden = false;
        _textField.Frame = new CGRect(spec.X, spec.Y, spec.Width, spec.Height);
        bool traitsChanged = !_hasStyledOnce ||
            _lastIsPassword != spec.IsPassword ||
            _lastAutofill != spec.AutofillContentType;
        if (traitsChanged)
        {
            _textField.SecureTextEntry = spec.IsPassword;
            ApplyAutofillTraits(_textField, spec.AutofillContentType, spec.IsPassword);
            _lastIsPassword = spec.IsPassword;
            _lastAutofill = spec.AutofillContentType;
            if (_textField.IsFirstResponder)
            {
                _textField.ReloadInputViews();
            }
        }

        if (!_hasStyledOnce || MathF.Abs(_lastFontSize - spec.FontSize) > 0.01f || _lastFontWeight != spec.FontWeight)
        {
            _textField.Font = UIFont.SystemFontOfSize(spec.FontSize, MapWeight(spec.FontWeight));
            _lastFontSize = spec.FontSize;
            _lastFontWeight = spec.FontWeight;
        }

        _textField.TextColor = ToUiColor(spec.TextColor);

        bool placeholderColorChanged = !_hasStyledOnce || _lastPlaceholderColor != spec.PlaceholderColor;
        if (updatedText is not null)
        {
            _textField.Text = updatedText;
            _currentPlaceholder = placeholder;
            ApplyPlaceholder(_textField, _currentPlaceholder, spec.PlaceholderColor);
            _lastPlaceholderColor = spec.PlaceholderColor;
            ApplySelectionUtf16(_textField, spec.SelectionStartUtf16, spec.SelectionLengthUtf16, updatedText.Length);
        }
        else if (placeholderColorChanged)
        {
            ApplyPlaceholder(_textField, _currentPlaceholder, spec.PlaceholderColor);
            _lastPlaceholderColor = spec.PlaceholderColor;
        }

        _hasStyledOnce = true;

        if (!_textField.IsFirstResponder)
        {
            _ = _textField.BecomeFirstResponder();
        }
    }

    public void Hide()
    {
        if (_textField is null)
        {
            return;
        }

        if (_textField.IsFirstResponder)
        {
            _ = _textField.ResignFirstResponder();
        }

        _textField.Hidden = true;
    }

    private void OnEditingChanged(object? sender, EventArgs e)
    {
        if (_textField is null || _coordinator is null)
        {
            return;
        }

        string text = _textField.Text ?? string.Empty;
        GetSelectionUtf16(_textField, text.Length, out int start, out int length);
        if (_coordinator.HandleNativeTextChanged(text, start, length))
        {
            _requestFrame();
        }
    }

    private void OnEditingDidEnd(object? sender, EventArgs e)
    {
        if (_coordinator is not null && _coordinator.HandleNativeBlur())
        {
            _requestFrame();
        }
    }

    private static void ApplyPlaceholder(UITextField field, string? placeholder, ThemeColorRgba color)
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

    private static void ApplySelectionUtf16(UITextField field, int startUtf16, int lengthUtf16, int maxLen)
    {
        int clampedStart = Math.Clamp(startUtf16, 0, maxLen);
        int clampedEnd = Math.Clamp(clampedStart + Math.Max(0, lengthUtf16), clampedStart, maxLen);
        UITextPosition? startPos = field.GetPosition(field.BeginningOfDocument, clampedStart);
        UITextPosition? endPos = field.GetPosition(field.BeginningOfDocument, clampedEnd);
        if (startPos is not null && endPos is not null)
        {
            field.SelectedTextRange = field.GetTextRange(startPos, endPos);
        }
    }

    private static void GetSelectionUtf16(UITextField field, int fallbackEnd, out int start, out int length)
    {
        UITextRange? range = field.SelectedTextRange;
        if (range is null)
        {
            start = fallbackEnd;
            length = 0;
            return;
        }

        nint selStart = field.GetOffsetFromPosition(field.BeginningOfDocument, range.Start);
        nint selLen = field.GetOffsetFromPosition(range.Start, range.End);
        start = Math.Max(0, (int)selStart);
        length = Math.Max(0, (int)selLen);
    }

    private static void ApplyAutofillTraits(UITextField field, AutofillContentType autofill, bool isPassword)
    {
        IosAutofillConfig cfg = MobileAutofillMapping.MapToIos(autofill, isPassword);
        field.TextContentType = cfg.TextContentType switch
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
        field.KeyboardType = cfg.KeyboardKind switch
        {
            IosAutofillKeyboardKind.EmailAddress => UIKeyboardType.EmailAddress,
            IosAutofillKeyboardKind.PhonePad => UIKeyboardType.PhonePad,
            IosAutofillKeyboardKind.Url => UIKeyboardType.Url,
            _ => UIKeyboardType.Default,
        };
        field.AutocorrectionType = cfg.DisableAutocorrect
            ? UITextAutocorrectionType.No
            : UITextAutocorrectionType.Default;
        field.AutocapitalizationType = cfg.DisableAutocapitalization
            ? UITextAutocapitalizationType.None
            : UITextAutocapitalizationType.Sentences;
    }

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
        if (_textField is not null)
        {
            _textField.EditingChanged -= OnEditingChanged;
            _textField.EditingDidEnd -= OnEditingDidEnd;
            _textField.RemoveFromSuperview();
            _textField.Dispose();
            _textField = null;
        }
    }
}
