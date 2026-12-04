namespace Ravia;

/// <summary>
/// Assembly-level compile-time manifest emitted automatically by <c>Ravia.Compiler</c> whenever a
/// project declares <c>&lt;RaviaAsset&gt;</c> items. Enables zero-reflection, NativeAOT-safe
/// cross-package <c>asset://{PackageId}/...</c> resolution and compile-time <c>RAV021</c> validation.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public sealed class RaviaAssetPackageAttribute : Attribute
{
    /// <summary>Creates a compile-time asset package manifest attribute.</summary>
    /// <param name="packageId">Logical package identifier used in <c>asset://{PackageId}/...</c> URIs.</param>
    /// <param name="anchorType">Public static anchor type living in the assembly that embeds the listed resources.</param>
    /// <param name="assets">Normalized forward-slash logical resource names embedded in the declaring assembly.</param>
    public RaviaAssetPackageAttribute(string packageId, Type anchorType, params string[] assets)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageId);
        ArgumentNullException.ThrowIfNull(anchorType);
        PackageId = packageId;
        AnchorType = anchorType;
        Assets = assets ?? Array.Empty<string>();
    }

    /// <summary>Logical package identifier used in <c>asset://{PackageId}/...</c> URIs.</summary>
    public string PackageId { get; }

    /// <summary>Public anchor type whose owning <see cref="System.Reflection.Assembly"/> contains the embedded resources.</summary>
    public Type AnchorType { get; }

    /// <summary>Normalized forward-slash logical resource names declared via <c>&lt;RaviaAsset&gt;</c>.</summary>
    public string[] Assets { get; }
}
