namespace Ravia.Three;

/// <summary>
/// Fluent, NativeAOT-trim-safe <see cref="RaviaAppBuilder"/> extensions enabling <c>Ravia.Three</c>.
/// </summary>
public static class ThreePluginExtensions
{
    /// <summary>
    /// Registers <c>Ravia.Three</c> on <paramref name="builder"/>. Apps that never call it trim the package
    /// away under <c>PublishAot=true</c>.
    /// </summary>
    public static RaviaAppBuilder UseThree(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new ThreePlugin());
    }
}

/// <summary>Plugin wiring <c>Ravia.Three</c> services; <c>M10.0</c> registers nothing yet (<c>M10a</c> fills it).</summary>
internal sealed class ThreePlugin : IRaviaPlugin
{
    /// <summary>Number of times <see cref="Register"/> ran (diagnostics for tests).</summary>
    internal int RegisterCount { get; private set; }

    /// <inheritdoc />
    public void Register(RaviaPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        RegisterCount++;
    }
}
