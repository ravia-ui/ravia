namespace RaviaNativePlugin;

/// <summary>
/// Platform-neutral contract implemented by federated Apple (Swift) and Android (Kotlin) adapters,
/// plus an in-memory deterministic fake for <c>Ravia.Testing</c>.
/// </summary>
public interface IPluginIdentService
{
    /// <summary>True when backed by a live native OS implementation or deterministic test fake.</summary>
    bool IsSupported { get; }

    /// <summary>Invokes the native plugin echo/ping operation without reflection.</summary>
    ValueTask<int> PingAsync(int seed, CancellationToken cancellationToken = default);
}
