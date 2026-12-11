namespace Ravia.Host;

/// <summary>Portable iOS <c>UITextContentType</c> intent produced by <see cref="MobileAutofillMapping"/>.</summary>
public enum IosTextContentTypeKind : byte
{
    /// <summary>No semantic autofill hint (<c>null</c>).</summary>
    None = 0,

    /// <summary>SMS / email one-time verification code (<c>UITextContentType.OneTimeCode</c>).</summary>
    OneTimeCode = 1,

    /// <summary>Email address (<c>UITextContentType.EmailAddress</c>).</summary>
    EmailAddress = 2,

    /// <summary>Existing password (<c>UITextContentType.Password</c>).</summary>
    Password = 3,

    /// <summary>New password for sign-up/reset (<c>UITextContentType.NewPassword</c>).</summary>
    NewPassword = 4,

    /// <summary>Account username (<c>UITextContentType.Username</c>).</summary>
    Username = 5,

    /// <summary>Telephone number (<c>UITextContentType.TelephoneNumber</c>).</summary>
    TelephoneNumber = 6,

    /// <summary>Full person name (<c>UITextContentType.Name</c>).</summary>
    Name = 7,

    /// <summary>Postal / ZIP code (<c>UITextContentType.PostalCode</c>).</summary>
    PostalCode = 8,

    /// <summary>Full street address (<c>UITextContentType.FullStreetAddress</c>).</summary>
    FullStreetAddress = 9,

    /// <summary>Website URL (<c>UITextContentType.Url</c>).</summary>
    Url = 10,
}

/// <summary>Portable iOS <c>UIKeyboardType</c> intent produced by <see cref="MobileAutofillMapping"/>.</summary>
public enum IosAutofillKeyboardKind : byte
{
    /// <summary>Standard default keyboard (<c>UIKeyboardType.Default</c>).</summary>
    Default = 0,

    /// <summary>Email keyboard with <c>@</c> and <c>.</c> keys (<c>UIKeyboardType.EmailAddress</c>).</summary>
    EmailAddress = 1,

    /// <summary>Telephone keypad (<c>UIKeyboardType.PhonePad</c>).</summary>
    PhonePad = 2,

    /// <summary>URL keyboard with <c>/</c> and <c>.com</c> keys (<c>UIKeyboardType.Url</c>).</summary>
    Url = 3,
}

/// <summary>
/// Pure-C# iOS <c>UITextField</c> autofill and keyboard configuration computed from
/// <see cref="AutofillContentType"/> (unit-testable on desktop CI without iOS workloads).
/// </summary>
public readonly record struct IosAutofillConfig(
    IosTextContentTypeKind TextContentType,
    IosAutofillKeyboardKind KeyboardKind,
    bool DisableAutocorrect,
    bool DisableAutocapitalization);

/// <summary>Portable Android <c>InputTypes</c> variation produced by <see cref="MobileAutofillMapping"/>.</summary>
public enum AndroidAutofillInputVariation : byte
{
    /// <summary>Normal text (<c>InputTypes.ClassText | InputTypes.TextVariationNormal</c>).</summary>
    Normal = 0,

    /// <summary>Masked password (<c>InputTypes.ClassText | InputTypes.TextVariationPassword</c>).</summary>
    Password = 1,

    /// <summary>Unmasked password reveal (<c>InputTypes.ClassText | InputTypes.TextVariationVisiblePassword</c>).</summary>
    VisiblePassword = 2,

    /// <summary>One-time verification code (<c>InputTypes.ClassText | InputTypes.TextFlagNoSuggestions</c>).</summary>
    OneTimeCode = 3,

    /// <summary>Email address (<c>InputTypes.ClassText | InputTypes.TextVariationEmailAddress</c>).</summary>
    EmailAddress = 4,

    /// <summary>Phone dialer (<c>InputTypes.ClassPhone</c>).</summary>
    Phone = 5,

    /// <summary>Person name (<c>InputTypes.ClassText | InputTypes.TextVariationPersonName</c>).</summary>
    PersonName = 6,

    /// <summary>Postal address (<c>InputTypes.ClassText | InputTypes.TextVariationPostalAddress</c>).</summary>
    PostalAddress = 7,

    /// <summary>URI / URL (<c>InputTypes.ClassText | InputTypes.TextVariationUri</c>).</summary>
    Uri = 8,
}

