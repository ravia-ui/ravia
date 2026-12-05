namespace Ravia;

/// <summary>
/// Assembly-level compile-time manifest emitted automatically by <c>Ravia.Compiler</c> whenever a
/// project declares <c>&lt;RaviaFont&gt;</c> items. Enables zero-reflection, NativeAOT-safe
/// cross-package font discovery and consumer-side bootstrap rooting.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public sealed class RaviaFontPackageAttribute : Attribute
{
    /// <summary>Creates a compile-time font package manifest attribute.</summary>
    /// <param name="packageId">Logical package identifier owning the embedded fonts.</param>
    /// <param name="anchorType">Public static anchor type living in the assembly that embeds the listed fonts.</param>
    /// <param name="entries">Pipe-delimited <c>FamilyName|LogicalResourceName</c> entries embedded in the declaring assembly.</param>
    public RaviaFontPackageAttribute(string packageId, Type anchorType, params string[] entries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageId);
        ArgumentNullException.ThrowIfNull(anchorType);
        PackageId = packageId;
        AnchorType = anchorType;
        Entries = entries ?? Array.Empty<string>();
    }

    /// <summary>Logical package identifier owning the embedded font resources.</summary>
    public string PackageId { get; }

    /// <summary>Public anchor type whose owning <see cref="System.Reflection.Assembly"/> contains the embedded font resources.</summary>
    public Type AnchorType { get; }

    /// <summary>Pipe-delimited <c>FamilyName|LogicalResourceName</c> entries declared via <c>&lt;RaviaFont&gt;</c>.</summary>
    public string[] Entries { get; }
}
