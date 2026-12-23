using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Deterministic, zero-GC 64-bit FNV-1a UTF-8 identity hash shared byte-for-byte with
/// <c>Ravia.Compiler.Styling.StyleIdentityHash</c> across assemblies and NativeAOT builds.
/// </summary>
public static class StyleIdentityHash
{
    /// <summary>64-bit FNV-1a offset basis.</summary>
    public const ulong FnvOffsetBasis = 14695981039346656037UL;

    /// <summary>64-bit FNV-1a prime.</summary>
    public const ulong FnvPrime = 1099511628211UL;

    /// <summary>
    /// Computes a deterministic non-zero 64-bit FNV-1a hash over UTF-8 bytes of
    /// <paramref name="domainPrefix"/> followed by <paramref name="name"/> (0 B GC).
    /// Returns <c>0</c> when <paramref name="name"/> is empty.
    /// </summary>
    /// <param name="domainPrefix">Fixed domain separator prefix (e.g., <c>"target:"</c>, <c>"system:"</c>).</param>
    /// <param name="name">Identifier payload to hash.</param>
    /// <param name="asciiLowercase">When <c>true</c>, ASCII uppercase <c>'A'..'Z'</c> in <paramref name="name"/> is folded to lowercase.</param>
    public static ulong Compute(ReadOnlySpan<char> domainPrefix, ReadOnlySpan<char> name, bool asciiLowercase = false)
    {
        if (name.IsEmpty)
        {
            return 0UL;
        }

        ulong hash = FnvOffsetBasis;
        HashUtf8Chars(ref hash, domainPrefix, asciiLowercase: false);
        HashUtf8Chars(ref hash, name, asciiLowercase);
        return hash == 0UL ? 1UL : hash;
    }

    /// <summary>Folds <paramref name="nextId"/> into a running scope-chain fingerprint (0 B GC).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ulong CombineScope(ulong currentFingerprint, ulong nextId)
    {
        ulong h = currentFingerprint == 0UL ? FnvOffsetBasis : currentFingerprint;
        for (int shift = 0; shift < 64; shift += 8)
        {
            h ^= (nextId >> shift) & 0xFFUL;
            h *= FnvPrime;
        }

        return h == 0UL ? 1UL : h;
    }

    private static void HashUtf8Chars(ref ulong hash, ReadOnlySpan<char> chars, bool asciiLowercase)
    {
        for (int i = 0; i < chars.Length; i++)
        {
            int codePoint;
            char c = chars[i];
            if (char.IsHighSurrogate(c) && i + 1 < chars.Length && char.IsLowSurrogate(chars[i + 1]))
            {
                codePoint = char.ConvertToUtf32(c, chars[i + 1]);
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void HashByte(ref ulong hash, byte b)
    {
        hash ^= b;
        hash *= FnvPrime;
    }
}

/// <summary>
/// Stable compile-time identity of a styleable primitive or component target (e.g., <c>ravia/Button</c>,
/// <c>Acme/Meter</c>), kept distinct from mounted <see cref="ComponentId"/> and event ownership (0 B GC).
/// </summary>
public readonly record struct StyleTargetId(ulong Value)
{
    /// <summary>Unset / invalid target identifier.</summary>
    public static readonly StyleTargetId None;

    /// <summary>True when this identifier represents a valid non-zero target.</summary>
    public bool IsValid => Value != 0UL;

    /// <summary>Computes the canonical target identifier for a built-in Ravia primitive (case-sensitive).</summary>
    public static StyleTargetId ForPrimitive(string primitiveName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(primitiveName);
        return new StyleTargetId(StyleIdentityHash.Compute("target:ravia/", primitiveName.AsSpan()));
    }

    /// <summary>Computes the canonical target identifier for a qualified component target (e.g., <c>Acme/Meter</c>).</summary>
    public static StyleTargetId ForQualified(string qualifiedName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(qualifiedName);
        return new StyleTargetId(StyleIdentityHash.Compute("target:", qualifiedName.AsSpan()));
    }
}

/// <summary>Stable compile-time identity of an explicitly published opt-in control part (e.g., <c>thumb</c>, <c>fill</c>).</summary>
public readonly record struct StylePartId(ulong Value)
{
    /// <summary>Unset / root part identifier.</summary>
    public static readonly StylePartId None;

    /// <summary>True when this identifier represents a valid published part.</summary>
    public bool IsValid => Value != 0UL;

    /// <summary>Computes the canonical identifier for <paramref name="partName"/> (case-sensitive).</summary>
    public static StylePartId FromName(string partName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partName);
        return new StylePartId(StyleIdentityHash.Compute("part:", partName.AsSpan()));
    }
}

/// <summary>Stable compile-time identity of a visual placement <c>@scope</c> (e.g., <c>editor</c>).</summary>
public readonly record struct StyleScopeId(ulong Value)
{
    /// <summary>Unset / unscoped identifier.</summary>
    public static readonly StyleScopeId None;

    /// <summary>True when this identifier represents a valid named scope.</summary>
    public bool IsValid => Value != 0UL;

    /// <summary>Computes the canonical identifier for <paramref name="scopeName"/> (case-sensitive).</summary>
    public static StyleScopeId FromName(string scopeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeName);
        return new StyleScopeId(StyleIdentityHash.Compute("scope:", scopeName.AsSpan()));
    }
}

/// <summary>Stable compile-time identity of a named style variant (e.g., <c>primary</c>).</summary>
public readonly record struct StyleVariantId(ulong Value)
{
    /// <summary>Unset / base variant identifier.</summary>
    public static readonly StyleVariantId None;

    /// <summary>True when this identifier represents a valid named variant.</summary>
    public bool IsValid => Value != 0UL;

    /// <summary>Computes the canonical identifier for <paramref name="variantName"/> (case-sensitive).</summary>
    public static StyleVariantId FromName(string variantName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(variantName);
        return new StyleVariantId(StyleIdentityHash.Compute("variant:", variantName.AsSpan()));
    }
}

/// <summary>Stable compile-time identity of a public stylesheet class referenced directly from Razor markup (e.g., <c>surface</c>).</summary>
public readonly record struct StyleClassId(ulong Value)
{
    /// <summary>Unset / no public class identifier.</summary>
    public static readonly StyleClassId None;

    /// <summary>True when this identifier represents a valid public stylesheet class.</summary>
    public bool IsValid => Value != 0UL;

    /// <summary>Computes the canonical identifier for <paramref name="className"/> (case-sensitive).</summary>
    public static StyleClassId FromName(string className)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(className);
        return new StyleClassId(StyleIdentityHash.Compute("class:", className.AsSpan()));
    }
}

