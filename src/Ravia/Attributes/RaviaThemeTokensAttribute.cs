using System.Diagnostics.CodeAnalysis;

namespace Ravia;

/// <summary>
/// Assembly-level marker emitted by <c>Ravia.Compiler</c> pointing tooling (such as <c>ravia preview</c>)
/// to the compile-time generated <c>RaviaThemeTokens</c> class holding custom <see cref="ThemePalette"/>
/// definitions from <c>ravia.theme.json</c> / <c>ravia.theme.css</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)]
public sealed class RaviaThemeTokensAttribute : Attribute
{
    /// <summary>Initializes a new <see cref="RaviaThemeTokensAttribute"/> for <paramref name="tokensType"/>.</summary>
    public RaviaThemeTokensAttribute(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)]
        Type tokensType)
    {
        ArgumentNullException.ThrowIfNull(tokensType);
        TokensType = tokensType;
    }

    /// <summary>Generated static <c>RaviaThemeTokens</c> type exposing <c>Light</c> and <c>Dark</c> palettes.</summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)]
    public Type TokensType { get; }
}
