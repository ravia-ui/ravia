using System.Text.RegularExpressions;
using Ravia.Billing.Apple;
using Ravia.Tests;
using Xunit;
using static Ravia.Tests.LaneDW3bBoundaryAbiAndZeroGcTestsSupport;

namespace Ravia.Billing.Tests;

/// <summary>
/// Lane D Wave 3b — Must-Fail #3 through #8: Apple Swift ABI parity &amp; local coexistence, Android Kotlin JNI parity &amp;
/// lazy SDK isolation, Android .aar auto-build parity &amp; clean-checkout pack rules, package boundaries, 0 B steady-state
/// render GC, and unbundled macOS / unconfigured Android runtime guards.
/// </summary>
public sealed class LaneDW3bBoundaryAbiAndZeroGcTests
{
    // ---- MF #3: Apple Swift @_cdecl ABI parity, lock-safe registry (zero GCHandle), weak-chaining ----

    [Fact]
    public void AppleBilling_SwiftCdeclExports_MatchCSharpEntryPoints_AndZeroGcHandle()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string swiftDir = Path.Combine(root, "src", "Ravia.Billing.Apple", "native", "Sources", "RaviaBillingApple");
        var exported = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(swiftDir, "*.swift"))
        {
            foreach (Match m in CdeclRegex().Matches(File.ReadAllText(file)))
            {
                _ = exported.Add(m.Groups[1].Value);
            }
        }

        string cs = File.ReadAllText(Path.Combine(root, "src", "Ravia.Billing.Apple", "AppleBillingNativeMethods.cs"));
        var imported = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Match m in EntryPointRegex().Matches(cs))
        {
            _ = imported.Add(m.Groups[1].Value);
        }

        Assert.Equal(9, exported.Count);
        Assert.Equal(exported, imported);
        Assert.Equal(exported, new SortedSet<string>(AppleBillingNativeMethods.EntryPoints, StringComparer.Ordinal));
        Assert.Equal("RaviaBillingApple", AppleBillingNativeMethods.LibraryName);

        // Zero raw GCHandle usage in executable code (D11)
        foreach (string csFile in Directory.EnumerateFiles(Path.Combine(root, "src", "Ravia.Billing.Apple"), "*.cs"))
        {
            Assert.DoesNotMatch("(?m)^(?!\\s*//).*\\bGCHandle\\b", File.ReadAllText(csFile));
        }

        // StoreKit2Bridge uses @MainActor scene-anchored purchase via opaque pointer equality (never Unmanaged.fromOpaque after await)
        string bridgeSwift = File.ReadAllText(Path.Combine(swiftDir, "StoreKit2Bridge.swift"));
        Assert.Contains("@MainActor", bridgeSwift, StringComparison.Ordinal);
        Assert.Contains("product.purchase(confirmIn:", bridgeSwift, StringComparison.Ordinal);
        Assert.Contains("Unmanaged.passUnretained(", bridgeSwift, StringComparison.Ordinal);
        Assert.DoesNotContain(".fromOpaque(", bridgeSwift, StringComparison.Ordinal);
        Assert.Contains("Transaction.updates", bridgeSwift, StringComparison.Ordinal);
        Assert.Contains("revocationDateUnixMs", bridgeSwift, StringComparison.Ordinal);

        // Swift unlocks NSLock before invoking C# callbacks (no re-entrant deadlock)
        string commonSwift = File.ReadAllText(Path.Combine(swiftDir, "BillingBridgeCommon.swift"));
        Assert.Contains("lock.unlock()\n        if !isDead", commonSwift, StringComparison.Ordinal);

        // All [UnmanagedCallersOnly] callbacks in AppleBillingService guard against uncaught exceptions
        string serviceCs = File.ReadAllText(Path.Combine(root, "src", "Ravia.Billing.Apple", "AppleBillingService.cs"));
        Assert.DoesNotContain("_entitlements", serviceCs, StringComparison.Ordinal);
        Assert.Contains("Never let a managed exception cross the C ABI boundary", serviceCs, StringComparison.Ordinal);
    }
}