/// <summary>Stable compile-time identity of a switchable design system (case-insensitive ASCII normalized, e.g., <c>Default</c>, <c>Glass</c>, <c>Compact</c>).</summary>
public readonly record struct DesignSystemId(ulong Value)
{
    /// <summary>Unset / invalid design system identifier.</summary>
    public static readonly DesignSystemId None;

    /// <summary>Built-in default design system identifier (<c>"default"</c>).</summary>
    public static readonly DesignSystemId Default = new(StyleIdentityHash.Compute("system:", "default".AsSpan(), asciiLowercase: true));

    /// <summary>True when this identifier represents a valid non-zero design system.</summary>
    public bool IsValid => Value != 0UL;

    /// <summary>Computes the canonical ASCII-lowercased design system identifier for <paramref name="systemName"/>.</summary>
    public static DesignSystemId FromName(string systemName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(systemName);
        return new DesignSystemId(StyleIdentityHash.Compute("system:", systemName.AsSpan(), asciiLowercase: true));
    }
}

/// <summary>
/// Declares the style target name of a handwritten or library <see cref="RaviaComponent"/> for
/// compile-time stylesheet targeting (read by <c>Ravia.Compiler</c>; zero runtime reflection).
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class RaviaStyleTargetAttribute : Attribute
{
    /// <summary>Creates a <see cref="RaviaStyleTargetAttribute"/> with <paramref name="targetName"/>.</summary>
    public RaviaStyleTargetAttribute(string targetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetName);
        TargetName = targetName;
    }

    /// <summary>Case-sensitive style target name exported by the attributed component.</summary>
    public string TargetName { get; }
}

/// <summary>
/// Declares an explicitly published, opt-in styleable part on a <see cref="RaviaComponent"/>
/// (e.g., <c>[RaviaStylePart("thumb")]</c>, <c>[RaviaStylePart("fill")]</c>; read at build time).
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class RaviaStylePartAttribute : Attribute
{
    /// <summary>Creates a <see cref="RaviaStylePartAttribute"/> declaring <paramref name="partName"/>.</summary>
    public RaviaStylePartAttribute(string partName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partName);
        PartName = partName;
    }

    /// <summary>Case-sensitive published part name.</summary>
    public string PartName { get; }
}

/// <summary>
/// Compile-time assembly manifest publishing a styleable component target and its optional pipe-delimited
/// public parts so downstream consumers discover prebuilt library targets with zero runtime reflection.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class RaviaStyleManifestAttribute : Attribute
{
    /// <summary>Creates a <see cref="RaviaStyleManifestAttribute"/> for <paramref name="targetKey"/>.</summary>
    /// <param name="targetKey">Canonical qualified target key (e.g., <c>"Acme/Meter"</c>).</param>
    /// <param name="parts">Optional pipe-delimited public part names (e.g., <c>"track|fill|thumb"</c>).</param>
    public RaviaStyleManifestAttribute(string targetKey, string? parts = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetKey);
        TargetKey = targetKey;
        Parts = parts;
    }

    /// <summary>Canonical qualified target key exported by the library assembly.</summary>
    public string TargetKey { get; }

    /// <summary>Optional pipe-delimited list of explicitly published part names.</summary>
    public string? Parts { get; }
}

/// <summary>
/// Declares a short compile-time qualification alias for a component library assembly
/// (e.g., <c>[assembly: RaviaStyleLibraryAlias("Acme")]</c> enabling <c>Acme/Button</c> in stylesheets).
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public sealed class RaviaStyleLibraryAliasAttribute : Attribute
{
    /// <summary>Creates a <see cref="RaviaStyleLibraryAliasAttribute"/> with <paramref name="alias"/>.</summary>
    public RaviaStyleLibraryAliasAttribute(string alias)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        Alias = alias;
    }

    /// <summary>Case-sensitive qualification alias for stylesheet target disambiguation.</summary>
    public string Alias { get; }
}
