using System.Reflection;

namespace Ravia.Testing;

/// <summary>
/// First-party Apache-2.0 proportional TrueType UI test font (<c>"RaviaGoldenSans"</c>, Regular <c>400</c>
/// and Bold <c>700</c>) embedded exclusively inside <c>Ravia.Testing</c> (<c>0 B</c> impact on production
/// <c>Ravia</c> / <c>Ravia.App</c> NativeAOT binaries) for cross-platform golden PNG and layout determinism
/// across macOS, Linux, and Windows CI runners.
/// </summary>
public static class RaviaGoldenFont
{
    /// <summary>Canonical font family name registered in <see cref="RaviaFontRegistry"/> (<c>"RaviaGoldenSans"</c>).</summary>
    public const string FamilyName = "RaviaGoldenSans";

    /// <summary>Manifest resource logical name for the Regular (<c>400</c>) TrueType face.</summary>
    public const string RegularResourceName = "Ravia.Testing.Assets.RaviaGoldenSans-Regular.ttf";

    /// <summary>Manifest resource logical name for the Bold (<c>700</c>) TrueType face.</summary>
    public const string BoldResourceName = "Ravia.Testing.Assets.RaviaGoldenSans-Bold.ttf";

    private static readonly Lock s_registrationLock = new();
    private static ushort s_cachedFamilyId;

    /// <summary>
    /// Ensures both Regular (<c>400</c>) and Bold (<c>700</c>) faces of <see cref="FamilyName"/> are
    /// registered in <see cref="RaviaFontRegistry"/> (owned by the non-collectible Default
    /// <see cref="System.Runtime.Loader.AssemblyLoadContext"/> so they survive collectible-ALC unloads)
    /// and returns the assigned non-zero <c>ushort</c> family ID.
    /// </summary>
    public static ushort EnsureRegistered()
    {
        ushort existing = Volatile.Read(ref s_cachedFamilyId);
        if (existing != RaviaFontRegistry.InheritFamilyId)
        {
            return existing;
        }

        lock (s_registrationLock)
        {
            if (s_cachedFamilyId != RaviaFontRegistry.InheritFamilyId)
            {
                return s_cachedFamilyId;
            }

            Assembly anchor = typeof(RaviaGoldenFont).Assembly;
            if (!RaviaFontRegistry.RegisterEmbedded(FamilyName, anchor, RegularResourceName))
            {
                throw new InvalidOperationException(
                    $"Failed to register embedded deterministic golden font resource '{RegularResourceName}'.");
            }

            if (!RaviaFontRegistry.RegisterEmbedded(FamilyName, anchor, BoldResourceName))
            {
                throw new InvalidOperationException(
                    $"Failed to register embedded deterministic golden font resource '{BoldResourceName}'.");
            }

            ushort id = RaviaFontRegistry.TryGetId(FamilyName);
            if (id == RaviaFontRegistry.InheritFamilyId || id == RaviaFontRegistry.DefaultSansFamilyId)
            {
                throw new InvalidOperationException(
                    $"Deterministic golden font '{FamilyName}' resolved to invalid family ID {id}.");
            }

            Volatile.Write(ref s_cachedFamilyId, id);
            return id;
        }
    }
}
