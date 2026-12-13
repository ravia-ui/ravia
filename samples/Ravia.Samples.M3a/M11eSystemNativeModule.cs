namespace Ravia.Samples.M3a;

/// <summary>
/// Compile-time <c>[RaviaNativeModule]</c> showcase binding macOS <c>libSystem.B.dylib</c> <c>getpid</c>
/// plus zero-GC pooled async/event runtime helpers for NativeAOT self-verification in <c>M3a</c>.
/// </summary>
[RaviaNativeModule(
    Name = "M11eSystem",
    AppleLibrary = "libSystem.B.dylib",
    Target = NativeModuleTarget.Apple,
    AsyncPoolCapacity = 16,
    EventPoolCapacity = 8)]
public sealed partial class M11eSystemNativeModule
{
    /// <summary>Invokes POSIX <c>getpid()</c> via blittable <c>ExactSpelling = true</c> C-ABI interop on macOS.</summary>
    [RaviaNativeMethod(EntryPoint = "getpid", JniMethod = "getPid")]
    public partial int GetProcessId();

    /// <summary>Declares a pooled <c>ValueTask&lt;int&gt;</c> async entry point to emit <c>RaviaNativeAsyncPool&lt;int&gt;</c> for NativeAOT verification.</summary>
    [RaviaNativeMethod]
    public partial ValueTask<int> PingPoolAsync(int seed, CancellationToken cancellationToken = default);

    /// <summary>Declares a zero-GC generic streaming event to emit <c>EventSubscription</c> and <c>RaviaNativeEventTable</c> for NativeAOT verification.</summary>
    [RaviaNativeEvent]
    public partial EventSubscription SubscribeTicks<TState>(TState state, Action<TState, int> onTick);
}
