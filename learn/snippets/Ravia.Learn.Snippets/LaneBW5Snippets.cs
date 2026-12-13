using System.Runtime.InteropServices;

namespace Ravia.Learn.Snippets;

/// <summary>Compile-checked sample enum for <see cref="NativePluginIdentSnippetModule"/>.</summary>
public enum PluginIdentMode : int
{
    Fast = 1,
    Accurate = 2,
}

/// <summary>
/// Compile-checked Learn guide snippet exercising <c>[RaviaNativeModule]</c>,
/// <c>[RaviaNativeMethod]</c>, <c>[RaviaNativeEvent]</c> (both <c>Action</c> and zero-GC
/// <c>&lt;TState&gt;</c> overloads), and <c>SkipDllImportResolver = true</c>.
/// </summary>
[RaviaNativeModule(
    Name = "PluginIdentSnippet",
    AppleLibrary = "PluginIdentSnippetApple",
    AndroidClass = "dev/raviaui/plugin/PluginIdentSnippetFacade",
    AsyncPoolCapacity = 64,
    EventPoolCapacity = 32,
    SkipDllImportResolver = true)]
public sealed partial class NativePluginIdentSnippetModule
{
    [RaviaNativeMethod]
    public partial int PingSync(int seed);

    [RaviaNativeMethod(EntryPoint = "getpid", JniMethod = "getPid")]
    public partial int GetProcessId();

    [RaviaNativeMethod]
    public partial bool Toggle(bool enabled, PluginIdentMode mode);

    [RaviaNativeMethod]
    public partial string FormatGreeting(string name);

    [RaviaNativeMethod]
    public partial int Checksum(ReadOnlySpan<byte> payload);

    [RaviaNativeMethod]
    public partial ValueTask NotifyAsync(int code, CancellationToken cancellationToken = default);

    [RaviaNativeMethod]
    public partial ValueTask<int> PingAsync(int seed, CancellationToken cancellationToken = default);

    [RaviaNativeEvent]
    public partial EventSubscription SubscribeTicks(Action<int, double> onTick);

    [RaviaNativeEvent]
    public partial EventSubscription SubscribeTicks<TState>(TState state, Action<TState, int, double> onTick);
}

/// <summary>Compile-checked usage examples for <c>guides/native-module-codegen.md</c>.</summary>
public static class LaneBW5Snippets
{
    /// <summary>Demonstrates cross-assembly <see cref="ExternalException"/> error handling and zero-GC event subscription.</summary>
    public static async ValueTask<int> CallNativeAsync(
        NativePluginIdentSnippetModule module,
        CancellationToken ct = default)
    {
        try
        {
            using NativePluginIdentSnippetModule.EventSubscription sub = module.SubscribeTicks(
                state: 1,
                static (int factor, int seq, double elapsed) => _ = factor + seq + elapsed);
            return await module.PingAsync(42, ct).ConfigureAwait(false);
        }
        catch (ExternalException ex)
        {
            return ex.ErrorCode;
        }
    }
}
