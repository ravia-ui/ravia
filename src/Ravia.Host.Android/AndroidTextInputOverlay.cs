using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Views.Autofill;
using Android.Views.InputMethods;

namespace Ravia.Host.Android;

/// <summary>
/// Single lazily pooled Android <see cref="EditText"/> overlay hosted inside the root
/// <see cref="FrameLayout"/> above <see cref="AndroidVulkanSurfaceView"/> (zero native widgets
/// allocated until a user focuses an editable <c>&lt;TextInput&gt;</c>).
/// </summary>
internal sealed class AndroidTextInputOverlay : INativeTextInputOverlayHost
{
    private readonly Context _context;
    private readonly FrameLayout _container;
    private readonly Func<float> _getDpiScale;
    private readonly Action _requestFrame;
    private NativeTextInputOverlayCoordinator? _coordinator;
    private EditText? _editText;
    private bool _lastIsPassword;
    private AutofillContentType _lastAutofill;
    private uint _lastTargetComponentId;
    private uint _lastTargetStableKey;
    private float _lastFontSize;
    private bool _hasStyledOnce;
    private bool _disposed;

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

    public void ShowOrUpdate(in NativeTextInputOverlaySpec spec, string? updatedText, string? placeholder)
    {
        if (_disposed)
        {
            return;
        }

        if (_editText is null)
        {
            _editText = new EditText(_context)
            {
                Background = null,
                ImeOptions = ImeAction.Done,
                Gravity = GravityFlags.CenterVertical | GravityFlags.Start,
            };
            _editText.SetPadding(0, 0, 0, 0);
            _editText.SetSingleLine(true);
            _editText.TextChanged += OnTextChanged;
            _editText.EditorAction += OnEditorAction;
            _editText.FocusChange += OnFocusChange;
            _container.AddView(_editText);
        }

        float dpi = _getDpiScale();
        float safeDpi = dpi > 0f && float.IsFinite(dpi) ? dpi : 1f;
        int pxLeft = (int)MathF.Round(spec.X * safeDpi, MidpointRounding.AwayFromZero);
        int pxTop = (int)MathF.Round(spec.Y * safeDpi, MidpointRounding.AwayFromZero);
        int pxWidth = Math.Max(1, (int)MathF.Round(spec.Width * safeDpi, MidpointRounding.AwayFromZero));
        int pxHeight = Math.Max(1, (int)MathF.Round(spec.Height * safeDpi, MidpointRounding.AwayFromZero));

        var layoutParams = new FrameLayout.LayoutParams(pxWidth, pxHeight)
        {
            LeftMargin = pxLeft,
            TopMargin = pxTop,
        };
        _editText.LayoutParameters = layoutParams;
        _editText.Visibility = ViewStates.Visible;

        if (!_hasStyledOnce || MathF.Abs(_lastFontSize - spec.FontSize) > 0.01f)
        {
            // Match Ravia logical dp box geometry with Dip sizing so OS accessibility fontScale does not clip text.
            _editText.SetTextSize(ComplexUnitType.Dip, spec.FontSize);
            _lastFontSize = spec.FontSize;
        }

        _editText.SetTextColor(ToAndroidColor(spec.TextColor));
        _editText.SetHintTextColor(ToAndroidColor(spec.PlaceholderColor));

        bool targetChanged = _hasStyledOnce &&
            (_lastTargetComponentId != spec.ComponentId || _lastTargetStableKey != spec.StableKey);
        if (targetChanged && OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            if (_context.GetSystemService(Java.Lang.Class.FromType(typeof(AutofillManager))) is AutofillManager autofillManager)
            {
                autofillManager.Cancel();
            }
        }

        _lastTargetComponentId = spec.ComponentId;
        _lastTargetStableKey = spec.StableKey;

        // Only update InputType and AutofillHints when mode changes; unconditional assignment triggers InputMethodManager.restartInput.
        if (!_hasStyledOnce || _lastIsPassword != spec.IsPassword || _lastAutofill != spec.AutofillContentType)
        {
            AndroidAutofillConfig cfg = MobileAutofillMapping.MapToAndroid(spec.AutofillContentType, spec.IsPassword);
            _editText.InputType = MapAndroidInputType(cfg.InputVariation);
            _editText.SetSingleLine(true);

            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                if (cfg.AutofillHint is not null)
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

            _lastIsPassword = spec.IsPassword;
            _lastAutofill = spec.AutofillContentType;
        }

        _hasStyledOnce = true;

        if (updatedText is not null)
        {
            _editText.Text = updatedText;
            _editText.Hint = placeholder;
            int selStart = Math.Clamp(spec.SelectionStartUtf16, 0, updatedText.Length);
            int selEnd = Math.Clamp(selStart + spec.SelectionLengthUtf16, selStart, updatedText.Length);
            _editText.SetSelection(selStart, selEnd);
        }

        if (!_editText.IsFocused)
        {
            _ = _editText.RequestFocus();
            var imm = _context.GetSystemService(Context.InputMethodService) as InputMethodManager;
            _ = imm?.ShowSoftInput(_editText, ShowFlags.Implicit);
        }
    }

    public void Hide()
    {
        if (_editText is null)
        {
            return;
        }

        var imm = _context.GetSystemService(Context.InputMethodService) as InputMethodManager;
        _ = imm?.HideSoftInputFromWindow(_editText.WindowToken, HideSoftInputFlags.None);
        _editText.ClearFocus();
        _editText.Visibility = ViewStates.Gone;
    }

    private void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_editText is null || _coordinator is null)
        {
            return;
        }

        string text = _editText.Text ?? string.Empty;
        int start = Math.Clamp(_editText.SelectionStart, 0, text.Length);
        int end = Math.Clamp(_editText.SelectionEnd, start, text.Length);
        if (_coordinator.HandleNativeTextChanged(text, start, end - start))
        {
            _requestFrame();
        }
    }

    private void OnEditorAction(object? sender, TextView.EditorActionEventArgs e)
    {
        if (e.ActionId is ImeAction.Done or ImeAction.Go or ImeAction.Send or ImeAction.Search)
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
        if (!e.HasFocus && _coordinator is not null && _coordinator.HandleNativeBlur())
        {
            _requestFrame();
        }
    }

    private static InputTypes MapAndroidInputType(AndroidAutofillInputVariation variation) => variation switch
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
}