/// <summary>
/// Pure-C# Android <c>EditText</c> autofill hint and <c>InputTypes</c> configuration computed from
/// <see cref="AutofillContentType"/> and <c>isPassword</c> (unit-testable on desktop CI without Android workloads).
/// </summary>
public readonly record struct AndroidAutofillConfig(
    string? AutofillHint,
    AndroidAutofillInputVariation InputVariation);

/// <summary>Portable iOS <c>UIKeyboardAppearance</c> resolved from active theme foreground luminance.</summary>
public enum IosKeyboardAppearanceKind : byte
{
    /// <summary>Light keyboard appearance (<c>UIKeyboardAppearance.Light</c>) for dark-on-light themes.</summary>
    Light = 0,

    /// <summary>Dark keyboard appearance (<c>UIKeyboardAppearance.Dark</c>) for light-on-dark themes.</summary>
    Dark = 1,
}

/// <summary>
/// Pure-C# Android <c>EditText</c> single-line vs. multi-line and IME configuration computed from
/// <see cref="AutofillContentType"/>, <c>isPassword</c>, <c>isMultiline</c>, and <c>isImeProxy</c>
/// (unit-testable on desktop CI without Android workloads).
/// </summary>
public readonly record struct AndroidOverlayInputConfig(
    string? AutofillHint,
    AndroidAutofillInputVariation InputVariation,
    bool IsSingleLine,
    bool UseMultilineFlag,
    bool CapSentences,
    bool TopStartGravity,
    bool AllowEnterNewline,
    bool SuppressExtractUi,
    bool SuppressAutofill);

/// <summary>
/// Shared, reflection-free mapping from portable <see cref="AutofillContentType"/> hints to native iOS
/// (<c>UITextContentType</c> / <c>UIKeyboardType</c>) and Android API 26+ (<c>AutofillHints</c> / <c>InputTypes</c>) configurations.
/// </summary>
public static class MobileAutofillMapping
{
    /// <summary>AndroidX / platform SMS OTP autofill hint constant (<c>"smsOTPCode"</c>).</summary>
    public const string AndroidSmsOtpHint = "smsOTPCode";

    /// <summary>
    /// Resolves the matching iOS <see cref="IosKeyboardAppearanceKind"/> from the focused input's
    /// resolved <paramref name="textColor"/> relative luminance (bright foreground text implies a dark surface).
    /// </summary>
    public static IosKeyboardAppearanceKind ResolveKeyboardAppearance(ThemeColorRgba textColor)
    {
        float luminance = (0.2126f * textColor.R) + (0.7152f * textColor.G) + (0.0722f * textColor.B);
        return luminance > 0.5f ? IosKeyboardAppearanceKind.Dark : IosKeyboardAppearanceKind.Light;
    }

    /// <summary>
    /// Computes the complete Android <c>EditText</c> single-line/multi-line, gravity, <c>ImeAction</c>,
    /// landscape <c>NoExtractUi</c>, and autofill configuration for an active overlay specification.
    /// </summary>
    public static AndroidOverlayInputConfig ResolveAndroidOverlayConfig(
        AutofillContentType contentType,
        bool isPassword,
        bool isMultiline,
        bool isImeProxy = false)
    {
        bool effectiveMultiline = isMultiline && !isPassword;
        AndroidAutofillConfig baseCfg = isImeProxy
            ? new AndroidAutofillConfig(null, AndroidAutofillInputVariation.Normal)
            : MapToAndroid(contentType, isPassword);
        bool allowMultilineOnVariation = effectiveMultiline && baseCfg.InputVariation != AndroidAutofillInputVariation.Phone;
        bool capSentences = allowMultilineOnVariation &&
            (isImeProxy || contentType is AutofillContentType.None or AutofillContentType.StreetAddress);

        return new AndroidOverlayInputConfig(
            AutofillHint: isImeProxy ? null : baseCfg.AutofillHint,
            InputVariation: baseCfg.InputVariation,
            IsSingleLine: !allowMultilineOnVariation,
            UseMultilineFlag: allowMultilineOnVariation,
            CapSentences: capSentences,
            TopStartGravity: allowMultilineOnVariation,
            AllowEnterNewline: allowMultilineOnVariation,
            SuppressExtractUi: true,
            SuppressAutofill: isImeProxy);
    }

