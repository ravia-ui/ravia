using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Ravia.Billing.Apple;

/// <summary>
/// Source-generated <c>[LibraryImport]</c> P/Invoke declarations and <see cref="NativeLibrary.SetDllImportResolver"/>
/// probe order for <c>RaviaBillingApple.framework</c> (Swift <c>@_cdecl</c> StoreKit 2 bridge; blittable signatures only).
/// </summary>
public static partial class AppleBillingNativeMethods
{
    /// <summary>Logical native library name resolved via <see cref="NativeLibrary.SetDllImportResolver"/>.</summary>
    public const string LibraryName = "RaviaBillingApple";

    /// <summary>Every <c>@_cdecl</c> entry point imported from <c>RaviaBillingApple</c> (verified 1:1 against Swift sources).</summary>
    public static readonly string[] EntryPoints =
    [
        "ravia_billing_apple_create",
        "ravia_billing_apple_destroy",
        "ravia_billing_apple_can_make_payments",
        "ravia_billing_apple_query_products",
        "ravia_billing_apple_purchase",
        "ravia_billing_apple_current_entitlements",
        "ravia_billing_apple_unfinished_transactions",
        "ravia_billing_apple_restore",
        "ravia_billing_apple_finish",
    ];

    private static int s_resolverRegistered;

    /// <summary>Registers the custom <c>.framework</c>/<c>.dylib</c> resolver once for this assembly.</summary>
    public static void EnsureResolverRegistered()
    {
        if (Interlocked.Exchange(ref s_resolverRegistered, 1) == 0)
        {
            NativeLibrary.SetDllImportResolver(typeof(AppleBillingNativeMethods).Assembly, ResolveNativeLibrary);
        }
    }

    /// <summary>Returns the ordered candidate probe paths used by the resolver.</summary>
    public static string[] GetProbeCandidates(string baseDirectory)
    {
        string baseDir = string.IsNullOrEmpty(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        return
        [
            $"@rpath/{LibraryName}.framework/{LibraryName}",
            Path.Combine(baseDir, $"{LibraryName}.framework", LibraryName),
            Path.Combine(baseDir, $"lib{LibraryName}.dylib"),
            $"lib{LibraryName}.dylib",
        ];
    }

    /// <summary>Returns <c>true</c> when <c>RaviaBillingApple.framework</c> can be loaded on this Apple host.</summary>
    [ExcludeFromCodeCoverage]
    public static bool IsNativeLibraryAvailable()
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsIOS())
        {
            return false;
        }

        string[] candidates = GetProbeCandidates(AppContext.BaseDirectory);
        for (int i = 0; i < candidates.Length; i++)
        {
            if (NativeLibrary.TryLoad(candidates[i], out nint handle))
            {
                NativeLibrary.Free(handle);
                return true;
            }
        }

        return false;
    }

    [ExcludeFromCodeCoverage]
    private static nint ResolveNativeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, LibraryName, StringComparison.Ordinal))
        {
            return 0;
        }

        string[] candidates = GetProbeCandidates(AppContext.BaseDirectory);
        for (int i = 0; i < candidates.Length; i++)
        {
            if (NativeLibrary.TryLoad(candidates[i], assembly, searchPath, out nint handle))
            {
                return handle;
            }
        }

        return 0;
    }

    [LibraryImport(LibraryName, EntryPoint = "ravia_billing_apple_create")]
    internal static partial ulong Create(nint updatesCb, long userData);

    [LibraryImport(LibraryName, EntryPoint = "ravia_billing_apple_destroy")]
    internal static partial void Destroy(ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_billing_apple_can_make_payments")]
    internal static partial int CanMakePayments();

    [LibraryImport(LibraryName, EntryPoint = "ravia_billing_apple_query_products")]
    internal static unsafe partial int QueryProducts(
        ulong handle,
        long requestId,
        byte* idsUtf8,
        int idsLen,
        nint cb,
        long userData);

    [LibraryImport(LibraryName, EntryPoint = "ravia_billing_apple_purchase")]
    internal static unsafe partial int Purchase(
        ulong handle,
        long requestId,
        byte* productIdUtf8,
        int productIdLen,
        int quantity,
        byte* appAccountTokenUtf8,
        int appAccountTokenLen,
        nint windowHandle,
        nint viewControllerHandle,
        nint cb,
        long userData);

    [LibraryImport(LibraryName, EntryPoint = "ravia_billing_apple_current_entitlements")]
    internal static partial int CurrentEntitlements(
        ulong handle,
        long requestId,
        nint cb,
        long userData);

    [LibraryImport(LibraryName, EntryPoint = "ravia_billing_apple_unfinished_transactions")]
    internal static partial int UnfinishedTransactions(
        ulong handle,
        long requestId,
        nint cb,
        long userData);

    [LibraryImport(LibraryName, EntryPoint = "ravia_billing_apple_restore")]
    internal static partial int Restore(
        ulong handle,
        long requestId,
        nint cb,
        long userData);

    [LibraryImport(LibraryName, EntryPoint = "ravia_billing_apple_finish")]
    internal static unsafe partial int Finish(
        ulong handle,
        long requestId,
        byte* txIdUtf8,
        int txIdLen,
        nint cb,
        long userData);
}
