namespace Ravia.Compiler.Styling;

/// <summary>
/// <c>netstandard2.0</c> byte-for-byte mirror of <c>Ravia.StyleIdentityHash</c> computing deterministic
/// 64-bit FNV-1a UTF-8 identifiers for targets, parts, scopes, variants, public classes, and design systems.
/// </summary>
internal static class StyleIdentityHash
{
    public const ulong FnvOffsetBasis = 14695981039346656037UL;
    public const ulong FnvPrime = 1099511628211UL;

    public static ulong Compute(string domainPrefix, string name, bool asciiLowercase = false)
    {
        if (string.IsNullOrEmpty(name))
        {
            return 0UL;
        }

        ulong hash = FnvOffsetBasis;
        if (!string.IsNullOrEmpty(domainPrefix))
        {
            HashUtf8String(ref hash, domainPrefix, asciiLowercase: false);
        }

        HashUtf8String(ref hash, name, asciiLowercase);
        return hash == 0UL ? 1UL : hash;
    }

    public static ulong ForPrimitiveTarget(string primitiveName) =>
        Compute("target:ravia/", primitiveName, asciiLowercase: false);

    public static ulong ForQualifiedTarget(string qualifiedName) =>
        Compute("target:", qualifiedName, asciiLowercase: false);

    public static ulong ForPart(string partName) =>
        Compute("part:", partName, asciiLowercase: false);

    public static ulong ForScope(string scopeName) =>
        Compute("scope:", scopeName, asciiLowercase: false);

    public static ulong ForVariant(string variantName) =>
        Compute("variant:", variantName, asciiLowercase: false);

    public static ulong ForPublicClass(string className) =>
        Compute("class:", className, asciiLowercase: false);

    public static ulong ForDesignSystem(string systemName) =>
        Compute("system:", systemName, asciiLowercase: true);

    private static void HashUtf8String(ref ulong hash, string text, bool asciiLowercase)
    {
        for (int i = 0; i < text.Length; i++)
        {
            int codePoint;
            char c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                codePoint = char.ConvertToUtf32(c, text[i + 1]);
                i++;
            }
            else
            {
                if (asciiLowercase && c >= 'A' && c <= 'Z')
                {
                    c = (char)(c + ('a' - 'A'));
                }

                codePoint = c;
            }

            if (codePoint <= 0x7F)
            {
                HashByte(ref hash, (byte)codePoint);
            }
            else if (codePoint <= 0x7FF)
            {
                HashByte(ref hash, (byte)(0xC0 | (codePoint >> 6)));
                HashByte(ref hash, (byte)(0x80 | (codePoint & 0x3F)));
            }
            else if (codePoint <= 0xFFFF)
            {
                HashByte(ref hash, (byte)(0xE0 | (codePoint >> 12)));
                HashByte(ref hash, (byte)(0x80 | ((codePoint >> 6) & 0x3F)));
                HashByte(ref hash, (byte)(0x80 | (codePoint & 0x3F)));
            }
            else
            {
                HashByte(ref hash, (byte)(0xF0 | (codePoint >> 18)));
                HashByte(ref hash, (byte)(0x80 | ((codePoint >> 12) & 0x3F)));
                HashByte(ref hash, (byte)(0x80 | ((codePoint >> 6) & 0x3F)));
                HashByte(ref hash, (byte)(0x80 | (codePoint & 0x3F)));
            }
        }
    }

    private static void HashByte(ref ulong hash, byte b)
    {
        hash ^= b;
        hash *= FnvPrime;
    }
}
