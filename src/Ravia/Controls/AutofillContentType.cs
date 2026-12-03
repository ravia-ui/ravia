namespace Ravia;

/// <summary>
/// Semantic OS autofill, password-manager, and soft-keyboard hint attached to a <c>&lt;TextInput&gt;</c>
/// (mapped to iOS <c>UITextContentType</c>/<c>UIKeyboardType</c>, Android API 26+ <c>AutofillHints</c>/<c>InputType</c>,
/// and Phase-2 Web HTML <c>autocomplete</c> tokens with 0 B GC).
/// </summary>
public enum AutofillContentType : byte
{
    /// <summary>No explicit OS autofill hint (default).</summary>
    None = 0,

    /// <summary>SMS or authenticator one-time verification code (iOS <c>OneTimeCode</c> / Android <c>smsOTPCode</c>).</summary>
    OneTimeCode = 1,

    /// <summary>Email address input.</summary>
    Email = 2,

    /// <summary>Existing account password input.</summary>
    Password = 3,

    /// <summary>New account / password-change input triggering OS strong-password generation.</summary>
    NewPassword = 4,

    /// <summary>Account username / login identifier.</summary>
    Username = 5,

    /// <summary>Telephone number input.</summary>
    Phone = 6,

    /// <summary>Full personal name.</summary>
    Name = 7,

    /// <summary>Postal / ZIP code.</summary>
    PostalCode = 8,

    /// <summary>Full street address.</summary>
    StreetAddress = 9,

    /// <summary>Web URL / URI input.</summary>
    Url = 10,
}
