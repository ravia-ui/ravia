using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;

namespace Ravia.LanguageServer;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        bool disableMsBuild = args.Any(a => string.Equals(a, "--no-msbuild", StringComparison.OrdinalIgnoreCase));
        if (!disableMsBuild)
        {
            // Register MSBuildLocator before any MSBuildWorkspace types are JIT-loaded.
            MsBuildProjectLoader.EnsureMsBuildRegistered(Console.Error);
        }

        using Stream input = Console.OpenStandardInput();
        using Stream output = Console.OpenStandardOutput();
        return await RunAsync(input, output, Console.Error, enableMsBuild: !disableMsBuild).ConfigureAwait(false);
    }

    internal static async Task<int> RunAsync(
        Stream input,
        Stream output,
        TextWriter? logWriter = null,
        IRoslynWorkspace? workspace = null,
        bool enableMsBuild = true,
        CancellationToken ct = default)
    {
        using var transport = new LspTransport(input, output);
        IRoslynWorkspace activeWorkspace = workspace ?? new MsBuildRoslynWorkspace(logWriter: logWriter, enableMsBuild: enableMsBuild);
        using var server = new RaviaLspServer(transport, activeWorkspace, logWriter);
        return await server.RunAsync(ct).ConfigureAwait(false);
    }
}
