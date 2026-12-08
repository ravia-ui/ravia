namespace Ravia.RichText;

/// <summary>
/// Opt-in plugin registration helpers for <c>Ravia.RichText</c>.
/// </summary>
public static class RaviaRichTextPluginExtensions
{
    /// <summary>
    /// Registers the <c>Ravia.RichText</c> plugin marker on <paramref name="builder"/>.
    /// <c>&lt;RichTextEditor&gt;</c> is pure <c>net11.0</c> and works with or without explicit registration.
    /// </summary>
    public static RaviaAppBuilder UseRichText(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(RichTextPlugin.Instance);
    }

    private sealed class RichTextPlugin : IRaviaPlugin
    {
        public static readonly RichTextPlugin Instance = new();

        public void Register(RaviaPluginContext context) => _ = context;
    }
}