    /// <summary>Maps <paramref name="contentType"/> and <paramref name="isPassword"/> to iOS <c>UITextField</c> traits.</summary>
    public static IosAutofillConfig MapToIos(AutofillContentType contentType, bool isPassword = false) =>
        contentType switch
        {
            AutofillContentType.OneTimeCode => new(IosTextContentTypeKind.OneTimeCode, IosAutofillKeyboardKind.Default, DisableAutocorrect: true, DisableAutocapitalization: true),
            AutofillContentType.Email => new(IosTextContentTypeKind.EmailAddress, IosAutofillKeyboardKind.EmailAddress, DisableAutocorrect: true, DisableAutocapitalization: true),
            AutofillContentType.Password => new(IosTextContentTypeKind.Password, IosAutofillKeyboardKind.Default, DisableAutocorrect: true, DisableAutocapitalization: true),
            AutofillContentType.NewPassword => new(IosTextContentTypeKind.NewPassword, IosAutofillKeyboardKind.Default, DisableAutocorrect: true, DisableAutocapitalization: true),
            AutofillContentType.Username => new(IosTextContentTypeKind.Username, IosAutofillKeyboardKind.Default, DisableAutocorrect: true, DisableAutocapitalization: true),
            AutofillContentType.Phone => new(IosTextContentTypeKind.TelephoneNumber, IosAutofillKeyboardKind.PhonePad, DisableAutocorrect: true, DisableAutocapitalization: true),
            AutofillContentType.Name => new(IosTextContentTypeKind.Name, IosAutofillKeyboardKind.Default, DisableAutocorrect: false, DisableAutocapitalization: false),
            AutofillContentType.PostalCode => new(IosTextContentTypeKind.PostalCode, IosAutofillKeyboardKind.Default, DisableAutocorrect: true, DisableAutocapitalization: true),
            AutofillContentType.StreetAddress => new(IosTextContentTypeKind.FullStreetAddress, IosAutofillKeyboardKind.Default, DisableAutocorrect: false, DisableAutocapitalization: false),
            AutofillContentType.Url => new(IosTextContentTypeKind.Url, IosAutofillKeyboardKind.Url, DisableAutocorrect: true, DisableAutocapitalization: true),
            _ => new(
                TextContentType: IosTextContentTypeKind.None,
                KeyboardKind: IosAutofillKeyboardKind.Default,
                DisableAutocorrect: isPassword,
                DisableAutocapitalization: isPassword),
        };

    /// <summary>Maps <paramref name="contentType"/> and <paramref name="isPassword"/> to Android API 26+ <c>EditText</c> autofill hints and <c>InputTypes</c>.</summary>
    public static AndroidAutofillConfig MapToAndroid(AutofillContentType contentType, bool isPassword = false) =>
        contentType switch
        {
            AutofillContentType.OneTimeCode => new(AndroidSmsOtpHint, isPassword ? AndroidAutofillInputVariation.Password : AndroidAutofillInputVariation.OneTimeCode),
            AutofillContentType.Email => new("emailAddress", isPassword ? AndroidAutofillInputVariation.Password : AndroidAutofillInputVariation.EmailAddress),
            AutofillContentType.Password => new("password", isPassword ? AndroidAutofillInputVariation.Password : AndroidAutofillInputVariation.VisiblePassword),
            AutofillContentType.NewPassword => new("newPassword", isPassword ? AndroidAutofillInputVariation.Password : AndroidAutofillInputVariation.VisiblePassword),
            AutofillContentType.Username => new("username", isPassword ? AndroidAutofillInputVariation.Password : AndroidAutofillInputVariation.Normal),
            AutofillContentType.Phone => new("phoneNumber", isPassword ? AndroidAutofillInputVariation.Password : AndroidAutofillInputVariation.Phone),
            AutofillContentType.Name => new("personName", isPassword ? AndroidAutofillInputVariation.Password : AndroidAutofillInputVariation.PersonName),
            AutofillContentType.PostalCode => new("postalCode", isPassword ? AndroidAutofillInputVariation.Password : AndroidAutofillInputVariation.PostalAddress),
            AutofillContentType.StreetAddress => new("postalAddress", isPassword ? AndroidAutofillInputVariation.Password : AndroidAutofillInputVariation.PostalAddress),
            AutofillContentType.Url => new(null, isPassword ? AndroidAutofillInputVariation.Password : AndroidAutofillInputVariation.Uri),
            _ => new(null, isPassword ? AndroidAutofillInputVariation.Password : AndroidAutofillInputVariation.Normal),
        };
}
