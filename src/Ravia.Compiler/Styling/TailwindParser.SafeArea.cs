namespace Ravia.Compiler.Styling;

internal static partial class TailwindParser
{
    private static bool TryApplySafeAreaToken(
        string token,
        StyleDelta d,
        bool isVariant,
        out string? malformedReason)
    {
        malformedReason = null;

        bool recognized = token is
            "pt-safe" or "pr-safe" or "pb-safe" or "pl-safe" or
            "p-safe" or "px-safe" or "py-safe" or "pb-keyboard";
        if (!recognized)
        {
            return false;
        }

        if (isVariant)
        {
            malformedReason = "safe-area and keyboard padding tokens cannot be used with interactive state variants ('hover:', 'focus:', 'active:')";
            return false;
        }

        switch (token)
        {
            case "pt-safe":
                d.SafePaddingTop = true;
                return true;
            case "pr-safe":
                d.SafePaddingRight = true;
                return true;
            case "pl-safe":
                d.SafePaddingLeft = true;
                return true;
            case "pb-safe":
                d.SafePaddingBottomMode = SafeBottomMode.Safe;
                return true;
            case "pb-keyboard":
                d.SafePaddingBottomMode = SafeBottomMode.Keyboard;
                return true;
            case "px-safe":
                d.SafePaddingLeft = true;
                d.SafePaddingRight = true;
                return true;
            case "py-safe":
                d.SafePaddingTop = true;
                if (d.SafePaddingBottomMode == SafeBottomMode.None)
                {
                    d.SafePaddingBottomMode = SafeBottomMode.Safe;
                }

                return true;
            case "p-safe":
                d.SafePaddingTop = true;
                d.SafePaddingRight = true;
                d.SafePaddingLeft = true;
                if (d.SafePaddingBottomMode == SafeBottomMode.None)
                {
                    d.SafePaddingBottomMode = SafeBottomMode.Safe;
                }

                return true;
            default:
                return false;
        }
    }
}
